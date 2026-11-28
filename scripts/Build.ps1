param(
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')
$asset = Join-Path $projectRoot 'Assets\Pet.png'
if (!(Test-Path -LiteralPath $asset)) { throw "Missing sprite: $asset" }
& (Join-Path $projectRoot 'tools\BuildIcon.ps1')
$icon = Join-Path $projectRoot 'Assets\AppIcon.ico'

$output = if ($PSBoundParameters.ContainsKey('OutputDirectory')) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
} else {
    Join-Path $projectRoot 'bin'
}
New-Item -ItemType Directory -Force $output | Out-Null
$exe = Join-Path $output 'DesktopPetTimer.exe'
$inputs = Get-PetCompileInputs $projectRoot
& $inputs.Compiler /nologo /target:winexe /optimize+ /codepage:65001 $inputs.References "/out:$exe" "/win32icon:$icon" $inputs.Resources $inputs.Sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $projectRoot 'App.config') -Destination ($exe + '.config') -Force
Write-Output $exe
