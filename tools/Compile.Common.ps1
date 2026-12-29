function Get-PetCompileInputs {
    param([string]$ProjectRoot)
    $shader = & (Join-Path $ProjectRoot 'tools\Compile.Shader.ps1') -ProjectRoot $ProjectRoot
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $assemblies = @('WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
        'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll',
        'System.Web.Extensions.dll', 'System.Security.dll', 'System.IO.Compression.dll')
    $references = @($assemblies | ForEach-Object { '/reference:' + (Join-Path $framework $_) })
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $ProjectRoot 'src') -Filter *.cs -File -Recurse -ErrorAction Stop |
        ForEach-Object FullName)
    # C# and existing packs address artwork by logical name. Keep those names
    # stable while admitting only the runtime part of each bundled character.
    $files = @{}
    foreach ($relative in 'Assets/Shared/AppIcon.ico','Assets/Shared/PeekEntrance.json','src/UI/Themes/DialogTheme.xaml','src/Chat/ChatTheme.xaml') {
        $file = Get-Item -LiteralPath (Join-Path $ProjectRoot $relative) -ErrorAction Stop
        $files.Add($file.Name, $file.FullName)
    }
    $roleRoot = Join-Path $ProjectRoot 'Assets/Characters'
    $poseIds = @{}
    $actionIds = @{}
    foreach ($role in Get-ChildItem -LiteralPath $roleRoot -Directory) {
        $manifest = Join-Path $role.FullName 'pet.json'
        if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { continue }
        $pack = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
        if ($role.Name -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$' -or $pack.id -cne $role.Name) {
            throw "Character ID must match the folder name: $manifest"
        }
        if ($pack.version -ne 1 -or [string]::IsNullOrWhiteSpace($pack.name) -or !$pack.poses) {
            throw "A bundled character needs a v1 manifest, a name and at least one pose: $manifest"
        }
        $files.Add("Characters.$($role.Name).pet.json", $manifest)
        if ($null -ne $pack.thoughtBubble) {
            if ($pack.thoughtBubble -cnotmatch '^[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\.json$' -or $pack.thoughtBubble -ieq 'pet.json') {
                throw "Invalid thought bubble filename in $manifest"
            }
            $thoughtArt = Get-Item -LiteralPath (Join-Path $role.FullName "UI/$($pack.thoughtBubble)") -ErrorAction Stop
            $files.Add("Characters.$($role.Name).$($pack.thoughtBubble)", $thoughtArt.FullName)
        }
        $reminderPath = Join-Path $role.FullName 'Reminders.json'
        if (Test-Path -LiteralPath $reminderPath -PathType Leaf) {
            $null = Get-Content -LiteralPath $reminderPath -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
            $files.Add("Characters.$($role.Name).Reminders.json", $reminderPath)
        }
        $personaPath = Join-Path $role.FullName 'Persona.md'
        if (Test-Path -LiteralPath $personaPath -PathType Leaf) {
            [string]$persona = Get-Content -LiteralPath $personaPath -Raw -Encoding UTF8
            $persona = $persona.Trim()
            if ($null -ne $pack.chatPersona -or $persona.Length -eq 0 -or $persona.Length -gt 3000) {
                throw "Persona.md must contain 1 to 3000 characters and be the only default persona for $manifest"
            }
            $files.Add("Characters.$($role.Name).Persona.md", $personaPath)
        }
        $localFiles = @{}
        foreach ($section in 'Portraits','Animations','TimerCases') {
            $directory = Join-Path $role.FullName $section
            if (!(Test-Path -LiteralPath $directory -PathType Container)) { continue }
            foreach ($file in Get-ChildItem -LiteralPath $directory -Recurse -File) {
                if ($file.Extension -notin '.png','.json') { continue }
                if ($section -eq 'Portraits' -and $file.Name -cnotin $pack.poses.image) { continue }
                if ($file.Name -like 'Characters.*.pet.json') { throw "Reserved manifest name: $($file.FullName)" }
                if ($files.ContainsKey($file.Name)) { throw "Duplicate embedded resource $($file.Name): $($files[$file.Name]) and $($file.FullName)" }
                $files.Add($file.Name,$file.FullName)
                $localFiles.Add($file.Name,$file)
            }
        }
        if ($null -ne $pack.alertEffects) {
            $catalog = $localFiles[[string]$pack.alertEffects]
            if (!$catalog -or $catalog.Name -cne $pack.alertEffects) {
                throw "Missing role-local alert effects '$($pack.alertEffects)' in $manifest"
            }
            $effects = Get-Content -LiteralPath $catalog.FullName -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
            foreach ($effect in $effects) {
                $effectImages = if ($null -ne $effect.image) { @($effect.image) + @($effect.images) } else { $effect.images }
                foreach ($name in $effectImages) {
                    if ($null -ne $name -and $localFiles[[string]$name].Name -cne $name) {
                        throw "Missing role-local effect image '$name' in $catalog"
                    }
                }
            }
        }
        foreach ($pose in $pack.poses) {
            if ($poseIds.ContainsKey($pose.id)) { throw "Duplicate pose ID '$($pose.id)' in $manifest and $($poseIds[$pose.id])" }
            $poseIds.Add($pose.id,$manifest)
            $image = $localFiles[[string]$pose.image]
            if (!$image -or $image.Name -cne $pose.image) { throw "Missing portrait '$($pose.image)' in $manifest" }
            if ($null -ne $pose.timerCase -and $localFiles[[string]$pose.timerCase.asset].Name -cne $pose.timerCase.asset) {
                throw "Missing timer case for '$($pose.image)' in $manifest"
            }
            foreach ($action in $pose.actions) {
                if ($actionIds.ContainsKey($action.id)) { throw "Duplicate action ID '$($action.id)' in $manifest and $($actionIds[$action.id])" }
                $actionIds.Add($action.id,$manifest)
            }
        }
    }
    & (Join-Path $ProjectRoot 'tools\Compile.Png.ps1') -ProjectRoot $ProjectRoot -Files $files
    $resources = @($files.Keys | Sort-Object | ForEach-Object { '/resource:' + $files[$_] + ',' + $_ })
    $resources += '/resource:' + $shader + ',PetCrossFade.ps'
    [pscustomobject]@{ Compiler = (Join-Path $framework 'csc.exe'); References = $references; Sources = $sources; Resources = $resources }
}

function Remove-PetBuildDirectory {
    param([string]$ProjectRoot, [string]$Path)
    $buildRoot = [IO.Path]::GetFullPath((Join-Path $ProjectRoot 'build')).TrimEnd('\')
    $resolved = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    if ($resolved -ne $buildRoot -and !$resolved.StartsWith($buildRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to delete outside the build directory: $resolved"
    }
    if (Test-Path -LiteralPath $resolved) {
        $links = @(Get-Item -LiteralPath $resolved) + @(Get-ChildItem -LiteralPath $resolved -Recurse -Force)
        if ($links | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Refusing to clean a build directory containing links.' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
