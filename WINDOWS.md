# Rhodeus Companion Windows 开发准备

在目标 Windows 电脑上开发和联调。第一版用 **C#、WinForms 和 `NotifyIcon`** 做系统托盘应用，启动后只显示托盘图标。菜单提供选板、连接状态、最近一次发送的 CPU / GPU 温度和退出。菜单收起后继续通过 BLE 发送读数。 [WinForms 托盘 API](https://learn.microsoft.com/dotnet/api/system.windows.forms.notifyicon)

## 运行托盘应用

给已刷好固件的 1.75-B 通电，退出 Mac 上的 Rhodeus Companion 以释放 BLE 连接。在仓库根目录的 PowerShell 运行：

```powershell
dotnet run --project .\windows\RhodeusCompanion.csproj
```

也可以在 Visual Studio 打开 `windows/RhodeusCompanion.csproj` 后运行。从任务栏通知区域（也可能在 **^** 里）右键小鱼图标 **Rhodeus Companion**，在「选择设备」菜单选中板子。菜单会列出蓝牙地址，方便区分多块同名板子。应用会记住所选设备。收到第一条写入应答后，托盘菜单会显示发送时间和 CPU / GPU 温度。默认发送实时读数，勾选「发送固定样本」可随时切换到联调样本。

## 开机后准备环境

1. **确认系统和蓝牙。** 按 `Win + R`，输入 `winver` 确认 Windows 11 的版本和内部版本号，再用 `ms-settings:about` 打开系统信息，确认是 x64 还是 ARM64。在「设置 → 蓝牙和设备」确认能开启蓝牙。如果实际装的是 Windows 10，先按系统版本核对工具链的支持范围。 [微软 .NET 系统支持列表](https://learn.microsoft.com/dotnet/core/install/windows)
2. **安装 .NET 10 SDK（LTS）。** 在 PowerShell 运行 `dotnet --list-sdks`，确认列表里有 `10.0.x`。使用 Visual Studio Community 2026 时，在 Installer 里选「**.NET 桌面开发**」。项目使用 `net10.0-windows10.0.22621.0`，构建时通过 NuGet 还原 Windows BLE API 引用。 [Visual Studio 下载](https://visualstudio.microsoft.com/downloads/) · [在桌面应用中使用 Windows API](https://learn.microsoft.com/windows/apps/desktop/modernize/winrt-apis-desktop-apps)
3. **安装 Git for Windows。** 在 PowerShell 运行 `git --version` 确认安装，再用 `git clone https://github.com/gnawux/RhodeCom.git` 下载仓库。已有副本时，把 `main` 更新到远程最新提交。 [Git for Windows 下载](https://github.com/git-for-windows/git/releases/latest)
4. **用 Libre Hardware Monitor 核对温度测点。** 托盘应用通过 NuGet 引入 `LibreHardwareMonitorLib`。若某项显示 `—`，可以用独立工具检查目标机是否提供该测点。有些测点需要 PawnIO 驱动或管理员权限。 [Libre Hardware Monitor 下载](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) · [NuGet 包](https://www.nuget.org/packages/LibreHardwareMonitorLib)

## BLE 联调顺序

1. **用现有固件和固定样本跑通。** 在托盘勾选「发送固定样本」。Windows 应用用 `Windows.Devices.Bluetooth` 按服务 UUID 发现板子，再向温度特征执行带应答的 GATT 写入。 [Windows BLE GATT 客户端](https://learn.microsoft.com/windows/apps/develop/devices-sensors/gatt-client) · [固件广播与写入实现](firmware/main/ble.c)
2. **确认圆屏、超时和恢复。** 连接后立即写第一份快照，之后每 2 秒写一次。下方的固定样本应在圆屏显示 `WINDOWS`、CPU 65 °C 和 GPU 52 °C，鱼缸变为偏热状态。收起托盘菜单后应继续更新。退出应用约 10 秒后应看到 `READING EXPIRED`。重新启动应用，再关开蓝牙，确认两种情况下都能重连并恢复读数。
3. **切换到实时温度。** 取消勾选「发送固定样本」，核对托盘和圆屏读数。Libre Hardware Monitor 优先读取 CPU 封装温度和 GPU 核心温度。CPU 读数缺失时，如果 Core Temp 正在运行，应用会读取其共享内存中最高的核心温度。GPU 读数缺失时，x64 应用尝试通过已安装的 AMD 显卡驱动读取 ADLX GPU Edge 温度。缺失的温度字段填 `-32768`，两项都缺失时热状态填 `255`。 [Core Temp 共享内存](https://www.alcpu.com/CoreTemp/developers.html) · [AMD ADLX 温度接口](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX/blob/V1.4/SDK/Include/IPerformanceMonitoring.h) · [温度快照协议](DESIGN.md#第一阶段--mac-通过-ble-驱动鱼缸)

| 联调参数 | 值 |
| --- | --- |
| GATT 服务 UUID | `6A8B71E0-9D62-4F4C-B0AA-65E3B73E8A44` |
| 温度特征 UUID | `6A8B71E1-9D62-4F4C-B0AA-65E3B73E8A44` |
| 固定样本（十六进制） | `01 02 01 8A 02 08 02` |

实时模式以可用测点中最高的热状态驱动鱼缸。初始阈值如下，单位为 °C。

| 测点 | 偏热 | 严重 | 临界 |
| --- | ---: | ---: | ---: |
| CPU 封装或核心 | 75 | 85 | 95 |
| GPU 核心或 AMD Edge | 70 | 80 | 90 |
| GPU 热点（核心温度缺失时） | 85 | 95 | 105 |

已在 Ryzen 7 6800H 的 Radeon 核显上验证 Edge 温度。使用随显卡驱动安装的 `amdadlx64.dll`，普通用户权限即可读取。

## 可选的风扇数据

Windows 在现有 GATT 服务 `6A8B71E0-9D62-4F4C-B0AA-65E3B73E8A44` 下查找可带应答写入的风扇特征 `6A8B71E2-9D62-4F4C-B0AA-65E3B73E8A44`。发现特征并获得有效风扇读数时，Windows 在温度写入成功后发送一条独立的 ASCII 消息。已刷固件的设备继续接收现有 7 字节温度消息。

| 消息示例 | 含义 |
| --- | --- |
| `Fan=66%` | PWM 占空比 66% |
| `Fan=33.2%,RPM=1234` | PWM 占空比 33.2%，转速 1234 RPM |
| `RPM=1234` | 仅有转速读数 |

`Fan` 是带 `%` 的 0–100 百分比字符串，最多一位小数，小数点用 `.`。`RPM` 是 0–65535 的十进制整数。字段用一个逗号连接，顺序为 `Fan`、`RPM`。消息从第一个字段开始，以最后一个值结尾，最多 19 字节，适合在默认 ATT MTU 下写入。固件可把每条消息视为完整的风扇读数，缺失字段当作无读数，两项均不可用时 Windows 跳过发送。接收端可沿用约 10 秒的超时规则，让风扇数据独立过期。

M600 的 `Fan` 取指定 BIOS 上实测可读的 PWM7。需要已安装 PawnIO 且以管理员权限运行托盘应用。托盘显示主机采集到的读数。Windows 只在 Libre Hardware Monitor 提供一个明确标为 CPU 风扇的转速传感器时加入 `RPM`。M600 实测尚无有效 RPM。 [Windows 遥测研究记录](WINDOWS-TELEMETRY-NOTES.md)

## 单独验证 USB Audio

用能传数据的 **USB-A 转 USB-C** 线接板子，接上外置扬声器，在圆屏打开 **USB AUDIO**。板子会重启。在 Windows「设置 → 系统 → 声音」里查找 **RhodeCom** 输出和输入，分别播放测试音和录一段话。Windows 自带 USB Audio Class 2.0 驱动，这项测试可以在开始写托盘应用前做。关闭圆屏上的 USB AUDIO 后，再用同一条线检查设备管理器里是否出现刷机串口。当前固件的 Windows 音频枚举、录放和串口切换都待实机确认。 [Windows USB 音频驱动](https://learn.microsoft.com/windows-hardware/drivers/audio/usb-2-0-audio-drivers) · [音频固件与刷写](README.md#mac-usb-音频试用)
