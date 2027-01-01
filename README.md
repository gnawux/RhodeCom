# Rhodeus Companion

给 Mac 用的第一版 BLE 鱼缸。Mac 菜单栏应用发送系统热状态，微雪 **ESP32-S3-Touch-AMOLED-1.75-B** 根据收到的数据改变水色和中华鳑鲏的游动节奏。 [整体设计](DESIGN.md) · [圆屏预览](design/aquarium-preview.html)

## 装到手头的 Mac 和 1.75-B

在仓库根目录构建并打开菜单栏应用，适用于 macOS 13 或更新版本。

```sh
./macos/build.sh
open "macos/build/Rhodeus Companion.app"
```

用 USB 数据线接上 1.75-B。激活 ESP-IDF 5.5.6 后，在 `firmware` 里查询串口并刷写。把下面的示例端口换成这块板实际出现的 `/dev/cu.usbmodem…`。刷写会把目标板的现有固件替换成 Rhodeus Companion。

```sh
cd firmware
ls /dev/cu.*
idf.py -p /dev/cu.usbmodem1101 flash monitor
```

## 试用

1. 授予 macOS 蓝牙权限，打开菜单栏鱼形图标，选择 **Rhodeus Companion**。圆屏从 `WAITING FOR MAC` 切到 Mac 当前的系统热状态。
2. 在鱼形图标的菜单里，从「鱼缸测试 · 示例」直接选择热状态。鱼缸从青绿过渡到暖色，小鱼逐渐增加短冲、摆尾和急转。选回「Mac 实时热状态」继续接收真实数据。实时模式按 macOS 系统热状态驱动鱼缸，Apple M1 系列的 CPU 和 GPU 分别显示该组可读测点的最高温度，缺失读数显示横线。温度采集已在 M1 Pro 上验证，示例模式使用固定摄氏度。
3. 收起菜单确认仍然更新。退出 Mac 应用约 10 秒后，圆屏会显示 `READING EXPIRED`。重新打开应用后，它会查找上次选择的开发板并恢复发送。

## 更新圆屏素材

固件使用从圆屏预览导出的位图，日常构建直接使用仓库中的素材。改动小鱼或水色后，用 Node.js 22 和本机的 Google Chrome 重新导出。

```sh
node design/export-firmware-art.mjs
```
