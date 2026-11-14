param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\Compile.Common.ps1')
$asset = Join-Path $PSScriptRoot 'Assets\Pet.png'
if (!(Test-Path -LiteralPath $asset)) { throw "Missing sprite: $asset" }
& "$PSScriptRoot\BuildIcon.ps1"
$icon = Join-Path $PSScriptRoot 'Assets\AppIcon.ico'

$output = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $output | Out-Null
$exe = Join-Path $output 'DesktopPetTimer.exe'
$inputs = Get-PetCompileInputs $PSScriptRoot
& $inputs.Compiler /nologo /target:winexe /optimize+ /codepage:65001 $inputs.References "/out:$exe" "/win32icon:$icon" $inputs.Resources $inputs.Sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'App.config') -Destination ($exe + '.config') -Force
Write-Output $exe
