# Rhodeus Companion 整体设计

Rhodeus Companion 是一台给 Windows 和 macOS 用的桌面设备。它用圆屏上的鱼缸展示电脑的温度，给没有内置音频输出的 Windows 电脑当扬声器，也能用触屏和转动动作操作电脑。名字来自鳑鲏属（*Rhodeus*），小鱼的动作和水色一起提示电脑的热状态。

## 硬件与连接

第一版用现有的 **微雪 ESP32-S3-Touch-AMOLED-1.75-B（SKU 31262）** 和套装里的 **8 Ω、2 W 扬声器**。这块板有 466 × 466 圆形触屏、QMI8658 六轴 IMU、双麦克风、8 MB PSRAM 和 16 MB 闪存。Windows 可用一根支持数据传输的 **USB-A 转 USB-C** 线同时供电和传音频，Mac 可通过 USB-C 数据线连接。 [微雪板卡文档](https://docs.waveshare.com/ESP32-S3-Touch-AMOLED-1.75) · [ZenGadget 板卡对照](../ZenGadget/hardware/board-comparison.md)

```mermaid
flowchart LR
    host["Windows 或 Mac"]
    board["Rhodeus Companion · 1.75-B"]
    host -->|"BLE GATT · CPU、GPU 温度与热状态"| board
    board -->|"BLE HID · 媒体键和快捷键"| host
    host -->|"USB Audio Class · 系统音频"| board
    board -->|"USB Audio Class · 麦克风音频"| host
    board --> screen["圆屏鱼缸"]
    board --> speaker["扬声器"]
    microphones["双麦克风"] --> board
```

温度和按键共用一个 BLE 设备身份。电脑端小程序向自定义 GATT 服务写入温度，系统通过标准蓝牙 HID 接收按键。首版按一台活动的 BLE 主机设计，Windows 和 Mac 可以切换使用。温度来源和按键目标跟随当前 BLE 主机，播放来自接 USB 的主机。日常默认把两条连接接到同一台电脑。原生蓝牙音频需要额外的音频硬件，因为 ESP32-S3 缺少经典蓝牙和标准 LE Audio 所需的等时传输。 [Espressif 蓝牙芯片对照](https://docs.espressif.com/projects/esp-idf/en/stable/esp32/api-guides/bt-architecture/overview.html) · [Espressif BLE HID 示例](https://github.com/espressif/esp-idf/tree/v5.5.6/examples/bluetooth/esp_hid_device) · [Espressif LE Audio 示例](https://github.com/espressif/esp-idf/tree/master/examples/bluetooth/esp_ble_audio/bap/unicast_server)

## 温度鱼缸

- **macOS 采集**通过 `ProcessInfo.thermalState` 获取系统热状态。第一批摄氏度读数来自 Apple M1 系列的 SMC 测点，CPU 和 GPU 各显示该组可读测点的最高值，已在 M1 Pro 上验证。缺少摄氏度时，鱼缸仍可按系统热状态变化。 [Stats 传感器说明](https://github.com/exelban/stats#sensors-show-incorrect-cpugpu-core-count) · [Apple 热状态 API](https://developer.apple.com/documentation/foundation/processinfo/thermalstate-swift.enum)
- **Windows 采集**以 LibreHardwareMonitor 为起点，优先读取 CPU 封装和 GPU 温度。可读的传感器随机器变化，部分读数需要管理员权限。用主机端按传感器配置的阈值，把读数映射成热状态。 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
- **温度快照**携带主机系统、可用的 CPU / GPU 摄氏度和热状态。初始调试值为每 2 秒发送一次，板子按最后一次收到快照的时间判断新鲜度，超过 10 秒标出「读数已过期」，收到新值后恢复。单项传感器缺失时显示 `—`。切换主机时等到新主机发来第一份快照再显示读数。
- **鱼缸表现**用用户提供照片里左下方那条朝左的鳑鲏，保留原照的鳞片、蓝色侧线和橙色鳍缘。把它从照片中抠成透明素材，尾部轻弯形成摆尾动作。圆屏顶部显示主机和 CPU / GPU 温度，小鱼居中，热状态文字与 USB Audio 开关在下方。 [鱼体素材](design/bitterling.png)
- **水色与动作**从正常的青绿、偏热的暖琥珀，逐步过渡到严重时的铜红和临界时的暗赤。小鱼正常时悠缓巡游，偏热时偶尔短冲，严重时加快摆尾并更频繁地掉头，临界时连续短冲和急转，显得焦躁。读数过期时水色转灰蓝，小鱼慢漂，并明确显示「读数已过期」。热状态回落时可加滞后，减少水色在阈值边缘来回切换。 [可切换状态的圆屏预览](design/aquarium-preview.html) · [正常状态预览图](design/aquarium-preview.png)

### 第一阶段 · Mac 通过 BLE 驱动鱼缸

这一阶段交付一个 Mac 菜单栏应用和一个 1.75-B 固件。验收时从菜单栏选择板子即可连接，圆屏显示这台 Mac 的热状态。

- **Mac 应用**用 SwiftUI 的 `MenuBarExtra` 提供菜单栏图标。点开菜单可选择 Rhodeus Companion、查看连接状态和最近一次发送的数据，或退出应用。应用用 Core Bluetooth 的 `CBCentralManager` 按服务 UUID 扫描并连接。菜单收起后继续采集和发送。先用 `ProcessInfo.thermalState` 作为真实数据源，有可用的 SMC 摄氏度读数后再填充 CPU / GPU 字段。首次使用按 macOS 提示授予蓝牙访问权限。 [Apple 菜单栏 API](https://developer.apple.com/documentation/swiftui/menubarextra) · [Apple Core Bluetooth](https://developer.apple.com/documentation/corebluetooth/cbcentralmanager) · [Apple 蓝牙权限说明](https://developer.apple.com/documentation/bundleresources/information-property-list/nsbluetoothalwaysusagedescription)
- **ESP32 固件**用 ESP-IDF 和 NimBLE，将板子作为 BLE 外设广播，并提供一个自定义 GATT 服务和一个温度快照写入特征。复用 ZenGadget 的 1.75-B 显示初始化和 LVGL 鱼缸。收到合法快照后把最新值交给 UI 任务，蓝牙回调结束后由 UI 更新色彩、鱼的动作和读数。 [Espressif NimBLE 外设示例](https://github.com/espressif/esp-idf/tree/v5.5.6/examples/bluetooth/nimble/bleprph) · [ZenGadget 固件配置](../ZenGadget/firmware/README.md)
- **连接与恢复**由 Mac 应用发现服务和特征后立即发送第一份快照，随后每 2 秒写入一次。写入使用带应答的 GATT 写操作。断连后板子恢复广播，应用自动重连已选设备，连接恢复后立即发送新值。圆屏从「等待 Mac」进入实时鱼缸，数据超时显示「读数已过期」。

两端采用同一个版本化的 7 字节快照。Mac 和 Windows 后续可以复用它。

| 字节 | 字段 | 编码 |
| --- | --- | --- |
| 0 | 协议版本 | 首版为 `1` |
| 1 | 主机系统 | `1` 为 macOS，`2` 为 Windows |
| 2 | 系统热状态 | `0` 正常，`1` 偏热，`2` 严重，`3` 临界，`255` 未知 |
| 3–4 | CPU 温度 | 小端序有符号 16 位整数，单位为 0.1 °C，`-32768` 表示无读数 |
| 5–6 | GPU 温度 | 与 CPU 温度使用同一编码 |

验收先用固定样本确认水色、游动节奏和数字的变化，再切回真实 Mac 热状态，收起菜单后确认板子继续收到数据。缺失的摄氏度显示 `—`，仍可按热状态呈现鱼缸。最后停发数据并断开蓝牙，确认过期提示和重连恢复。

## 音频与操作

**USB 音频。** `RhodeCom` 通过 USB Audio Class 2.0 提供 **48 kHz、16 位**的单声道播放和双声道录音。播放经 I²S、ES8311 和板载功放输出，双麦克风由 ES7210 采集。Mac 上已用两路麦克风同时录到板载扬声器播放的短音。乐鑫文档提示 UAC 的 macOS 兼容选项可能影响 Windows 识别，当前固件的 Windows 枚举、播放、录音和音量行为仍需实测。 [Espressif USB 音频文档](https://docs.espressif.com/projects/esp-iot-solution/en/latest/usb/usb_device/usb_device_uac.html) · [Windows USB Audio 驱动](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/usb-2-0-audio-drivers) · [1.75-B 音频驱动](https://github.com/waveshareteam/Waveshare-ESP32-components/blob/fb1948e5d82a6b979b2a410f8680f6600e9e8723/bsp/esp32_s3_touch_amoled_1_75/esp32_s3_touch_amoled_1_75.c#L251-L331)

**触屏切换 USB 模式。** 圆屏下方的 USB AUDIO 开关会保存所选模式并重启板子。打开时 Mac 枚举为 RhodeCom 声卡，关闭时同一 USB-C 连接切回 USB Serial/JTAG 刷机串口。已在 Mac 上验证关掉声卡后可以直接刷写，刷机重启后仍保持音频关闭，BLE 鱼缸自动重连。

**转动调音量。** 按住屏上的音量图标，以当前姿态为起点。顺时针转过一格发一次音量加，逆时针发一次音量减，松手结束。手势期间保持屏幕朝向，结束后恢复自动转屏。音量键作用于当前配对电脑的输出，验收时确认选中 Rhodeus 扬声器后调节生效。若某台主机上的 USB 输出无法通过媒体键调节，可以把手势映射到板载扬声器增益。

**触屏快捷键。** 静音、播放或暂停使用标准 HID 媒体键，系统快捷键按主机映射。例如截屏在 Windows 上发 `Win+Shift+S`，在 Mac 上发 `⌘+Shift+4`。系统负责接收 HID 按键，电脑端小程序负责温度采集和发送。 [Windows HID 支持](https://learn.microsoft.com/en-us/windows-hardware/drivers/hid/hid-transports) · [Mac 蓝牙输入设备](https://support.apple.com/guide/mac-help/connect-a-wireless-accessory-blth1004/mac)

## 固件与性能

从 ZenGadget 的 ESP-IDF 5.5.6、LVGL 9 和 `amoled-1.75b` 板卡配置起步，复用显示、触控、IMU、局部刷屏和鱼缸动画的实现。温度快照、热状态表现和 HID 映射放在 Rhodeus 的应用层。扩展到 1.75C、1.8 V2 或 2.16 时复用应用逻辑，按各自板卡配置初始化屏幕、触控和音频。 [ZenGadget 固件配置与旋转实现](../ZenGadget/firmware/README.md)

圆屏一张 RGB565 全帧约 **424 KiB**，大画布和图形资源优先使用 PSRAM。动画从 ZenGadget 现有的约 **20 次/秒**更新节奏起步，只重画小鱼和随读数变化的区域。音频使用独立缓冲和 I²S DMA，优先及时供给音频。实测记录音频缓冲欠载和片内可用内存，尤其关注转屏时的表现。 [ZenGadget 鱼缸代码](../ZenGadget/firmware/main/quota_aquarium.c#L402) · [圆屏分条传输代码](../ZenGadget/firmware/boards/round_amoled.c#L46)

## 实现与实机验证顺序

1. **在 Mac 上跑通 BLE 信息显示。** 先实现 Mac 应用、ESP32 温度服务和圆屏鱼缸。验证真实热状态传输、可用的 CPU / GPU 读数、缺失读数、断连过期和重连恢复。
2. **在 Mac 上接入 USB 播放。** 音频测试版的 USB 声音设备名为 `RhodeCom`。已经实测一路扬声器和两路麦克风以 48 kHz 同时录放。系统音量调节仍要单独验证。 [音频测试配置和操作](README.md#mac-usb-音频试用)
3. **在 Mac 上接入 BLE HID 并验证三项并行。** 加入触屏静音、转动音量和 `⌘+Shift+4` 截屏。持续播放系统声音，期间更新温度、游鱼、转屏并反复操作快捷键。检查声音有无断续，画面和按键是否跟手，BLE 断开和恢复时 USB 播放是否平稳。
4. **移植并验证 Windows。** 用 A 转 C 数据线试用 Mac 阶段的固件，必要时调整 Windows 的 UAC 配置。接入 LibreHardwareMonitor 和 Windows 快捷键映射，再重复音频、温度、按键及并行验证。
5. **验证会议录音。** 用较长的语音分别测试单独录音和同时录放，再根据效果决定是否需要回声消除。

已在手头的 Mac 和 1.75-B 上验证 BLE 信息显示、USB 播放和双麦输入。第 3 项完成后验收 Mac 综合原型，第 4 项完成后验收跨平台首版。Windows 上的 USB 兼容性和长时间并行运行仍待实测。
