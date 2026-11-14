param(
    [ValidateSet('ChatCheck','DialogCheck','InteractionCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','ResourceCheck','RuntimeBench')]
    [string[]]$Checks = @('ResourceCheck','DialogCheck','InteractionCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','ChatCheck'),
    [switch]$KeepArtifacts
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools\Compile.Common.ps1')
& (Join-Path $PSScriptRoot 'BuildIcon.ps1')
$inputs = Get-PetCompileInputs $PSScriptRoot
$output = Join-Path $PSScriptRoot 'build\checks'
New-Item -ItemType Directory -Path $output -Force | Out-Null
try {
    foreach ($check in $Checks) {
        $exe = Join-Path $output 'Validation.exe'
        & $inputs.Compiler /nologo /target:exe /optimize+ "/main:$check" /codepage:65001 $inputs.References "/out:$exe" $inputs.Resources $inputs.Sources (Join-Path $PSScriptRoot "Tests\$check.cs")
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $check" }
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'App.config') -Destination ($exe + '.config') -Force
        Write-Output "Checking $check"
        & $exe
        if ($LASTEXITCODE -ne 0) { throw "Check failed: $check" }
    }
} finally {
    if (!$KeepArtifacts) { Remove-PetBuildDirectory $PSScriptRoot $output }
}
