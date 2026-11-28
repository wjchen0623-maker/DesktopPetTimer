param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')
$staging = Join-Path $projectRoot 'build\staging'
$backup = Join-Path $projectRoot 'build\rollback'
$active = Join-Path $projectRoot 'bin\DesktopPetTimer.exe'
$candidate = Join-Path $staging 'DesktopPetTimer.exe'
$updated = $false
if (!(Test-Path -LiteralPath $active)) { throw 'The installed development executable is missing; use .\scripts\Build.ps1 first.' }
try {
    if (!$SkipBuild) { & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $staging }
    if (!(Test-Path -LiteralPath $candidate) -or !(Test-Path -LiteralPath ($candidate + '.config'))) { throw 'Staged build missing.' }
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    Copy-Item -LiteralPath $active,($active + '.config') -Destination $backup -Force
    foreach ($process in @(Get-Process DesktopPetTimer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $active })) {
        if (!$process.CloseMainWindow() -or !$process.WaitForExit(3000)) { Stop-Process -Id $process.Id; $process.WaitForExit(3000) | Out-Null }
    }
    try {
        Copy-Item -LiteralPath $candidate -Destination $active -Force
        Copy-Item -LiteralPath ($candidate + '.config') -Destination ($active + '.config') -Force
        if ((Get-FileHash -LiteralPath $active).Hash -ne (Get-FileHash -LiteralPath $candidate).Hash) { throw 'Updated binary verification failed.' }
        $process = Start-Process -FilePath $active -WorkingDirectory (Split-Path $active) -WindowStyle Normal -PassThru
        if (!$process.WaitForInputIdle(8000) -or $process.HasExited) { throw 'Updated application did not become ready.' }
        $updated = $true
        Write-Output "Updated and running: $active (PID $($process.Id))"
    } catch {
        if ($process -and !$process.HasExited -and $process.Path -eq $active) { Stop-Process -Id $process.Id }
        Copy-Item -LiteralPath (Join-Path $backup 'DesktopPetTimer.exe') -Destination $active -Force
        Copy-Item -LiteralPath (Join-Path $backup 'DesktopPetTimer.exe.config') -Destination ($active + '.config') -Force
        Start-Process -FilePath $active -WorkingDirectory (Split-Path $active) -WindowStyle Normal
        throw
    }
} finally {
    Remove-PetBuildDirectory $projectRoot $staging
    if ($updated) { Remove-PetBuildDirectory $projectRoot $backup }
}
