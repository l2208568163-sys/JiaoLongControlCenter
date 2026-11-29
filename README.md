<div align="center">

# 蛟龙电竞控制台（移植版）

把机械革命「电竞控制台 5.56」搬到蛟龙 16 Pro 2023（MRID6）：官方界面保留，硬件后端重写。

[![Release](https://img.shields.io/github/v/release/l2208568163-sys/JiaoLongControlCenter?label=release&color=2ea44f)](https://github.com/l2208568163-sys/JiaoLongControlCenter/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)](https://github.com/l2208568163-sys/JiaoLongControlCenter)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![Last commit](https://img.shields.io/github/last-commit/l2208568163-sys/JiaoLongControlCenter?color=orange)](https://github.com/l2208568163-sys/JiaoLongControlCenter/commits/main)

</div>

<table>
  <tr>
    <td><img src="docs/images/home.png" alt="主页"></td>
    <td><img src="docs/images/system.png" alt="系统"></td>
  </tr>
  <tr>
    <td><img src="docs/images/light.png" alt="键盘背光"></td>
    <td><img src="docs/images/power.png" alt="电源设置"></td>
  </tr>
</table>

## 这是什么

官方 `ControlCenter_5.56.60.34_Mechrevo_GX.exe` 只适配同方 PH4/PH6 准系统。它的硬件驱动 `UWACPIDriver` 绑定 ACPI 设备 `INOU0000`，MRID6 的 BIOS 里没有这个设备；服务端 `GCUService` 的寄存器表按旧机型写死，代码加密。强行安装的结果是界面能打开，风扇和性能控制全部失效。

这个项目换了个做法：官方 UI 与后端之间靠 MQTT（`127.0.0.1:13688`）通信，那就实现同一套协议的服务端 `JiaoLongCCUBridge`，把 UI 下发的指令翻译成这台机器真正能用的硬件调用；UI 只做重打包（去掉应用商店入口、注入主页与设置页补丁、自签重签名），界面逻辑不动。新旧两套前端都只是 MQTT 客户端，控制权集中在一个服务里，不会互相抢风扇。

硬件通道按风险从低到高选：

| 通道 | 负责的功能 |
|---|---|
| MIFS WMI（`root\WMI\MICommonInterface`） | 性能模式、风扇锁速、温度、键盘灯、Fn 锁、触摸板、独显直连 |
| WinRing0 | EC 手动占空比、SMU 全核降压（这两项固件没有接口） |
| KaronOC / NVML | GPU 超频、锁频与监控 |
| 电池类驱动 IOCTL | 设计容量、循环次数、健康度等 WMI 取不到的电池数据 |
| Windows API | 电源计划与 overlay、刷新率、sRGB 校色、PnP 设备开关 |

## 功能与实测状态

| 功能 | 状态 | 说明 |
|---|:---:|---|
| 性能模式（办公 / 均衡 / 狂暴 / 自定义） | ✅ | 走固件 `SystemPerMode` |
| 一键强冷 | ✅ | EC 手动占空比 100%，实测约 5800 RPM |
| CPU 功耗墙 SPL / SPPT / FPPT、温度墙 | ✅ | 固件 fn23 只写不读，靠频率响应间接验证 |
| CPU 全核降压 | ✅ | WinRing0 → SMU，0–50 步 |
| 睿频开关 | ✅ | `powercfg` boost mode |
| 限制最高频率 | — | powrprof 写入本机不生效（AMD CPPC 不执行），已搁置 |
| GPU 超频 / 锁频 | ✅ | KaronOC P0 偏移 / NVML `SetGpuLockedClocks` |
| 键盘灯效与关灯 | ✅ | 六种效果由服务端帧动画实现；关灯必须走亮度 `fn18=0` |
| Fn 键锁 / 触摸板 / Win 键锁 | ✅ | 固件 fn11/fn12 + 用户会话低级键盘钩子 |
| WiFi / 蓝牙 / 摄像头 | ✅ | PnP 设备禁用；摄像头可能被驱动否决 |
| 电池信息 | ✅ | IOCTL 读设计容量、循环次数、健康度 |
| 高性能电源模式 / 深度睡眠 | ✅ | 电源计划 + overlay；深度睡眠映射 `HIBERNATEIDLE` |
| 电池三档 / OSD 开关 / 关机 USB 供电 / 来电自启 | ⚠️ | 本机无对应固件接口，仅状态回显 |

## 代码结构

| 目录 | 内容 |
|---|---|
| `src/backend` | 桥接服务，20 个源文件约 6300 行，负责 MQTT 协议、状态持久化和全部硬件调用 |
| `src/ui-patch` | 注入官方 UI 的辅助库：主页控制面板、Logo 自定义、设置页精简 |
| `src/pipeline` | 官方 MSIX 的解包、打补丁、重签名与校验脚本 |
| `src/installer` | Inno Setup 安装器工程（`setup.iss` 与安装/卸载脚本） |
| `src/client` | 协议联调用的控制台客户端 |
| `src/tools` | EC 寄存器探测、固件 WMI 探针、dnlib 补丁工具 |
| `src/legacy-app` | 旧版 WPF 控制中心的改造源码，控制通道同样接到桥接服务 |
| `src/scripts` | 调试与实测脚本，多数需要管理员权限 |
| `packaging/JiaoLongCCU-Port-v1.0` | 绿色包：桥接服务、重签名 UI、运行时依赖与安装脚本 |

厂商原始安装包、反编译转储和运行期日志不入库，`.gitignore` 里已排除。

## 安装

### 环境要求

- Windows 11 22H2（10.0.22621）及以上，x64。安装器带版本检查，绿色包脚本没有，但同样只在这类系统上验证过。
- 管理员权限：加载 WinRing0 驱动、写 `HKLM\SOFTWARE\OEM\GamingCenter2`、注册服务都需要。
- 目标机不需要预装 .NET，桥接服务是自包含单文件。
- 安装前退出其他风扇或性能控制软件（原厂控制中心、第三方「蛟龙游戏控制中心」、XTU、Ryzen Master 等），否则会争抢 EC 控制权。

### 方式一：安装器

从 [Releases](https://github.com/l2208568163-sys/JiaoLongControlCenter/releases/latest) 下载 `JiaoLongCCU-Setup-1.1.2.exe`。安装包 106 MB，超过 GitHub 单文件 50 MB 的上限，所以只放在 Releases，不进仓库；也可以自行编译：`iscc src/installer/setup.iss`，产物落在 `packaging/`。双击后选择组件：「完整安装」装桥接服务和官方 UI，「仅桥接服务」适合已经有自己前端的情况。安装器是 32 位模式，默认落到 `C:\Program Files (x86)\JiaoLongCCU`，桥接服务在其中的 `bridge` 子目录。

### 方式二：绿色包

解压 `packaging/JiaoLongCCU-Port-v1.0`，右键 `1-安装移植版控制台.ps1`，选择「使用 PowerShell 运行」。脚本会停止旧实例、把桥接服务复制到 `C:\Program Files\JiaoLongCCUBridge`、注册并启动服务、写入注册表能力位、导入 UI 签名证书、安装 WindowsAppRuntime 与 `CCU.WinUI.msix`、创建桌面快捷方式。卸载运行同目录的 `2-卸载移植版控制台.ps1`。

### 方式三：只装桥接服务

把 `payload` 里的 `JiaoLongCCUBridge.exe`、`KaronOC.dll`、`WinRing0x64.dll`、`WinRing0x64.sys`、`display_helper.py` 放到同一目录，管理员命令行执行：

```bat
sc create JiaoLongCCUBridge binPath= "C:\Program Files\JiaoLongCCUBridge\JiaoLongCCUBridge.exe" start= auto
sc failure JiaoLongCCUBridge reset= 86400 actions= restart/5000/restart/5000/restart/10000
sc start JiaoLongCCUBridge
```

桥接服务启动时会自己写 `GamingCenter2` 的能力位和品牌配置，这些键不依赖安装器；但官方 UI 还要求导入签名证书、安装 WindowsAppRuntime，这两步由完整包的安装脚本完成。

### 验证

```powershell
Get-Service JiaoLongCCUBridge
Get-Content "C:\ProgramData\JiaoLongCCUBridge\bridge_$(Get-Date -Format yyyyMMdd).log" -Tail 20
```

状态应为 `Running`，日志里能看到 `=== JiaoLongCCUBridge started ===`，之后没有反复的 ERROR。

只读自检（不改任何设置）：

```powershell
$exe = (Get-CimInstance Win32_Service -Filter "Name='JiaoLongCCUBridge'").PathName.Trim('"')
& $exe --battest
```

会打印电池设计容量、满充容量、循环次数、健康度和当前电源计划。数值与本机实际相符即说明服务能访问硬件。

## 从源码构建

需要 .NET 10 SDK；重打包 UI 还需要 Windows SDK（`makeappx` / `signtool`）与 Python 3.10+；生成安装包需要 Inno Setup 6。

```bash
dotnet build src/JiaoLongPort.slnx -c Debug

# 自包含单文件
dotnet publish src/backend/JiaoLongCCUBridge.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true

# 安装包，产物落在 packaging/
iscc src/installer/setup.iss
```

原生依赖按「仓库内 `packaging/JiaoLongCCU-Port-v1.0/payload` → 本机 `JiaoLong7.3`」的顺序查找并复制到输出目录；两处都没有时只给告警，GPU 超频和 EC 直写不可用。

## 文档

| 文档 | 内容 |
|---|---|
| [`docs/BACKEND.md`](docs/BACKEND.md) | 后端模块职责、MQTT 协议、构建与运行 |
| [`docs/移植技术报告.md`](docs/移植技术报告.md) | 协议还原过程、逐项根因、实测矩阵 |
| [`docs/系统选项模块逆向分析.md`](docs/系统选项模块逆向分析.md) | 系统选项页的协议与能力位 |
| [`docs/系统选项功能完善说明.md`](docs/系统选项功能完善说明.md) | 系统选项的服务端补全与修复 |
| [`docs/键盘灯逆向分析.md`](docs/键盘灯逆向分析.md) | 键盘灯帧格式与灯效实现 |
| [`docs/电源设置模块逆向分析与移植方案.md`](docs/电源设置模块逆向分析与移植方案.md) | 电源页能力分级方案 |
| [`docs/风扇调速逆向与自定义转速失效诊断.md`](docs/风扇调速逆向与自定义转速失效诊断.md) | 风扇接口失效诊断与闭环实现 |

## 说明

- 本项目是个人设备上的改造，与机械革命 / 同方无关，非官方产品。
- EC 占空比直写和 SMU 降压属于有风险的操作，只在一台 MRID6 上验证过，换机型不保证适用。
- `CCU.WinUI.msix` 是官方 UI 的重签名重打包版本，版权归原厂；仓库内反编译代码仅用于互操作研究，请勿商用。
