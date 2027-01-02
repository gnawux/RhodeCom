# 在 M600 上追踪温度与风扇读数

这次实验用的是 DMI 标为 `Win element M600`、BIOS 版本为 `SR500P01_P5C2V20` 的 Ryzen 7 6800H 小主机。目标是让 Windows 给圆屏发送可解释的温度和风扇数据，同时找出每个读数到底来自哪个传感器或接口。

## CPU 温度从哪里来

普通权限下，Libre Hardware Monitor 列出了 `Core (Tctl/Tdie)`，但初次实测值为 `0.00 °C`。同一台电脑的 Core Temp 能显示 CPU 温度。检查运行中的驱动发现，Core Temp 加载了自己的 `ALSysIO64.sys`。Core Temp 官方描述了通过 AMD 硬件寄存器换算温度的原理，6800H 的具体寄存器选择未公开。 [Core Temp 工作原理](https://www.alcpu.com/CoreTemp/howitworks.html)

本机 Core Temp 的共享内存接口版本为 v2，能读到 8 个核心温度，字段表里没有单独的 Tdie。Windows 托盘在 Libre Hardware Monitor 读不到 CPU 温度时，取这 8 项的最高有效值。Core Temp 最小化到托盘时继续更新，完全退出后共享读数消失。 [Core Temp 共享内存文档](https://www.alcpu.com/CoreTemp/developers.html)

Libre Hardware Monitor 通过 PawnIO 读取 AMD SMN 温度寄存器 `0x00059800`。Linux `k10temp` 也从这个地址读取 Zen 的温控值。安装 PawnIO 后，以管理员权限运行探针，`Core (Tctl/Tdie)` 能读出真实数据，后面的负载实验就用它作为 CPU 温度。管理员权限是本机驱动访问的实测条件。 [Libre Hardware Monitor AMD 源码](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LibreHardwareMonitorLib/Hardware/Cpu/Amd17Cpu.cs) · [Linux `k10temp`](https://github.com/torvalds/linux/blob/master/drivers/hwmon/k10temp.c)

## 核显温度

Libre Hardware Monitor 在这块核显上只给出了 `GPU VR SoC`。我们通过 AMD 显卡驱动自带的 ADLX 接口检测到 `GPU Edge`，普通权限测试读到 46–50 °C。Edge 是 GPU 芯片边缘的温度，当前设备报告 Hotspot 不可用。这个数据已作为 Windows 托盘的 GPU 温度后备来源，并通过 BLE 写入圆屏。 [AMD ADLX 温度定义](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX/blob/V1.4/SDK/Include/IPerformanceMonitoring.h)

## 顺着 Linux 驱动找风扇

ADLX 对核显返回风扇测速不支持。Windows `Win32_Fan` 和 Libre Hardware Monitor 也没有列出这台主机的风扇 RPM。M600 有 PCI ID 为 `1022:790b` 的 AMD SMBus 控制器，Linux 使用 `i2c-piix4` 枚举其适配器。本机 Windows 的 AMD INF 给该设备配置的是空服务。这个枚举结果只确认有 SMBus 主机，风扇测速的控制芯片需要另外定位。 [Linux `i2c-piix4`](https://github.com/torvalds/linux/blob/master/drivers/i2c/busses/i2c-piix4.c)

在 `lm-sensors` 的讨论里，另一台 DMI 名称相同的 M600 被 `sensors-detect` 探到了 ID 为 `0x5571` 的 ITE EC。社区已有基于这颗芯片的机型专用驱动。Lenovo 示例通过 Super I/O 和 I2EC 读测速计数，Minisforum N5 示例走该机型固件的 PMC2 命令。它们提供了调查方法，也解释了为什么相同的 EC 芯片不能直接套用另一块主板的风扇映射。 [M600 实测讨论](https://github.com/lm-sensors/lm-sensors/issues/400#issuecomment-3733987329) · [Lenovo I2EC 读法](https://github.com/dels07/ideapad-it5571-fan) · [Minisforum N5 驱动](https://github.com/ltdstudio/minisforum-n5-it5571)

在当前 Windows 会话下，PawnIO 探针从 Super I/O 配置端口 `0x4E` 和 I2EC 寄存器窗口两边都读到了 `0x5571`。先测了两个通道，再根据芯片的 PWM 寄存器图补测第三个。三路计数都是 0，且数据有效位都没有置位。芯片资料对 I2EC 读取这些测速寄存器的可靠性也有保留。 [IT5571 资料出处](https://github.com/lm-sensors/lm-sensors/issues/400#issuecomment-3413334184)

## PWM 阶梯实验

我们读取引脚复用、PWM 计数和周期，确认 PWM6、PWM7 是已配置的 PWM 输出。初次静态采样中 PWM6 约 30%，PWM7 已能随时间变化。为看清二者和 CPU 的关系，测试用低优先级线程逐步加负载，用 Windows 累计 CPU 时间计算实际利用率。以管理员权限运行采集，每 2 秒同时记录 `Tctl/Tdie`、Core Temp 最高核心温度、PWM6、PWM7 和 `TACH0A` 有效位。实验预设 85 °C 停止加负载，实际完成约 108 秒共 54 个样本。

| 阶段 | 持续 | CPU 利用率中位数 | `Tctl/Tdie` | PWM6 | 阶段末 PWM7 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 空闲 | 14 秒 | 4.8% | 49.6–56.9 °C | 30.1% | 33.2% |
| 2 线程 | 20 秒 | 16.7% | 59.8–64.9 °C | 30.1% | 48.8% |
| 4 线程 | 22 秒 | 27.9% | 69.2–73.9 °C | 30.1% | 57.4% |
| 8 线程 | 22 秒 | 52.7% | 76.0–81.0 °C | 30.1–34.0% | 66.0% |
| 降温 | 30 秒 | 3.4% | 67.2 °C 降到 48.4 °C | 34.0% | 44.1% |

PWM7 是对这轮 CPU 负载响应最明显的一路。撤载约两秒后，温度从 80.8 °C 降到 67.2 °C，PWM7 仍为 66.0%。它随后以约每秒 0.8 个百分点回落。这个形状像是固件对输出做了缓起缓落，或对温度做了滤波。这次实验能测到滞后和变化速率，无法从这组数据确定固件使用的算法。PWM6 只在最高负载段后半段上升，随后 30 秒始终保持 34.0%。

`TACH0A` 是采样中唯一复用成测速功能的选中输入，54 次采样仍没有有效反馈。把 PWM7 当作 CPU 散热器控制信号是目前的工作假设，板上接线还没有核实。占空比能表示固件的控制动作，实际 RPM 需要可信的测速反馈。

## 顺带读到的其他数据

ADC 有四路有效的 10 位原始计数。补采时 `ADC0` 为 336–337，`ADC1` 为 358–360，`ADC2` 为 899，`ADC4` 为 439–440。前四个 ADC 槽使用输入选择字段，后四个使用独立启用位，初次解析曾漏掉已启用的 ADC4。主板接线、参考电压和分压比例还未确认，所以记录原始值。

从 Windows 保存的 ACPI 表里找到了 EC 的 `DIEH`、`TS1H` 等字段。在 `TZ01._TMP` 里，`DIEH` 处于条件分支。管理员读取 Windows 的该热区得到约 20 °C，正好等于 `_TMP` 的默认值，所以这项读数还无法证明是实时 CPU 温度。

Windows 托盘把已验证机型上的 PWM7 作为 `Fan` 发送。`RPM` 只来自明确标为 CPU 风扇、且有效的转速传感器。两者走可选特征，便于后续在 Mac 上单独实现固件接收。 [风扇 BLE 格式](WINDOWS.md#可选的风扇数据)
