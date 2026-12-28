[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$build = Join-Path $projectRoot 'build'
if (!(Test-Path -LiteralPath $build -PathType Container)) { return }
if ((Get-Item -LiteralPath $build).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Refusing to clean a linked build directory.'
}

# build also contains original artwork, diagnostics and rollback copies.
# Only old compiler output in Test.ps1 run directories is expendable.
$cutoff = [DateTime]::Today
$running = @(Get-Process -Name Validation -ErrorAction SilentlyContinue | ForEach-Object { $_.Path })
$files = @(foreach ($kind in 'checks','reminder-tests') {
    $root = Join-Path $build $kind
    if (!(Test-Path -LiteralPath $root -PathType Container)) { continue }
    if ((Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
    foreach ($run in Get-ChildItem -LiteralPath $root -Directory -Attributes !ReparsePoint) {
        if ($run.Name -notmatch '^\d{8}-\d{6}-[a-f0-9]{32}$') { continue }
        if ($kind -eq 'checks') {
            if (!(Test-Path -LiteralPath (Join-Path $run.FullName 'CheckEntry.cs') -PathType Leaf)) { continue }
            $folders = @($run)
        } else {
            if (!(Test-Path -LiteralPath (Join-Path $run.FullName 'test.log') -PathType Leaf)) { continue }
            $folders = Get-ChildItem -LiteralPath $run.FullName -Directory -Attributes !ReparsePoint -Filter '*Check'
        }
        foreach ($folder in $folders) {
            $exe = Join-Path $folder.FullName 'Validation.exe'
            if ($running -contains $exe) { continue }
            $items = @(Get-ChildItem -LiteralPath $folder.FullName -File -Attributes !ReparsePoint |
                Where-Object Name -in 'Validation.exe','Validation.pdb','Validation.exe.config')
            if ($items.Name -contains 'Validation.exe' -and !($items | Where-Object LastWriteTime -ge $cutoff)) { $items }
        }
    }
})
if (!$files.Count) { Write-Output 'No old test binaries found.'; return }
$size = ($files | Measure-Object Length -Sum).Sum / 1MB
Write-Output ('{0} old test files, {1:N1} MiB' -f $files.Count,$size)
foreach ($file in $files) {
    if ($PSCmdlet.ShouldProcess($file.FullName,'Remove old test binary')) { Remove-Item -LiteralPath $file.FullName }
}
