[CmdletBinding(DefaultParameterSetName = 'Checks')]
param(
    [Parameter(ParameterSetName = 'Checks')]
    [ValidateSet('ChatCheck','ChatFailureCheck','ThoughtBubbleCheck','ThoughtPreviewCheck','ChatTimeCheck','DialogCheck','SettingsLayoutCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','CharacterPackCheck','ResourceCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','RuntimeBench')]
    [string[]]$Checks = @('CharacterPackCheck','ResourceCheck','DialogCheck','SettingsLayoutCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','ChatTimeCheck','ChatCheck','ThoughtBubbleCheck','ChatFailureCheck','ThoughtPreviewCheck'),
    [Parameter(Mandatory, ParameterSetName = 'Probe')]
    [string]$ProbeSource,
    [switch]$KeepArtifacts,
    [Parameter(ParameterSetName = 'Checks')]
    [ValidateScript({ $_ -eq 0 -or ($_ -ge 65 -and $_ -le 600) })]
    [int]$AlertWaitSeconds = 0
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')

$runId = '{0}-{1}' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), [guid]::NewGuid().ToString('N')
$output = Join-Path $projectRoot "build\checks\$runId"
$logDirectory = Join-Path $projectRoot 'build\check-logs'
[void][IO.Directory]::CreateDirectory($logDirectory)
$logPath = Join-Path $logDirectory "$runId.log"
$log = [IO.StreamWriter]::new($logPath)
$log.AutoFlush = $true

function Write-CheckLine([string]$Line) {
    $log.WriteLine($Line)
    Write-Output $Line
}

function Invoke-CheckCommand([string]$Executable, [string[]]$Arguments, [string]$Failure) {
    $PSNativeCommandUseErrorActionPreference = $false
    & $Executable @Arguments 2>&1 | ForEach-Object { Write-CheckLine "$_" }
    $exitCode = $LASTEXITCODE
    Write-CheckLine ('Exit code {0} (0x{0:X8})' -f $exitCode)
    if ($exitCode -ne 0) { throw "$Failure. Log: $logPath" }
}

$runFailed = $false
$probe = $null
$selectedChecks = $Checks
try {
    Write-CheckLine "Test log: $logPath"
    Write-CheckLine "Started $([DateTimeOffset]::Now.ToString('o'))"
    if ($PSCmdlet.ParameterSetName -eq 'Probe') {
        $probe = Get-Item -LiteralPath $ProbeSource
        if ($probe.PSIsContainer -or $probe.Extension -ne '.cs' -or $probe.BaseName -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*$') {
            throw 'ProbeSource must be a .cs file named after its entry-point class.'
        }
        $selectedChecks = @($probe.BaseName)
    }
    & (Join-Path $projectRoot 'tools\BuildIcon.ps1')
    $inputs = Get-PetCompileInputs $projectRoot
    [void][IO.Directory]::CreateDirectory($output)
    if ($KeepArtifacts) { Write-CheckLine "Test artifacts: $output" }
    $exe = Join-Path $output 'Validation.exe'
    $runner = Join-Path $projectRoot 'Tests\CheckRunner.cs'
    $entry = Join-Path $output 'CheckEntry.cs'
    foreach ($check in $selectedChecks) {
        $source = if ($probe) { $probe.FullName } else { Join-Path $projectRoot "Tests\$check.cs" }
        [IO.File]::WriteAllText($entry, "internal static partial class CheckRunner { private static System.Type CheckType { get { return typeof(global::@$check); } } }")
        Write-CheckLine "Compiling $check"
        $compilerArguments = @('/nologo', '/target:exe', '/optimize+', '/debug:pdbonly', '/main:CheckRunner', '/codepage:65001', "/out:$exe")
        $compilerArguments += $inputs.References + $inputs.Resources + $inputs.Sources + @($runner, $entry, $source)
        Invoke-CheckCommand $inputs.Compiler $compilerArguments "Compilation failed: $check"
        Copy-Item -LiteralPath (Join-Path $projectRoot 'App.config') -Destination ($exe + '.config') -Force
        Write-CheckLine "Checking $check"
        $checkArguments = if ($check -eq 'AlertCheck' -and $AlertWaitSeconds -gt 0) { @("$AlertWaitSeconds") } else { @() }
        Invoke-CheckCommand $exe $checkArguments "Check failed: $check"
    }
    Write-CheckLine 'All checks passed.'
} catch {
    $runFailed = $true
    $log.WriteLine($_.ToString())
    throw
} finally {
    try {
        if (!$KeepArtifacts) { Remove-PetBuildDirectory $projectRoot $output }
    } catch {
        $log.WriteLine($_.ToString())
        if (!$runFailed) { throw }
        Write-Warning "Could not clean test artifacts: $output"
    } finally {
        $log.Dispose()
    }
}
