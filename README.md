<div align="center">

# 蛟龙电竞控制台 · JiaoLongControlCenter

**机械革命「电竞控制台 5.56」在蛟龙 16 Pro 2023（MRID6）上的移植工程 —— 官方 UI 原样保留，硬件控制后端整体重写**

[![Release](https://img.shields.io/github/v/release/l2208568163-sys/JiaoLongControlCenter?label=release&color=2ea44f)](https://github.com/l2208568163-sys/JiaoLongControlCenter/releases)
[![Downloads](https://img.shields.io/github/downloads/l2208568163-sys/JiaoLongControlCenter/total?color=2ea44f)](https://github.com/l2208568163-sys/JiaoLongControlCenter/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4?logo=windows11&logoColor=white)](#-技术栈与依赖)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Last Commit](https://img.shields.io/github/last-commit/l2208568163-sys/JiaoLongControlCenter?color=orange)](https://github.com/l2208568163-sys/JiaoLongControlCenter/commits/main)
[![Stars](https://img.shields.io/github/stars/l2208568163-sys/JiaoLongControlCenter?style=social)](https://github.com/l2208568163-sys/JiaoLongControlCenter/stargazers)

[项目用途](#-项目用途) · [技术栈与依赖](#-技术栈与依赖) · [目录结构](#-目录结构) · [安装与运行](#-安装与运行) · [配置说明](#-配置说明) · [常用命令](#-常用命令) · [文档](#-文档)

</div>

---

## 📌 项目用途

官方「机械革命控制中心 5.56（GX 包）」装不进 **蛟龙 16 Pro 2023（主板 MRID6-23，同方底盘）**：硬件层驱动 `UWACPIDriver` 只绑定 `INOU0000` ACPI 设备，这台机器 BIOS 里没有；服务端 `GCUService` 的寄存器表全是 PH4/PH6 机型且代码加密。强行安装后风扇与性能控制全部失效。

本项目 **保留官方 UI，重写后端**：

> UI 经 MQTT（`127.0.0.1:13688`）与桥接服务通信。桥接实现同一套协议，但硬件操作走固件自带的 MIFS WMI（`root\WMI\MICommonInterface`），必要时才用 WinRing0 直写 EC / SMU —— 不装官方内核驱动，也不碰 EC 危险寄存器。

| 层 | 职责 | 代码位置 |
|---|---|---|
| ① 桥接服务 | 唯一控制权威，把 MQTT 指令翻译成硬件操作 | [`src/backend`](src/backend) |
| ② 官方 UI 移植 | 重打包 5.56 WinUI 为可安装 MSIX，重定向 MQTT 客户端 | [`src/pipeline`](src/pipeline) · [`src/ui-patch`](src/ui-patch) |
| ③ 第三方应用客户端化 | 旧版 WPF 控制中心改造为桥接客户端 | [`src/legacy-app`](src/legacy-app) |

新旧两套界面都只是 MQTT 客户端，控制权集中在一处，不会互抢风扇。

### 实测能力

| 能力 | 状态 | 通道 |
|---|:---:|---|
| 性能模式 / 一键强冷 / 温度墙 | ✅ | 固件 `SystemPerMode`；EC 手动占空比；MIFS fn23 TCC |
| CPU 全核降压 / 睿频 / GPU 超频 / GPU 锁频 | ✅ | WinRing0 SMU / powercfg / KaronOC / NVML |
| CPU 功耗墙 SPL / SPPT | ⚠️ | 通道可用但固件不回读，实际按默认 85/120 W |
| 限制最高频率 | ⛔ | powrprof 在本机无效（AMD CPPC 不执行），功能搁置 |
| 键盘灯效（六种）/ 关灯 | ✅ | 软件帧动画 + MIFS fn17/fn18（关灯必须 `fn18=0`） |
| Fn 键锁 / 触摸板 / Win 键锁 | ✅ | MIFS fn11/fn12 + 用户会话低级键盘钩子 |
| WiFi / 蓝牙 / 摄像头 | ✅ | PnP 设备禁用（摄像头可能被驱动否决） |
| 电池信息 | ✅ | 电池类驱动 IOCTL：设计容量 / 循环次数 / 健康度 |
| 高性能电源模式 / 深度睡眠 | ✅ | 电源计划 + overlay；深度睡眠映射 `HIBERNATEIDLE` |
| 电池三档 / OSD 开关 | ⚠️ | 状态记忆；本机无充电阈值接口 / 无 OSD 消费进程 |
| 关机 USB 给电 / 来电自启 / 电池 Logo / 电源灯 | ⛔ | 能力位为 0 或固件无对应功能号 |

<sub>✅ 实测生效 ｜ ⚠️ 部分可用 ｜ ⛔ 本机不支持</sub>

---

## 🧰 技术栈与依赖

| 项目 | 要求 |
|---|---|
| 操作系统 | Windows 11 22H2 / Windows 10 19041+（x64） |
| 目标机 .NET | 无需安装（桥接以自包含单文件发布） |
| 开发机 | .NET 10 SDK、Windows SDK（`makeappx` / `signtool`）、Python 3.10+ |
| UI 运行时 | `Microsoft.WindowsAppRuntime 1.7`（安装包内自带） |
| 权限 | 管理员：加载 WinRing0 驱动、写 `HKLM`、注册服务 |

后端依赖：`Microsoft.Extensions.Hosting.WindowsServices` 10.0.12、`MQTTnet` 4.3.7.1207、`System.Management` 10.0.12、`System.Diagnostics.PerformanceCounter` 10.0.12；原生依赖 KaronOC.dll / WinRing0x64.dll+.sys 随安装包分发。

配套工程：`src/client`（MQTTnet）、`src/ui-patch`（WindowsAppSDK 1.7 + M2Mqtt.Net）、`src/tools/dll-patcher`（dnlib 4.4.0）、`src/tools/ec-test`（无外部依赖）。安装器用 Inno Setup 6。

---

## 📁 目录结构

全部代码集中在 `src/`，安装包载荷在 `packaging/`，工程文档在 `docs/`：

```
JiaoLongControlCenter/
├── src/                              全部源码
│   ├── backend/                      桥接服务（20 个 .cs / 6153 行）
│   │   ├── Bridge.cs                 MQTT topic 路由与业务分发（1800 行）
│   │   ├── HomeControls.cs           主页卡片控制项（405 行）
│   │   ├── EcAccess.cs               EC 寄存器读写（377 行）
│   │   ├── BatteryIo.cs              电池类驱动 IOCTL（347 行）
│   │   ├── WinkeyHook.cs             Win 键低级键盘钩子（327 行）
│   │   ├── Program.cs                入口 / 服务宿主 / 自检开关（328 行）
│   │   ├── WinPower.cs               电源计划 / overlay / 休眠（318 行）
│   │   ├── UserSessionRunner.cs      用户会话内执行（301 行）
│   │   ├── KeyboardEffects.cs        键盘灯效帧动画（296 行）
│   │   ├── DeviceToggles.cs          设备开关（279 行）
│   │   ├── StateStore.cs             状态持久化（223 行）
│   │   ├── DisplayController.cs      刷新率 / 校色（215 行）
│   │   ├── Nvml.cs / Mifs.cs         GPU / 固件 WMI 通道
│   │   ├── SettingsGuard.cs          能力位校验（157 行）
│   │   ├── FanController.cs          风扇控制环（152 行）
│   │   ├── RegistrySetup.cs          GamingCenter2 注册表（107 行）
│   │   ├── MqttHost.cs / KaronOc.cs / SettingsRestore.cs
│   │   └── JiaoLongCCUBridge.csproj  .NET 10，原生依赖自动查找
│   ├── client/                       协议联调 TestClient（118 行）
│   ├── ui-patch/                     HomeMod / LogoMod / SettingsMod（2505 行）
│   ├── tools/                        ec-test、dll-patcher
│   ├── pipeline/                     rebuild_ui.py / verify_msix.py / homemod_install.ps1
│   ├── installer/                    Inno Setup 工程（setup.iss + 安装/卸载脚本 + 中文语言文件）
│   ├── legacy-app/                   第三方 WPF 应用改造（反编译源码）
│   ├── scripts/                      逐项实测脚本（39 个）
│   └── JiaoLongPort.slnx             解决方案（backend + client）
│
├── packaging/
│   └── JiaoLongCCU-Port-v1.0/        完整安装包载荷（payload/ + 安装脚本 + 使用说明）
├── docs/                             工程与技术文档（7 篇）
└── README.md
```

厂商原始包、反编译转储、运行期日志均不入库（见 `.gitignore`）。

---

## 🚀 安装与运行

### 从 Release 安装

前往 [Releases](https://github.com/l2208568163-sys/JiaoLongControlCenter/releases/latest)：

| 资产 | 说明 |
|---|---|
| `JiaoLongCCU-Setup-1.1.0.exe` | ★ Inno Setup 一键安装包（中文界面，含完整/仅桥接两种模式） |
| `JiaoLongCCU-Port-v1.1.zip` | 绿色包，解压后右键 `1-安装移植版控制台.ps1` |
| `JiaoLongCCUBridge-v1.1.zip` | 仅桥接服务 |

也可以直接用仓库里的载荷：`packaging/JiaoLongCCU-Port-v1.0/`，克隆后无需另下载。

**步骤**

1. 先关闭其他风扇 / 性能控制软件（原厂控制中心、第三方蛟龙控制中心、XTU、Ryzen Master 等）。
2. 双击 `JiaoLongCCU-Setup-1.1.0.exe`，选「完整安装」；或右键 `1-安装移植版控制台.ps1` → 使用 PowerShell 运行（管理员）。
3. 完成后桌面出现【机械革命控制中心】快捷方式。

卸载：控制面板卸载，或运行 `2-卸载移植版控制台.ps1`。

### 从源码构建

```bash
# 后端（自包含单文件）
dotnet build src/backend/JiaoLongCCUBridge.csproj -c Debug
dotnet publish src/backend/JiaoLongCCUBridge.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true

# 全部工程
dotnet build src/JiaoLongPort.slnx -c Debug

# 安装器（产物落在 packaging/）
iscc src/installer/setup.iss
```

原生依赖按「仓库内 `packaging/JiaoLongCCU-Port-v1.0/payload` → 本机 `JiaoLong7.3`」顺序查找并复制到输出目录；缺失时只告警，GPU 超频与 EC 直写不可用。

### 只装桥接服务

```bat
sc create JiaoLongCCUBridge binPath= "C:\Program Files\JiaoLongCCUBridge\JiaoLongCCUBridge.exe" start= auto
sc failure JiaoLongCCUBridge reset= 86400 actions= restart/5000/restart/5000/restart/10000
sc start JiaoLongCCUBridge
```

> 官方 UI 还依赖 `HKLM\SOFTWARE\OEM\GamingCenter2` 能力位（由完整包安装脚本写入）。只给其他 MQTT 客户端当后端时无需这些注册表。

---

## ⚙️ 配置说明

**MQTT**：`127.0.0.1:13688`，凭据 `UWPClient_User_5` / `UWPClient_Pwd888881772688_5`（沿用官方 UI 内置值，仅本机回环）。

| 方向 | Topic | 用途 |
|---|---|---|
| UI → 服务 | `Setting/Control` | 系统选项 / 电源 / 显示 |
| UI → 服务 | `Keyboard/Ctrl` | 键盘灯效 |
| UI → 服务 | `BatteryProtection/Control` | 电池模式 |
| UI → 服务 | `Home/*` | 主页卡片控制项 |
| 服务 → UI | `Setting/Status` / `Keyboard/Status` / `System/BatteryProtection` / `JiaoLong/HomeStatus` | 状态回发 |

状态回环由服务端 1 秒防回声窗口抑制。

**文件位置**

| 路径 | 内容 |
|---|---|
| `C:\Program Files\JiaoLongCCUBridge\` | 桥接服务与原生依赖 |
| `C:\ProgramData\JiaoLongCCUBridge\state.json` | 设置持久化（原子写；损坏备份为 `.corrupt`） |
| `C:\ProgramData\JiaoLongCCUBridge\bridge_YYYYMMDD.log` | 服务日志 |
| `C:\Users\Public\JiaoLongCCUBridge\` | 用户会话钩子交换目录 |
| `C:\ProgramData\CCU_Gallery\Info\` | 官方 UI 日志 |

**注册表**：`HKLM\SOFTWARE\OEM\GamingCenter2`（品牌）、`...\ItemSupport`（能力位，决定 UI 显示与服务端接受范围）、`...\MySetting`（OSD）、`HKCU\Software\JiaoLongLogoMod\CustomLogoPath`（自定义 Logo）。

**服务**：`JiaoLongCCUBridge`，LocalSystem，失败恢复 5s/5s/10s。

**环境约束**：服务在 Session 0，交互操作由 `UserSessionRunner` 在用户会话执行；`CreateProcessAsUserW` 的 `lpDesktop` 必须留空。Win 键钩子用 `Local\` 互斥体与 Public 交换目录，因为普通用户无权创建 `Global\` 互斥体。

---

## ⌨️ 常用命令

```bash
# 后端自检（只读）
JiaoLongCCUBridge.exe --battest
JiaoLongCCUBridge.exe --console

# 会改系统状态的调试入口
JiaoLongCCUBridge.exe --powertest on|off|deep <秒>
JiaoLongCCUBridge.exe --send Setting/Control '{"Action":"DEEPSLEEP_ON","Secs":900}'
JiaoLongCCUBridge.exe --ecscan / --devtest / --winkey-hook

# 协议联调
dotnet run --project src/client/TestClient.csproj -- hometest
dotnet run --project src/client/TestClient.csproj -- batterytest
dotnet run --project src/client/TestClient.csproj -- batterytest2

# 运维
Get-Service JiaoLongCCUBridge
Restart-Service JiaoLongCCUBridge

# UI 重打包与验证
python src/pipeline/rebuild_ui.py
python src/pipeline/verify_msix.py
powershell -ExecutionPolicy Bypass -File src/pipeline/homemod_install.ps1
```

---

## 🩺 常见问题

<details><summary>界面卡加载页 / 数据显示 "-"</summary>

桥接服务未启动：`Get-Service JiaoLongCCUBridge`，必要时 `Restart-Service`。
</details>

<details><summary>键盘灯关不掉</summary>

固件忽略 `fn16=0`，必须走亮度 `fn18=0`；桥接已按此实现，旧版 UI 包可能未含修复。
</details>

<details><summary>风扇曲线不生效</summary>

固件 `fn20/21` 在本机无效。独立曲线需 WinRing0 直写 EC `0xC83C/0xC83D`，且先写 `0xB20` 手动位（只能直写 0 / 0x02）。
</details>

<details><summary>摄像头开关失败</summary>

Integrated Camera 被驱动否决（`CR_REMOVE_VETOED`），`Disable-PnpDevice` 同样失败，先关闭占用程序。
</details>

<details><summary>和旧版控制中心共存</summary>

可安装共存，不能同时运行 —— 两者都会控制风扇。
</details>

---

## 📚 文档

| 文档 | 用途 |
|---|---|
| [`docs/BACKEND.md`](docs/BACKEND.md) | 后端模块职责、协议约定、构建运行 |
| [`docs/移植技术报告.md`](docs/移植技术报告.md) | 协议还原、根因分析、实测矩阵 |
| [`docs/系统选项模块逆向分析.md`](docs/系统选项模块逆向分析.md) | 系统选项页逐协议逆向 |
| [`docs/系统选项功能完善说明.md`](docs/系统选项功能完善说明.md) | 桥接侧补全与修复 |
| [`docs/键盘灯逆向分析.md`](docs/键盘灯逆向分析.md) | 键盘灯帧格式与灯效实现 |
| [`docs/电源设置模块逆向分析与移植方案.md`](docs/电源设置模块逆向分析与移植方案.md) | 电源页能力分级方案 |
| [`docs/风扇调速逆向与自定义转速失效诊断.md`](docs/风扇调速逆向与自定义转速失效诊断.md) | 固件风扇接口失效诊断 |
| `packaging/JiaoLongCCU-Port-v1.0/使用说明.md` | 面向使用者的安装说明 |

---

## ⚠️ 免责声明

本项目为**个人设备上的私有改造**，与机械革命 / 同方（UNIWILL）无关，非官方产品。涉及 EC 写入、SMU 降压、GPU 超频、WinRing0 内核驱动加载等高风险操作，**仅在 MRID6 机型验证**，风险自负。`CCU.WinUI.msix` 为官方 UI 的重签名重打包版本，版权归原厂；仓库内反编译代码仅用于互操作研究与自有设备修复，请勿商用。使用前请确认所在地区法律与厂商条款允许此类修改。

---

<div align="center"><sub>如果这个项目帮到了你，点个 ⭐ 是对作者最大的鼓励</sub></div>
