#ifndef PayloadDir
  #define PayloadDir "..\build\installer"
#endif
#define AppName "甜梦计时"
#define AppVersion GetVersionNumbersString(PayloadDir + "\DesktopPetTimer.exe")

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

[Files]
Source: "{#PayloadDir}\DesktopPetTimer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\DesktopPetTimer.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\DesktopPetTimer.exe"; WorkingDir: "{app}"
Name: "{group}\使用说明"; Filename: "{app}\使用说明.txt"
Name: "{group}\卸载{#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\DesktopPetTimer.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\DesktopPetTimer.exe"; Description: "启动甜梦计时"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Root: Integer;
  RunKey, Command: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if IsWin64 then Root := HKCU64 else Root := HKCU32;
  RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if RegQueryStringValue(Root, RunKey, 'DesktopPetTimer', Command) then
    if CompareText(Command, '"' + ExpandConstant('{app}\DesktopPetTimer.exe') + '"') = 0 then
      RegDeleteValue(Root, RunKey, 'DesktopPetTimer');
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
