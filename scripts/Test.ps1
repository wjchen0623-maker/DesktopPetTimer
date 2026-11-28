param(
    [ValidateSet('ChatCheck','ChatFailureCheck','ThoughtBubbleCheck','ThoughtPreviewCheck','ChatTimeCheck','DialogCheck','SettingsLayoutCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','ResourceCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','RuntimeBench')]
    [string[]]$Checks = @('ResourceCheck','DialogCheck','SettingsLayoutCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','ChatTimeCheck','ChatCheck','ThoughtBubbleCheck','ChatFailureCheck','ThoughtPreviewCheck'),
    [switch]$KeepArtifacts,
    [ValidateScript({ $_ -eq 0 -or ($_ -ge 65 -and $_ -le 600) })]
    [int]$AlertWaitSeconds = 0
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')
& (Join-Path $projectRoot 'tools\BuildIcon.ps1')
$inputs = Get-PetCompileInputs $projectRoot
$output = Join-Path $projectRoot 'build\checks'
New-Item -ItemType Directory -Path $output -Force | Out-Null
try {
    foreach ($check in $Checks) {
        $exe = Join-Path $output 'Validation.exe'
        & $inputs.Compiler /nologo /target:exe /optimize+ "/main:$check" /codepage:65001 $inputs.References "/out:$exe" $inputs.Resources $inputs.Sources (Join-Path $projectRoot "Tests\$check.cs")
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $check" }
        Copy-Item -LiteralPath (Join-Path $projectRoot 'App.config') -Destination ($exe + '.config') -Force
        Write-Output "Checking $check"
        if ($check -eq 'AlertCheck' -and $AlertWaitSeconds -gt 0) { & $exe $AlertWaitSeconds }
        else { & $exe }
        if ($LASTEXITCODE -ne 0) { throw "Check failed: $check" }
    }
} finally {
    if (!$KeepArtifacts) { Remove-PetBuildDirectory $projectRoot $output }
}
