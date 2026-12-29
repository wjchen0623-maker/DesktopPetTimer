param([string]$ProjectRoot, [hashtable]$Files)

# Optional build tool only. Never rewrite the originals or fetch a tool while building.
$optimizer = Join-Path $ProjectRoot 'build\tools\oxipng.exe'
if (!(Test-Path -LiteralPath $optimizer -PathType Leaf)) { return }
if ((Get-FileHash -LiteralPath $optimizer).Hash -ne '35AE3980AB831AF64F4AECC98F69B81BFA146FA750A61D17EBBB12520128CBC8') {
    throw 'Expected the official OxiPNG 10.2.1 x86_64-pc-windows-msvc binary. See README.md.'
}

$cache = Join-Path $ProjectRoot 'build\png-cache\10.2.1-nx-o3'
[void][IO.Directory]::CreateDirectory($cache)
$pending = @{}
foreach ($name in @($Files.Keys)) {
    if (!$name.EndsWith('.png', [StringComparison]::OrdinalIgnoreCase)) { continue }
    $source = $Files[$name]
    $copy = Join-Path $cache "$((Get-FileHash -LiteralPath $source).Hash).png"
    $Files[$name] = $copy
    if ((Test-Path -LiteralPath "$copy.sha256") -and (Test-Path -LiteralPath $copy) -and
        (Get-FileHash -LiteralPath $copy).Hash -eq [IO.File]::ReadAllText("$copy.sha256")) { continue }
    $pending[$copy] = $source
}
if (!$pending.Count) { return }

# Work on private copies so a failed or parallel build cannot publish a partial PNG.
$work = Join-Path $cache ([guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
try {
    foreach ($copy in $pending.Keys) { Copy-Item -LiteralPath $pending[$copy] -Destination $work }
    & $optimizer --nx -o 3 -t 5 -r $work
    if ($LASTEXITCODE) { throw "OxiPNG failed ($LASTEXITCODE)." }
    foreach ($copy in $pending.Keys) {
        $file = Join-Path $work ([IO.Path]::GetFileName($pending[$copy]))
        $digest = (Get-FileHash -LiteralPath $file).Hash
        [IO.File]::Move($file, $copy, $true)
        [IO.File]::WriteAllText("$copy.sha256", $digest)
    }
} finally {
    Remove-PetBuildDirectory $ProjectRoot $work
}
