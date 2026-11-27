; 蛟龙电竞控制台（移植版）— 一键安装包主脚本
; 编译：ISCC.exe setup.iss
; 产物：<仓库根>\packaging\JiaoLongCCU-Setup-1.1.0.exe
; 说明：所有路径均相对本脚本目录，克隆到任意位置都能直接编译。
; 中文界面需要 Languages\ChineseSimplified.isl（已随仓库附带）。

#define MyAppName "蛟龙电竞控制台"
#define MyAppVersion "1.1.0"
#define Payload "..\..\packaging\JiaoLongCCU-Port-v1.0\payload"
#define SrcDir "."

[Setup]
AppId={{05FDD432-A229-480D-90AD-4B99F7DBC814}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}（移植版）
AppPublisher=JiaoLongControlCenter Project
AppPublisherURL=https://github.com/l2208568163-sys/JiaoLongControlCenter
DefaultDirName={autopf}\JiaoLongCCU
DefaultGroupName={#MyAppName}
PrivilegesRequired=admin
DisableProgramGroupPage=no
OutputDir=..\..\packaging
OutputBaseFilename=JiaoLongCCU-Setup-{#MyAppVersion}
SetupIconFile={#Payload}\gamingcenter_STD.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
MinVersion=10.0.22621
ArchitecturesAllowed=x64
LicenseFile={#SrcDir}\license.txt
UninstallDisplayName={#MyAppName}（移植版）
UninstallDisplayIcon={app}\ui\gamingcenter_STD.ico
CloseApplications=no

[Languages]
#if FileExists("Languages\ChineseSimplified.isl")
Name: "chs"; MessagesFile: "Languages\ChineseSimplified.isl"
#else
Name: "english"; MessagesFile: "compiler:Default.isl"
#endif

[Messages]
WelcomeLabel2=本向导将把「[name/ver]」安装到您的电脑。%n%n安装内容：桥接服务 JiaoLongCCUBridge（风扇/功耗/灯效后端） + 机械革命控制中心 5.56 官方 UI 移植版。%n%n%n提示：若系统中存在旧版控制台，安装前会检测并给出提示（建议先手动卸载）；也请先关闭其他风扇/性能控制软件——多个程序同时控制风扇会互相冲突。
SelectComponentsLabel2=选择要安装的组件。桥接服务为必需组件；控制中心 UI 为官方 5.56 移植版（推荐安装）。

[Types]
Name: "full"; Description: "完整安装（推荐）"
Name: "compact"; Description: "仅桥接服务（自备 UI）"
Name: "custom"; Description: "自定义"; Flags: iscustom

[Components]
Name: "bridge"; Description: "桥接服务 JiaoLongCCUBridge（必需：风扇/功耗墙/降压/灯效后端）"; Types: full compact custom; Flags: fixed
Name: "ui"; Description: "机械革命控制中心 UI（官方 5.56 移植版，MSIX 应用）"; Types: full custom

[Files]
; 桥接服务（{app}\bridge）
Source: "{#Payload}\JiaoLongCCUBridge.exe"; DestDir: "{app}\bridge"; Components: bridge; Flags: ignoreversion
Source: "{#Payload}\KaronOC.dll"; DestDir: "{app}\bridge"; Components: bridge; Flags: ignoreversion restartreplace
Source: "{#Payload}\WinRing0x64.dll"; DestDir: "{app}\bridge"; Components: bridge; Flags: ignoreversion restartreplace
Source: "{#Payload}\WinRing0x64.sys"; DestDir: "{app}\bridge"; Components: bridge; Flags: ignoreversion restartreplace
Source: "{#Payload}\display_helper.py"; DestDir: "{app}\bridge"; Components: bridge; Flags: ignoreversion
; UI 负载（{app}\ui）
Source: "{#Payload}\CCU.WinUI.msix"; DestDir: "{app}\ui"; Components: ui; Flags: ignoreversion
Source: "{#Payload}\Microsoft.WindowsAppRuntime.1.7.msix"; DestDir: "{app}\ui"; Components: ui; Flags: ignoreversion
Source: "{#Payload}\JiaoLongCCU-Port.cer"; DestDir: "{app}\ui"; Components: ui; Flags: ignoreversion
Source: "{#Payload}\gamingcenter_STD.ico"; DestDir: "{app}\ui"; Components: ui; Flags: ignoreversion
; 辅助脚本与文档（{app}）
Source: "{#SrcDir}\install_service.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\install_ui.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\uninstall_bridge.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\uninstall_ui.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\使用说明.md"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; GamingCenter2 能力开关（UI 启动时读取；卸载时整键删除）
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: dword; ValueName: "AppType"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: string; ValueName: "APPTarget"; ValueData: "Customize"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: string; ValueName: "Language"; ValueData: "zh-cn"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: dword; ValueName: "CustomizeTarget"; ValueData: "56"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: string; ValueName: "AppName"; ValueData: "机械革命控制中心"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; ValueType: string; ValueName: "LanguageList"; ValueData: "en-us,zh-cn"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "ServiceLoadingReady"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: string; ValueName: "BIOS_PROJECT_ID"; ValueData: "ID6"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "IsNvGpu"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "RamFan1p5Support"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "FanSettingsSupport"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "TurboModeSupport"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "OcSettingsSupport"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "CPUPerformanceAndOverClockMenuSupport"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "KeyboardType"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "DGpuDirectConnectionSupport"; ValueData: "1"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "DispalyRefresh"; ValueData: "2"
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; ValueType: dword; ValueName: "ColorCalibrationSupport"; ValueData: "1"
; 卸载时删除整键
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2"; Flags: uninsdeletekey dontcreatekey
Root: HKA64; Subkey: "SOFTWARE\OEM\GamingCenter2\ItemSupport"; Flags: uninsdeletekey dontcreatekey

[Icons]
Name: "{group}\使用说明"; Filename: "{app}\使用说明.md"; Components: bridge
Name: "{group}\卸载蛟龙电竞控制台"; Filename: "{uninstallexe}"

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\install_service.ps1"" -Root ""{app}"""; Components: bridge; Flags: runhidden; StatusMsg: "正在注册桥接服务…"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\install_ui.ps1"" -Root ""{app}"""; Components: ui; Flags: runhidden; StatusMsg: "正在安装控制中心 UI（MSIX）…"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -Command ""explorer.exe ('shell:AppsFolder\' + (Get-AppxPackage CCU.WinUI).PackageFamilyName + '!App')"""; Description: "立即启动 机械革命控制中心"; Components: ui; Flags: postinstall nowait skipifsilent runhidden
Filename: "{sys}\shutdown.exe"; Parameters: "/r /t 10 /c ""蛟龙电竞控制台：系统将在 10 秒后重启，以使硬件控制层完全生效"""; Description: "立即重启电脑（强烈推荐：使硬件控制完全生效）"; Flags: postinstall nowait skipifsilent unchecked

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\uninstall_ui.ps1"""; Flags: runhidden
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\uninstall_bridge.ps1"""; Flags: runhidden

[Code]
const
  SelfAppName = '蛟龙电竞控制台';

{ 已知旧版控制中心服务残留（SYSTEM 键无 WOW 重定向，直接查即可） }
function LegacyServiceExists(var SvcName: String): Boolean;
begin
  Result := True;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\GCUService') then begin
    SvcName := 'GCUService'; Exit;
  end;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\GCUBridge') then begin
    SvcName := 'GCUBridge'; Exit;
  end;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\UWACPIDriver') then begin
    SvcName := 'UWACPIDriver'; Exit;
  end;
  Result := False;
end;

function MatchesLegacy(DN: String): Boolean;
var
  L: String;
begin
  L := LowerCase(DN);
  Result :=
    (Pos('mechrevo', L) > 0) or
    (Pos('机械革命', DN) > 0) or
    (Pos('gamingcenter', L) > 0) or
    (Pos('gaming center', L) > 0) or
    (Pos('controlcenter', L) > 0);
end;

{ 扫描单个注册表视图的卸载表；命中返回 True 并带回键信息 }
function ScanUninstallRoot(Root: Integer; var Desc, Uninst, ASubKey: String; var ARoot: Integer): Boolean;
var
  Names: TArrayOfString;
  i: Integer;
  Base, Sub, DN, US: String;
  Hit: Boolean;
begin
  Result := False;
  Base := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall';
  if not RegGetSubkeyNames(Root, Base, Names) then
    Exit;
  for i := 0 to GetArrayLength(Names) - 1 do begin
    Sub := Base + '\' + Names[i];
    DN := '';
    if RegQueryStringValue(Root, Sub, 'DisplayName', DN) and (Trim(DN) <> '') then begin
      if Pos(SelfAppName, DN) > 0 then
        Hit := False
      else
        Hit := MatchesLegacy(DN);
      if Hit then begin
        Desc := DN;
        US := '';
        RegQueryStringValue(Root, Sub, 'QuietUninstallString', US);
        if Trim(US) = '' then
          RegQueryStringValue(Root, Sub, 'UninstallString', US);
        ARoot := Root;
        ASubKey := Sub;
        Uninst := Trim(US);
        Result := True;
        Exit;
      end;
    end;
  end;
end;

{ 扫描两个注册表视图的卸载表 + 已知旧版服务，发现旧版控制台返回 True。
  Desc 返回名称（用于提示文案）；本安装程序只做检测与提示，不执行任何卸载操作。 }
function DetectLegacy(var Desc, Uninst: String; var ARoot: Integer; var ASubKey: String): Boolean;
var
  SvcName: String;
begin
  Result := True;
  if ScanUninstallRoot(HKLM, Desc, Uninst, ASubKey, ARoot) then
    Exit;
  if ScanUninstallRoot(HKLM64, Desc, Uninst, ASubKey, ARoot) then
    Exit;
  { 兜底：旧版服务残留但卸载表无条目 }
  if LegacyServiceExists(SvcName) then begin
    Desc := '旧版控制中心组件（残留服务 ' + SvcName + '）';
    Uninst := '';
    ARoot := 0;
    ASubKey := '';
    Exit;
  end;
  Result := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  RC: Integer;
  Desc, Uninst, SubKey: String;
  ARoot: Integer;
begin
  Result := '';

  { ============ 旧版控制台检测：只检测 + 提示，不执行卸载 ============ }
  { 静默安装（/SILENT、/VERYSILENT）时 Inno 抑制 MsgBox 并返回默认按钮（确定），
    即无人值守部署会自动继续，不阻塞。 }
  if DetectLegacy(Desc, Uninst, ARoot, SubKey) then begin
    if MsgBox(
        '检测到系统中存在旧版控制台：' #13#10 #13#10 +
        '    「' + Desc + '」' #13#10 #13#10 +
        '新版控制台与旧版不兼容：两者会同时控制风扇、功耗与灯效，导致控制冲突。' #13#10 #13#10 +
        '本安装程序不会卸载旧版控制台。强烈建议在安装完成后通过「设置 → 应用」' #13#10 +
        '手动卸载旧版，否则可能出现风扇控制异常。' #13#10 #13#10 +
        '点击「确定」继续安装；点击「取消」退出安装，待手动卸载旧版后再运行本程序。',
        mbConfirmation, MB_OKCANCEL) = IDCANCEL then begin
      Result := '已取消安装：请先手动卸载旧版控制台（' + Desc + '），再重新运行本安装程序。';
      Exit;
    end;
  end;

  { ============ 停止现有的新版桥接服务与 UI 进程（升级重装场景） ============ }
  { 第三方蛟龙游戏控制中心也持有 WinRing0 驱动句柄，必须一并关闭，否则 sys 文件覆盖失败 }
  WizardForm.StatusLabel.Caption := '正在停止现有的桥接服务与控制中心进程…';
  Exec(ExpandConstant('{sys}\net.exe'), 'stop JiaoLongCCUBridge', '', SW_HIDE, ewWaitUntilTerminated, RC);
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
       '-NoProfile -Command ""Get-Process JiaoLongCCUBridge,CCUWinUI -ErrorAction SilentlyContinue | Stop-Process -Force""',
       '', SW_HIDE, ewWaitUntilTerminated, RC);
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
       '-NoProfile -Command ""Get-Process | Where-Object { $_.Path -like ''*\JiaoLong7.3\*'' } | Stop-Process -Force""',
       '', SW_HIDE, ewWaitUntilTerminated, RC);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM "第三方蛟龙游戏控制中心.exe" /F', '', SW_HIDE, ewWaitUntilTerminated, RC);
  Sleep(3000);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if not WizardSilent() then
      MsgBox(
        '蛟龙电竞控制台安装完成！' #13#10 #13#10 +
        '本次安装对系统硬件控制层（风扇 / 功耗 / 灯效的服务与驱动）做了完整替换，' #13#10 +
        '需要重启电脑才能完全生效。' #13#10 #13#10 +
        '建议：完成页勾选「立即重启电脑」，或稍后手动重启后再使用控制台。',
        mbInformation, MB_OK);
  end;
end;
