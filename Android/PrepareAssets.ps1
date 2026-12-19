$ErrorActionPreference = 'Stop'
$desktop = Split-Path $PSScriptRoot -Parent
$target = Join-Path $PSScriptRoot 'Assets\pets'
New-Item -ItemType Directory -Force -Path $target | Out-Null

$catalog = @()
$characters = Get-ChildItem (Join-Path $desktop 'Assets\Characters') -Directory
foreach ($character in $characters) {
    $manifestPath = Join-Path $character.FullName 'pet.json'
    if (!(Test-Path $manifestPath)) { continue }
    $manifest = Get-Content $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json
    $portraits = Get-ChildItem (Join-Path $character.FullName 'Portraits') -Recurse -File -Filter '*.png'
    $folder = Join-Path $target $manifest.id
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    foreach ($pose in $manifest.poses) {
        $matches = @($portraits | Where-Object Name -eq $pose.image)
        if ($matches.Count -ne 1) { throw "Expected one portrait for $($manifest.id)/$($pose.image), found $($matches.Count)" }
        $name = $pose.id + '.png'
        Copy-Item -LiteralPath $matches[0].FullName -Destination (Join-Path $folder $name) -Force
        $catalog += [ordered]@{
            characterId = $manifest.id; character = $manifest.name; id = $pose.id
            style = $pose.style; label = $pose.label; image = "pets/$($manifest.id)/$name"
            screen = @($pose.screen); accent = $manifest.theme.accent
        }
    }
}
if ($catalog.Count -eq 0) { throw 'No characters were found.' }
$json = ConvertTo-Json -InputObject @($catalog) -Depth 5
[System.IO.File]::WriteAllText((Join-Path $target 'catalog.json'), $json, [System.Text.UTF8Encoding]::new($false))

$iconFolder = Join-Path $PSScriptRoot 'Resources\drawable-nodpi'
New-Item -ItemType Directory -Force -Path $iconFolder | Out-Null
Copy-Item -LiteralPath (Join-Path $desktop 'Assets\Shared\AppIcon.png') -Destination (Join-Path $iconFolder 'pet_icon.png') -Force
"Prepared $($catalog.Count) poses from $(@($catalog.characterId | Select-Object -Unique).Count) characters."
