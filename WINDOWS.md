# Rhodeus Companion Windows 开发准备

在目标 Windows 电脑上开发和联调。第一版用 **C#、WinForms 和 `NotifyIcon`** 做系统托盘应用，启动后只显示托盘图标。菜单提供选板、连接状态、最近一次发送的 CPU / GPU 温度和退出。菜单收起后继续通过 BLE 发送读数。 [WinForms 托盘 API](https://learn.microsoft.com/dotnet/api/system.windows.forms.notifyicon)

## 开机后准备环境

1. **确认系统和蓝牙。** 按 `Win + R`，输入 `winver` 确认 Windows 11 的版本和内部版本号，再用 `ms-settings:about` 打开系统信息，确认是 x64 还是 ARM64。在「设置 → 蓝牙和设备」确认能开启蓝牙。如果实际装的是 Windows 10，先按系统版本核对工具链的支持范围。 [微软 .NET 系统支持列表](https://learn.microsoft.com/dotnet/core/install/windows)
2. **安装 Visual Studio Community 2026。** 在 Visual Studio Installer 里选「**.NET 桌面开发**」，确认安装了 **.NET 10 SDK（LTS）** 和 **Windows 11 SDK**。在 PowerShell 运行 `dotnet --list-sdks`，确认列表里有 `10.0.x`。新建项目时选 C# 的「Windows 窗体应用」模板，框架选 .NET 10。项目可用 `net10.0-windows10.0.22621.0` 引用 Windows 的 BLE API。 [Visual Studio 下载](https://visualstudio.microsoft.com/downloads/) · [在桌面应用中使用 Windows API](https://learn.microsoft.com/windows/apps/desktop/modernize/winrt-apis-desktop-apps)
3. **安装 Git for Windows。** 在 PowerShell 运行 `git --version` 确认安装，再用 `git clone https://github.com/gnawux/RhodeCom.git` 下载仓库。已有副本时，把 `main` 更新到远程最新提交。 [Git for Windows 下载](https://github.com/git-for-windows/git/releases/latest)
4. **用 Libre Hardware Monitor 核对温度测点。** 在目标机上打开独立工具，看有没有 CPU 封装温度和 GPU 温度，记下可用的传感器名称。有些测点需要管理员权限，底层硬件访问也可能需要 PawnIO 驱动。托盘应用接入真实温度时通过 NuGet 引入 `LibreHardwareMonitorLib`。 [Libre Hardware Monitor 下载](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) · [NuGet 包](https://www.nuget.org/packages/LibreHardwareMonitorLib)

## BLE 联调顺序

1. **用现有固件和固定样本跑通。** 给已刷入 Rhodeus Companion 固件的 1.75-B 供电，退出会自动连接它的 Mac 菜单栏应用。Windows 应用用 `Windows.Devices.Bluetooth` 按服务 UUID 发现板子，再向温度特征执行带应答的 GATT 写入。设备名 `Rhodeus Companion` 在扫描响应里，若要显示该名称可启用主动扫描。 [Windows BLE GATT 客户端](https://learn.microsoft.com/windows/apps/develop/devices-sensors/gatt-client) · [固件广播与写入实现](firmware/main/ble.c)
2. **确认圆屏、超时和恢复。** 连接后立即写第一份快照，之后每 2 秒写一次。下方的固定样本应在圆屏显示 `WINDOWS`、CPU 65 °C 和 GPU 52 °C，鱼缸变为偏热状态。收起托盘菜单后应继续更新。停发约 10 秒后应看到 `READING EXPIRED`。关开蓝牙后确认重连并恢复读数。
3. **切换到真实温度。** 优先读取 CPU 封装和 GPU 温度，用各传感器配置的阈值映射热状态。缺失的温度字段填 `-32768`，热状态无法判断时填 `255`。用目标机的 Libre Hardware Monitor 核对托盘和圆屏读数。 [温度快照协议](DESIGN.md#第一阶段--mac-通过-ble-驱动鱼缸)

| 联调参数 | 值 |
| --- | --- |
| GATT 服务 UUID | `6A8B71E0-9D62-4F4C-B0AA-65E3B73E8A44` |
| 温度特征 UUID | `6A8B71E1-9D62-4F4C-B0AA-65E3B73E8A44` |
| 固定样本（十六进制） | `01 02 01 8A 02 08 02` |

## 单独验证 USB Audio

用能传数据的 **USB-A 转 USB-C** 线接板子，接上外置扬声器，在圆屏打开 **USB AUDIO**。板子会重启。在 Windows「设置 → 系统 → 声音」里查找 **RhodeCom** 输出和输入，分别播放测试音和录一段话。Windows 自带 USB Audio Class 2.0 驱动，这项测试可以在开始写托盘应用前做。关闭圆屏上的 USB AUDIO 后，再用同一条线检查设备管理器里是否出现刷机串口。当前固件的 Windows 音频枚举、录放和串口切换都待实机确认。 [Windows USB 音频驱动](https://learn.microsoft.com/windows-hardware/drivers/audio/usb-2-0-audio-drivers) · [音频固件与刷写](README.md#mac-usb-音频试用)
