import AppKit
import SwiftUI

@main
struct RhodeusApp: App {
    @StateObject private var bluetooth = BluetoothClient()

    var body: some Scene {
        MenuBarExtra("Rhodeus Companion", systemImage: "fish") {
            Text(bluetooth.status)
            if let snapshot = bluetooth.lastSent {
                Text("已发送 · \(snapshot.summary)")
            }

            if !bluetooth.devices.isEmpty {
                Divider()
                ForEach(bluetooth.devices) { device in
                    Button {
                        bluetooth.select(device)
                    } label: {
                        if device.id == bluetooth.selectedID {
                            Label(device.name, systemImage: "checkmark")
                        } else {
                            Text(device.name)
                        }
                    }
                }
            }

            Divider()
            Button(bluetooth.demoLevel == nil ? "✓ Mac 实时热状态" : "Mac 实时热状态") {
                bluetooth.setDemoLevel(nil)
            }
            Section("鱼缸测试 · 示例") {
                ForEach(HeatLevel.allCases.filter { $0 != .unknown }, id: \.self) { level in
                    Button(bluetooth.demoLevel == level ? "✓ \(level.label)" : level.label) {
                        bluetooth.setDemoLevel(level)
                    }
                }
            }
            Divider()
            Button("退出 Rhodeus Companion") { NSApplication.shared.terminate(nil) }
                .keyboardShortcut("q")
        }
    }
}
