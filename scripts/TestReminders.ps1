# 提醒专项的日志、截图和示例日程集中放在 build/reminder-tests/<本次运行>/。
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Test.ps1') -ReminderArtifacts -Checks @(
    'ReminderCheck', 'ReminderBackupCheck', 'ReminderCycleCheck', 'ReminderFollowUpCheck', 'ReminderDialogCheck', 'ReminderReliabilityCheck', 'ReminderWindowCheck', 'ReminderChatCheck'
)
