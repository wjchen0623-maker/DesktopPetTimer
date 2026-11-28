[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')
$build = Join-Path $projectRoot 'build'
$root = [IO.Path]::GetFullPath($build).TrimEnd('\') + '\'
$running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) })
if ($running.Count) { throw 'A program is still running from build; close it before cleaning.' }
if (Test-Path -LiteralPath (Join-Path $build 'rollback')) { throw 'A rollback backup remains after an incomplete update. Resolve it before cleaning.' }
if ($PSCmdlet.ShouldProcess($build, 'Remove reproducible build artifacts')) { Remove-PetBuildDirectory $projectRoot $build }
