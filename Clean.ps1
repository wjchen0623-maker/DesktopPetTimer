[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\Compile.Common.ps1')
$build = Join-Path $PSScriptRoot 'build'
$root = [IO.Path]::GetFullPath($build).TrimEnd('\') + '\'
$running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) })
if ($running.Count) { throw 'A program is still running from build; close it before cleaning.' }
if (Test-Path -LiteralPath (Join-Path $build 'rollback')) { throw 'A rollback backup remains after an incomplete update. Resolve it before cleaning.' }
if ($PSCmdlet.ShouldProcess($build, 'Remove reproducible build artifacts')) { Remove-PetBuildDirectory $PSScriptRoot $build }
