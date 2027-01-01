import Foundation

enum HeatLevel: UInt8, CaseIterable {
    case nominal = 0
    case fair
    case serious
    case critical
    case unknown = 255

    init(_ systemState: ProcessInfo.ThermalState) {
        switch systemState {
        case .nominal: self = .nominal
        case .fair: self = .fair
        case .serious: self = .serious
        case .critical: self = .critical
        @unknown default: self = .unknown
        }
    }

    var label: String {
        switch self {
        case .nominal: "正常"
        case .fair: "偏热"
        case .serious: "严重"
        case .critical: "临界"
        case .unknown: "未知"
        }
    }
}

struct ThermalSnapshot {
    let level: HeatLevel
    var cpuTenths: Int16? = nil
    var gpuTenths: Int16? = nil

    static func sample(for level: HeatLevel) -> Self {
        switch level {
        case .nominal: .init(level: level, cpuTenths: 510, gpuTenths: 430)
        case .fair: .init(level: level, cpuTenths: 670, gpuTenths: 560)
        case .serious: .init(level: level, cpuTenths: 820, gpuTenths: 700)
        case .critical: .init(level: level, cpuTenths: 940, gpuTenths: 810)
        case .unknown: .init(level: level)
        }
    }

    var payload: Data {
        var bytes: [UInt8] = [1, 1, level.rawValue]
        for temperature in [cpuTenths, gpuTenths] {
            let bits = UInt16(bitPattern: temperature ?? .min)
            bytes.append(UInt8(truncatingIfNeeded: bits))
            bytes.append(UInt8(bits >> 8))
        }
        return Data(bytes)
    }

    var summary: String {
        var fields = [level.label]
        if let cpuTenths { fields.append("CPU \(Double(cpuTenths) / 10) °C") }
        if let gpuTenths { fields.append("GPU \(Double(gpuTenths) / 10) °C") }
        return fields.joined(separator: " · ")
    }
}
