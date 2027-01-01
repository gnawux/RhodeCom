import Combine
import CoreBluetooth
import Foundation
import OSLog

final class BluetoothClient: NSObject, ObservableObject, CBCentralManagerDelegate, CBPeripheralDelegate {
    private static let serviceID = CBUUID(string: "6A8B71E0-9D62-4F4C-B0AA-65E3B73E8A44")
    private static let snapshotID = CBUUID(string: "6A8B71E1-9D62-4F4C-B0AA-65E3B73E8A44")
    private static let savedDeviceKey = "preferredPeripheral"
    private static let log = Logger(subsystem: "io.github.gnawux.rhodeus-companion", category: "BLE")

    struct Device: Identifiable {
        let peripheral: CBPeripheral
        let name: String
        var id: UUID { peripheral.identifier }
    }

    @Published private(set) var status = "正在启动蓝牙"
    @Published private(set) var devices: [Device] = []
    @Published private(set) var lastSent: ThermalSnapshot?
    @Published private(set) var selectedID: UUID?
    @Published private(set) var demoLevel: HeatLevel?

    private var central: CBCentralManager!
    private var active: CBPeripheral?
    private var characteristic: CBCharacteristic?
    private var pending: ThermalSnapshot?
    private var timer: Timer?
    private var retry: DispatchWorkItem?
    private lazy var temperatures = MacTemperatureReader()

    override init() {
        selectedID = UserDefaults.standard.string(forKey: Self.savedDeviceKey).flatMap(UUID.init(uuidString:))
        super.init()
        central = CBCentralManager(delegate: self, queue: .main)
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in self?.publish() }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    deinit {
        timer?.invalidate()
        retry?.cancel()
    }

    func select(_ device: Device) {
        guard central.state == .poweredOn else { return }
        selectedID = device.id
        UserDefaults.standard.set(device.id.uuidString, forKey: Self.savedDeviceKey)
        connect(device.peripheral)
    }

    func setDemoLevel(_ level: HeatLevel?) {
        demoLevel = level
        lastSent = nil
        publish()
    }

    private func connect(_ peripheral: CBPeripheral) {
        guard active !== peripheral else { return }
        retry?.cancel()
        retry = nil
        if let active { central.cancelPeripheralConnection(active) }
        clearConnection()
        active = peripheral
        peripheral.delegate = self
        status = "正在连接"
        central.stopScan()
        central.connect(peripheral)
    }

    private func clearConnection() {
        active = nil
        characteristic = nil
        pending = nil
        lastSent = nil
    }

    private func scan() {
        guard central.state == .poweredOn else { return }
        status = selectedID == nil ? "正在寻找设备" : "正在寻找上次连接的设备"
        central.scanForPeripherals(withServices: [Self.serviceID])
    }

    private func retryScan() {
        retry?.cancel()
        guard central.state == .poweredOn else { return }
        let work = DispatchWorkItem { [weak self] in self?.scan() }
        retry = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1, execute: work)
    }

    private func publish() {
        guard let active, let characteristic, pending == nil else { return }
        let snapshot: ThermalSnapshot
        if let demoLevel {
            snapshot = ThermalSnapshot.sample(for: demoLevel)
        } else {
            let reading = temperatures.read()
            snapshot = ThermalSnapshot(level: HeatLevel(ProcessInfo.processInfo.thermalState),
                                       cpuTenths: reading.cpuTenths, gpuTenths: reading.gpuTenths)
        }
        pending = snapshot
        active.writeValue(snapshot.payload, for: characteristic, type: .withResponse)
    }

    func centralManagerDidUpdateState(_ central: CBCentralManager) {
        switch central.state {
        case .poweredOn:
            scan()
        default:
            retry?.cancel()
            clearConnection()
            devices = []
            switch central.state {
            case .poweredOff: status = "蓝牙已关闭"
            case .unauthorized: status = "请在系统设置中允许蓝牙访问"
            case .unsupported: status = "这台 Mac 不支持 BLE"
            default: status = "正在启动蓝牙"
            }
        }
    }

    func centralManager(_ central: CBCentralManager, didDiscover peripheral: CBPeripheral,
                        advertisementData: [String: Any], rssi RSSI: NSNumber) {
        let name = advertisementData[CBAdvertisementDataLocalNameKey] as? String
            ?? peripheral.name ?? "Rhodeus Companion"
        if !devices.contains(where: { $0.id == peripheral.identifier }) {
            devices.append(Device(peripheral: peripheral, name: name))
        }
        if peripheral.identifier == selectedID { connect(peripheral) }
        else if selectedID == nil { status = "请选择设备" }
    }

    func centralManager(_ central: CBCentralManager, didConnect peripheral: CBPeripheral) {
        guard active === peripheral else { return }
        peripheral.discoverServices([Self.serviceID])
    }

    func centralManager(_ central: CBCentralManager, didFailToConnect peripheral: CBPeripheral, error: Error?) {
        connectionEnded(peripheral, message: "连接失败，正在重试")
    }

    func centralManager(_ central: CBCentralManager, didDisconnectPeripheral peripheral: CBPeripheral, error: Error?) {
        connectionEnded(peripheral, message: "连接已断开，正在重连")
    }

    private func connectionEnded(_ peripheral: CBPeripheral, message: String) {
        guard active === peripheral else { return }
        clearConnection()
        devices.removeAll { $0.id == peripheral.identifier }
        status = message
        retryScan()
    }

    func peripheral(_ peripheral: CBPeripheral, didDiscoverServices error: Error?) {
        guard active === peripheral else { return }
        guard error == nil, let service = peripheral.services?.first(where: { $0.uuid == Self.serviceID }) else {
            central.cancelPeripheralConnection(peripheral)
            return
        }
        peripheral.discoverCharacteristics([Self.snapshotID], for: service)
    }

    func peripheral(_ peripheral: CBPeripheral, didDiscoverCharacteristicsFor service: CBService, error: Error?) {
        guard active === peripheral else { return }
        guard error == nil,
              let output = service.characteristics?.first(where: { $0.uuid == Self.snapshotID && $0.properties.contains(.write) })
        else {
            central.cancelPeripheralConnection(peripheral)
            return
        }
        characteristic = output
        status = "已连接"
        publish()
    }

    func peripheral(_ peripheral: CBPeripheral, didWriteValueFor characteristic: CBCharacteristic, error: Error?) {
        guard active === peripheral, self.characteristic === characteristic else { return }
        let completed = pending
        pending = nil
        guard error == nil else {
            status = "写入失败，将重试"
            return
        }
        status = "已连接"
        if lastSent == nil, let completed {
            Self.log.info("First acknowledged snapshot: \(completed.summary, privacy: .public)")
        }
        lastSent = completed
    }
}
