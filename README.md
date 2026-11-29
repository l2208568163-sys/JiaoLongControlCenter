# 蛟龙电竞控制台（移植版）

把机械革命「电竞控制台 5.56」搬到蛟龙 16 Pro 2023（MRID6）上：官方界面保留，硬件后端重写。

## 项目思路

官方 `ControlCenter_5.56.60.34_Mechrevo_GX.exe` 只适配同方 PH4/PH6 准系统。它的硬件驱动 `UWACPIDriver` 绑定 ACPI 设备 `INOU0000`，MRID6 的 BIOS 里没有这个设备；服务端 `GCUService` 的寄存器表也按旧机型写死，代码加密。强行安装的结果是界面能打开，风扇和性能控制全部失效。

官方 UI 与后端之间靠 MQTT（`127.0.0.1:13688`）通信。本项目实现同一套协议的服务端 `JiaoLongCCUBridge`，把 UI 下发的指令翻译成这台机器真正能用的硬件调用；UI 只做重打包（去掉应用商店入口、注入主页与设置页补丁、自签重签名），界面逻辑不动。这样新旧两套前端都只是 MQTT 客户端，控制权集中在一个服务里，不会互相抢风扇。

硬件通道按风险从低到高选：

| 通道 | 负责的功能 |
|---|---|
| MIFS WMI（`root\WMI\MICommonInterface`） | 性能模式、风扇锁速、温度、键盘灯、Fn 锁、触摸板、独显直连 |
| WinRing0 | EC 手动占空比、SMU 全核降压（这两项固件没有接口） |
| KaronOC / NVML | GPU 超频、锁频与监控 |
| 电池类驱动 IOCTL | 设计容量、循环次数、健康度等 WMI 取不到的电池数据 |
| Windows API | 电源计划与 overlay、刷新率、sRGB 校色、PnP 设备开关 |

有些 UI 项目在这台机器上没有对应的固件接口，服务端只做状态回显，不产生实际写入（电池三档、OSD 开关、关机 USB 供电、来电自启等）；「限制最高频率」因为 AMD CPPC 不执行 powrprof 的写入，实测无效，已搁置。

代码分为几块：

| 目录 | 内容 |
|---|---|
| `src/backend` | 桥接服务，20 个源文件约 6300 行，负责 MQTT 协议、状态持久化和全部硬件调用 |
| `src/ui-patch` | 注入官方 UI 的辅助库：主页控制面板、Logo 自定义、设置页精简 |
| `src/pipeline` | 官方 MSIX 的解包、打补丁、重签名与校验脚本 |
| `src/installer` | Inno Setup 安装器工程（`setup.iss` 与安装/卸载脚本） |
| `src/client` | 协议联调用的控制台客户端 |
| `src/tools` | EC 寄存器探测、dnlib 补丁工具 |
| `src/legacy-app` | 旧版 WPF 控制中心的改造源码，控制通道同样接到桥接服务 |
| `src/scripts` | 调试与实测脚本，多数需要管理员权限，按需使用 |
| `packaging/JiaoLongCCU-Port-v1.0` | 绿色包：桥接服务、重签名 UI、运行时依赖与安装脚本 |

厂商原始安装包、反编译转储和运行期日志不入库，`.gitignore` 里已排除。

EC 占空比直写和 SMU 降压属于有风险的操作，本项目只在一台 MRID6 上验证过，换机型不保证适用。

## 安装方法

### 环境依赖

- Windows 11 22H2（10.0.22621）及以上，x64。安装器里带了版本检查，绿色包脚本没有，但同样只在这类系统上验证过。
- 管理员权限：加载 WinRing0 驱动、写 `HKLM\SOFTWARE\OEM\GamingCenter2`、注册服务都需要。
- 目标机不需要预装 .NET，桥接服务是自包含单文件。
- 安装前先退出其他风扇或性能控制软件（原厂控制中心、第三方「蛟龙游戏控制中心」、XTU、Ryzen Master 等），否则会争抢 EC 控制权。
- 只有自行编译或重打包时才需要：.NET 10 SDK、Windows SDK（`makeappx` / `signtool`）、Python 3.10+、Inno Setup 6。

### 安装步骤

**方式一：安装器**

Releases 里是 `JiaoLongCCU-Setup-1.1.0.exe`；仓库里的安装器工程已经更新到 1.1.2，执行 `iscc src/installer/setup.iss` 会在 `packaging/` 下生成 `JiaoLongCCU-Setup-1.1.2.exe`（安装包体积大，未入库）。双击后选择组件：「完整安装」装桥接服务和官方 UI，「仅桥接服务」适合已经有自己前端的情况。安装器是 32 位模式，默认落到 `C:\Program Files (x86)\JiaoLongCCU`，桥接服务在其中的 `bridge` 子目录；装完会在桌面和开始菜单建立快捷方式。

**方式二：绿色包**

解压 `packaging/JiaoLongCCU-Port-v1.0`，右键 `1-安装移植版控制台.ps1`，选择「使用 PowerShell 运行」。脚本会依次停止旧实例、把桥接服务复制到 `C:\Program Files\JiaoLongCCUBridge`、注册并启动服务、写入注册表能力位、导入 UI 签名证书、安装 WindowsAppRuntime 与 `CCU.WinUI.msix`、创建桌面快捷方式。卸载运行同目录的 `2-卸载移植版控制台.ps1`。

**方式三：只装桥接服务**

把 `payload` 里的 `JiaoLongCCUBridge.exe`、`KaronOC.dll`、`WinRing0x64.dll`、`WinRing0x64.sys`、`display_helper.py` 放到同一目录，管理员命令行执行：

```bat
sc create JiaoLongCCUBridge binPath= "C:\Program Files\JiaoLongCCUBridge\JiaoLongCCUBridge.exe" start= auto
sc failure JiaoLongCCUBridge reset= 86400 actions= restart/5000/restart/5000/restart/10000
sc start JiaoLongCCUBridge
```

桥接服务启动时会自己写 `GamingCenter2` 的能力位和品牌配置，这些键不依赖安装器；但官方 UI 还要求导入签名证书、安装 WindowsAppRuntime，这两步由完整包的安装脚本完成，只装桥接服务时没有。

**从源码构建**

```bash
dotnet build src/JiaoLongPort.slnx -c Debug
dotnet publish src/backend/JiaoLongCCUBridge.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true
iscc src/installer/setup.iss        # 产物落在 packaging/
```

原生依赖会按「仓库内 `packaging/JiaoLongCCU-Port-v1.0/payload` → 本机 `JiaoLong7.3`」的顺序查找并复制到输出目录；两处都没有时只给告警，GPU 超频和 EC 直写不可用。

### 验证

```powershell
Get-Service JiaoLongCCUBridge
```

状态应为 `Running`。再确认启动日志：

```powershell
Get-Content "C:\ProgramData\JiaoLongCCUBridge\bridge_$(Get-Date -Format yyyyMMdd).log" -Tail 20
```

应能看到 `=== JiaoLongCCUBridge started ===`，之后没有反复的 ERROR。

只读自检（不改任何设置）：

```powershell
$exe = (Get-CimInstance Win32_Service -Filter "Name='JiaoLongCCUBridge'").PathName.Trim('"')
& $exe --battest
```

会打印电池设计容量、满充容量、循环次数、健康度和当前电源计划。数值与本机实际相符即说明服务已能访问硬件。

最后打开桌面上的「机械革命控制中心」，首页应能看到 CPU / GPU 温度、频率和双风扇转速；数据在动，说明 UI 与桥接服务的 MQTT 链路正常。
