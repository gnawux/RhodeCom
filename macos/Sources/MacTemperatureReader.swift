import Darwin
import Foundation
import IOKit

final class MacTemperatureReader {
    private enum SMC {
        static let method: UInt32 = 2
        static let readValue: UInt8 = 5
        static let readInfo: UInt8 = 9

        // Offsets in AppleSMC's 80-byte key request and response.
        static let length = 80
        static let size = 28
        static let type = 32
        static let result = 40
        static let command = 42
        static let value = 48
    }

    private struct Key {
        let code: UInt32
        let size: UInt32
        let type: UInt32
    }

    private static let floatType = fourCC("flt ")
    private static let fixedPointType = fourCC("sp78")
    private var connection: io_connect_t = 0
    private var cpuKeys: [Key] = []
    private var gpuKeys: [Key] = []

    init() {
        guard Self.isM1Family else { return }
        let service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("AppleSMC"))
        guard service != 0 else { return }
        defer { IOObjectRelease(service) }
        guard IOServiceOpen(service, mach_task_self_, 0, &connection) == KERN_SUCCESS else {
            connection = 0
            return
        }

        cpuKeys = ["Tp09", "Tp0T", "Tp01", "Tp05", "Tp0D", "Tp0H", "Tp0L", "Tp0P", "Tp0X", "Tp0b"]
            .compactMap(keyInfo)
        gpuKeys = ["Tg05", "Tg0D", "Tg0L", "Tg0T"].compactMap(keyInfo)
    }

    deinit {
        if connection != 0 { IOServiceClose(connection) }
    }

    func read() -> (cpuTenths: Int16?, gpuTenths: Int16?) {
        (hottest(cpuKeys), hottest(gpuKeys))
    }

    private static var isM1Family: Bool {
        var length = 0
        guard sysctlbyname("machdep.cpu.brand_string", nil, &length, nil, 0) == 0, length > 0 else {
            return false
        }
        var bytes = [CChar](repeating: 0, count: length + 1)
        guard sysctlbyname("machdep.cpu.brand_string", &bytes, &length, nil, 0) == 0 else { return false }
        let model = bytes.withUnsafeBufferPointer { String(cString: $0.baseAddress!) }
        return model == "Apple M1" || model.hasPrefix("Apple M1 ")
    }

    private static func fourCC(_ key: String) -> UInt32 {
        key.utf8.reduce(0) { ($0 << 8) | UInt32($1) }
    }

    private func keyInfo(_ name: String) -> Key? {
        let code = Self.fourCC(name)
        guard let info = exchange(SMC.readInfo, key: code) else { return nil }
        let (size, type) = info.withUnsafeBytes { buffer in
            (buffer.loadUnaligned(fromByteOffset: SMC.size, as: UInt32.self),
             buffer.loadUnaligned(fromByteOffset: SMC.type, as: UInt32.self))
        }
        guard (size == 4 && type == Self.floatType) || (size == 2 && type == Self.fixedPointType) else {
            return nil
        }
        return Key(code: code, size: size, type: type)
    }

    private func hottest(_ keys: [Key]) -> Int16? {
        keys.compactMap(temperature).max()
    }

    private func temperature(_ key: Key) -> Int16? {
        guard let data = exchange(SMC.readValue, key: key.code, size: key.size) else { return nil }
        let celsius: Double
        if key.type == Self.floatType {
            let bits = data.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: SMC.value, as: UInt32.self) }
            celsius = Double(Float(bitPattern: bits))
        } else {
            let bits = (UInt16(data[SMC.value]) << 8) | UInt16(data[SMC.value + 1])
            celsius = Double(Int16(bitPattern: bits)) / 256
        }
        guard (0.1...125).contains(celsius) else { return nil }
        return Int16((celsius * 10).rounded())
    }

    private func exchange(_ command: UInt8, key: UInt32, size: UInt32 = 0) -> [UInt8]? {
        var input = [UInt8](repeating: 0, count: SMC.length)
        var output = input
        input.withUnsafeMutableBytes {
            $0.storeBytes(of: key, as: UInt32.self)
            $0.storeBytes(of: size, toByteOffset: SMC.size, as: UInt32.self)
            $0[SMC.command] = command
        }
        var outputSize = output.count
        let result = input.withUnsafeBytes { request in
            output.withUnsafeMutableBytes { response in
                IOConnectCallStructMethod(connection, SMC.method, request.baseAddress, request.count,
                                          response.baseAddress, &outputSize)
            }
        }
        guard result == KERN_SUCCESS, outputSize == SMC.length, output[SMC.result] == 0 else { return nil }
        return output
    }
}
