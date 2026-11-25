function Get-PetCompileInputs {
    param([string]$ProjectRoot)
    $shader = & (Join-Path $ProjectRoot 'tools\Compile.Shader.ps1') -ProjectRoot $ProjectRoot
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $assemblies = @('WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
        'System.Xaml.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll',
        'System.Web.Extensions.dll', 'System.Security.dll')
    $references = @($assemblies | ForEach-Object { '/reference:' + (Join-Path $framework $_) })
    $sources = @(Get-ChildItem -LiteralPath $ProjectRoot -Filter *.cs -File | ForEach-Object FullName)
    foreach ($folder in @('Pet', 'Chat', 'Infrastructure')) {
        $directory = Join-Path $ProjectRoot $folder
        if (Test-Path -LiteralPath $directory) {
            $sources += Get-ChildItem -LiteralPath $directory -Filter *.cs -File -Recurse | ForEach-Object FullName
        }
    }
    # Preserve the source sheets in Git, but only ship the current HD animation textures.
    $sourceOnlyImages = @('AppIcon.png', 'PortraitWave.png', 'AngryStomp.png', 'AngryPoint.png', 'AngryEncourage.png')
    $resources = @(Get-ChildItem -LiteralPath (Join-Path $ProjectRoot 'Assets') -Filter *.png -File |
        Where-Object { $_.Name -notin $sourceOnlyImages } | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" })
    foreach ($resource in @('Assets\AppIcon.ico', 'DialogTheme.xaml', 'Chat\ChatTheme.xaml')) {
        $resources += '/resource:' + (Join-Path $ProjectRoot $resource) + ',' + [IO.Path]::GetFileName($resource)
    }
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
