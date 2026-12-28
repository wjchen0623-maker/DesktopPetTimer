[CmdletBinding(DefaultParameterSetName = 'Checks')]
param(
    [Parameter(ParameterSetName = 'Checks')]
    [ValidateSet('ChatCheck','ChatPublicMemoryScopeCheck','ChatProfileMemoryScopeCheck','ChatProactivePlanningCheck','ChatProactiveContentCheck','ChatFailureCheck','ThoughtBubbleCheck','ThoughtPreviewCheck','ChatTimeCheck','DialogCheck','SettingsLayoutCheck','LoginStartupCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','CharacterPackCheck','CharacterThemeCheck','ResourceCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','RuntimeBench','ReminderCheck', 'ReminderBackupCheck', 'ReminderCycleCheck', 'ReminderFollowUpCheck','ReminderDialogCheck','ReminderReliabilityCheck','ReminderWindowCheck','ReminderChatCheck','AgentBridgeCheck','AgentMcpCheck','AgentUiCheck')]
    [string[]]$Checks = @('CharacterPackCheck','CharacterThemeCheck','ResourceCheck','DialogCheck','SettingsLayoutCheck','LoginStartupCheck','TimerInputCheck','InteractionCheck','AlertCheck','WindowLayerCheck','ScalingCheck','WheelCheck','NumberLayoutCheck','IdleAnimationCheck','AngryAnimationCheck','AnimationScheduleCheck','SmoothAnimationCheck','PetDisplayCheck','ChatTimeCheck','ChatCheck','ChatPublicMemoryScopeCheck','ChatProfileMemoryScopeCheck','ChatProactivePlanningCheck','ChatProactiveContentCheck','ThoughtBubbleCheck','ChatFailureCheck','ThoughtPreviewCheck','ReminderCheck', 'ReminderBackupCheck', 'ReminderCycleCheck', 'ReminderFollowUpCheck','ReminderDialogCheck','ReminderReliabilityCheck','ReminderWindowCheck','ReminderChatCheck','AgentBridgeCheck','AgentMcpCheck','AgentUiCheck'),
    [Parameter(Mandatory, ParameterSetName = 'Probe')]
    [string]$ProbeSource,
    [switch]$KeepArtifacts,
    [Parameter(ParameterSetName = 'Checks')]
    [ValidateScript({ $_ -eq 0 -or ($_ -ge 65 -and $_ -le 600) })]
    [int]$AlertWaitSeconds = 0,
    [switch]$IsolatedDesktop,
    [switch]$ReminderArtifacts
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $projectRoot 'tools\Compile.Common.ps1')

$runId = '{0}-{1}' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), [guid]::NewGuid().ToString('N')
$output = Join-Path $projectRoot "build\checks\$runId"
$logDirectory = if ($ReminderArtifacts) { Join-Path $projectRoot "build\reminder-tests\$runId" } else { Join-Path $projectRoot 'build\check-logs' }
[void][IO.Directory]::CreateDirectory($logDirectory)
$logPath = if ($ReminderArtifacts) { Join-Path $logDirectory 'test.log' } else { Join-Path $logDirectory "$runId.log" }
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
    $testRoot = Join-Path $projectRoot 'Tests'
    $runner = Join-Path $testRoot 'CheckRunner.cs'
    $sources = @{}
    if (!$probe) {
        foreach ($file in Get-ChildItem -LiteralPath $testRoot -Recurse -File -Filter '*.cs') {
            if ($file.BaseName -in $selectedChecks) { $sources.Add($file.BaseName, $file.FullName) }
        }
    }
    foreach ($check in $selectedChecks) {
        $directory = if ($ReminderArtifacts) { Join-Path $logDirectory $check } else { $output }
        [void][IO.Directory]::CreateDirectory($directory)
        $exe = Join-Path $directory 'Validation.exe'
        $entry = Join-Path $output 'CheckEntry.cs'
        $source = if ($probe) { $probe.FullName } else { $sources[$check] }
        if (!$source) { throw "Missing test source under Tests: $check.cs" }
        [IO.File]::WriteAllText($entry, "internal static partial class CheckRunner { private static System.Type CheckType { get { return typeof(global::@$check); } } }")
        Write-CheckLine "Compiling $check"
        $compilerArguments = @('/nologo', '/target:exe', '/optimize+', '/debug:pdbonly', '/main:CheckRunner', '/codepage:65001', "/out:$exe")
        $compilerArguments += $inputs.References + $inputs.Resources + $inputs.Sources + @($runner, (Join-Path $projectRoot 'Tests\CheckDesktop.cs'), $entry, $source)
        Invoke-CheckCommand $inputs.Compiler $compilerArguments "Compilation failed: $check"
        Copy-Item -LiteralPath (Join-Path $projectRoot 'App.config') -Destination ($exe + '.config') -Force
        Write-CheckLine "Checking $check"
        $checkArguments = if ($check -eq 'AlertCheck' -and $AlertWaitSeconds -gt 0) { @("$AlertWaitSeconds") } else { @() }
        if ($IsolatedDesktop -or ($check -like 'Reminder*' -and $check -ne 'ReminderCheck')) {
            $checkArguments = @('--isolated-desktop') + @($checkArguments | Where-Object { $_ })
        }
        Invoke-CheckCommand $exe $checkArguments "Check failed: $check"
        if ($ReminderArtifacts -and !$KeepArtifacts) {
            Remove-Item -LiteralPath $exe,($exe + '.config'),([IO.Path]::ChangeExtension($exe, '.pdb'))
        }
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
