#ifndef PayloadDir
  #define PayloadDir "..\build\installer"
#endif
#define AppName "甜梦计时"
#define AppVersion GetVersionNumbersString(PayloadDir + "\DesktopPetTimer.exe")
#define LoginKey "Software\Microsoft\Windows\CurrentVersion\Run"
#define LoginValue "DesktopPetTimer"

[Setup]
AppId={{70D74644-630B-4D7A-BAB7-CFD2D72BDA69}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName}安装程序
VersionInfoProductName={#AppName}
DefaultDirName={localappdata}\Programs\DesktopPetTimer
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
MinVersion=10.0
DisableWelcomePage=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
WizardStyle=modern dark
SetupIconFile=..\Assets\Shared\AppIcon.ico
UninstallDisplayIcon={app}\DesktopPetTimer.exe
UninstallDisplayName={#AppName}
OutputDir=..\dist
OutputBaseFilename=SweetDreamTimer-1.0.0-Setup
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ChangesAssociations=no
UsePreviousTasks=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Messages]
WelcomeLabel2=为桌面添加一个陪你计时、聊天的小伙伴。%n%n安装后，单击人物设置倒计时，双击人物开始聊天，按住人物拖动。到时会自动置顶提醒。%n%n程序显示在系统托盘中，不占用任务栏。聊天接口可在右键菜单的“聊天设置”中配置。
FinishedLabel=甜梦计时已安装。%n%n可从桌面或开始菜单启动；右击人物或系统托盘图标可退出。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："
Name: "autostart"; Description: "开机自启动（登录当前 Windows 账户时启动桌宠）"; GroupDescription: "启动设置："; Flags: unchecked checkedonce

[Files]
Source: "{#PayloadDir}\DesktopPetTimer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\DesktopPetTimer.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\DesktopPetTimer.exe"; WorkingDir: "{app}"
Name: "{group}\使用说明"; Filename: "{app}\使用说明.txt"
Name: "{group}\卸载{#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\DesktopPetTimer.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
Root: HKCU64; Subkey: "{#LoginKey}"; ValueName: "{#LoginValue}"; ValueType: string; ValueData: """{app}\DesktopPetTimer.exe"""; Tasks: autostart; Check: IsWin64
Root: HKCU32; Subkey: "{#LoginKey}"; ValueName: "{#LoginValue}"; ValueType: string; ValueData: """{app}\DesktopPetTimer.exe"""; Tasks: autostart; Check: not IsWin64
Root: HKCU64; Subkey: "{#LoginKey}"; ValueName: "{#LoginValue}"; Flags: deletevalue; Tasks: not autostart; Check: IsWin64 and OwnsLoginEntry
Root: HKCU32; Subkey: "{#LoginKey}"; ValueName: "{#LoginValue}"; Flags: deletevalue; Tasks: not autostart; Check: (not IsWin64) and OwnsLoginEntry

[Run]
Filename: "{app}\DesktopPetTimer.exe"; Description: "启动甜梦计时"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
var
  StartupSelectionDir: String;

function LoginRoot: Integer;
begin
  if IsWin64 then Result := HKCU64 else Result := HKCU32;
end;

function OwnsLoginEntry: Boolean;
var
  Command: String;
begin
  Result := RegQueryStringValue(LoginRoot, '{#LoginKey}', '{#LoginValue}', Command) and
    (CompareText(Command, '"' + ExpandConstant('{app}\DesktopPetTimer.exe') + '"') = 0);
end;

procedure SetStartupDefault;
var
  Dir: String;
begin
  Dir := ExpandConstant('{app}');
  if CompareText(Dir, StartupSelectionDir) = 0 then Exit;
  StartupSelectionDir := Dir;
  { An explicit unattended choice and a user's selection when navigating Back take priority. }
  if (ExpandConstant('{param:TASKS|_}') <> '_') or (ExpandConstant('{param:MERGETASKS|_}') <> '_') or
     (ExpandConstant('{param:LOADINF|_}') <> '_') then Exit;
  if OwnsLoginEntry then WizardSelectTasks('autostart') else WizardSelectTasks('!autostart');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then SetStartupDefault;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  SetStartupDefault;
  if WizardIsTaskSelected('autostart') and (Length(ExpandConstant('"{app}\DesktopPetTimer.exe"')) > 260) then
    Result := '开机启动项的程序路径过长。请选择较短的安装路径，或取消勾选开机自启动。';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and OwnsLoginEntry then
    RegDeleteValue(LoginRoot, '{#LoginKey}', '{#LoginValue}');
end;

function InitializeSetup: Boolean;
begin
  Result := IsDotNetInstalled(net48, 0);
  if not Result then
    SuppressibleMsgBox('甜梦计时需要 .NET Framework 4.8 或更高版本。' + #13#10 +
      '请先从微软官网下载并安装运行时，再重新打开本安装程序：' + #13#10 +
      'https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48',
      mbError, MB_OK, IDOK);
end;
