param(
    [string]$CompilerPath,
    [switch]$ShareZip,
    [switch]$UseCurrentBuild
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')
if (-not $CompilerPath) {
    $localCompiler = Join-Path $projectRoot '..\tmp\pet-packaging-tools\InnoSetup\ISCC.exe'
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $localCompiler) { $CompilerPath = $localCompiler }
    elseif ($command) { $CompilerPath = $command.Source }
    else { throw 'Install Inno Setup 7, then pass its ISCC.exe path using -CompilerPath.' }
}
$CompilerPath = (Resolve-Path -LiteralPath $CompilerPath).Path
$payload = if ($UseCurrentBuild) { Join-Path $projectRoot 'bin' } else { Join-Path $projectRoot 'build\installer' }
$dist = Join-Path $projectRoot 'dist'
try {
    if (!$UseCurrentBuild) { & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $payload }
    & $CompilerPath "/DPayloadDir=$payload" "/O$dist" (Join-Path $projectRoot 'installer\DesktopPetTimer.iss')
    if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed ($LASTEXITCODE)." }
    $setup = Join-Path $dist 'SweetDreamTimer-1.0.0-Setup.exe'
    if (-not (Test-Path -LiteralPath $setup)) { throw 'Installer output is missing.' }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'installer\使用说明.txt') -Destination $dist -Force
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $dist 'SHA256.txt'), ($hash + '  ' + [IO.Path]::GetFileName($setup) + [Environment]::NewLine), [Text.Encoding]::ASCII)
    if ($ShareZip) {
        Compress-Archive -LiteralPath @($setup, (Join-Path $dist '使用说明.txt'), (Join-Path $dist 'SHA256.txt')) -DestinationPath (Join-Path $dist '甜梦计时-1.0.0-分享包.zip') -Force
    }
    Write-Output "Installer ready: $setup"
} finally {
    if (!$UseCurrentBuild) { Remove-PetBuildDirectory $projectRoot $payload }
}
