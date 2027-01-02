using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;

namespace RhodeusCompanion;

internal static class CoreTempReader
{
    // The extended Core Temp SDK mapping starts with the original structure.
    // https://www.alcpu.com/CoreTemp/developers.html
    private const int MaxCores = 256;
    private const int MaxPackages = 128;
    private const int TjMaxOffset = MaxCores * sizeof(uint);
    private const int CoreCountOffset = TjMaxOffset + MaxPackages * sizeof(uint);
    private const int PackageCountOffset = CoreCountOffset + sizeof(uint);
    private const int TemperatureOffset = PackageCountOffset + sizeof(uint);
    private const int FahrenheitOffset = TemperatureOffset + (MaxCores + 4) * sizeof(float) + 100;
    private const int DeltaToTjMaxOffset = FahrenheitOffset + 1;
    private const int DataSize = DeltaToTjMaxOffset + 1;

    public static float? ReadCelsius() => ReadMapping("CoreTempMappingObjectEx") ?? ReadMapping("CoreTempMappingObject");

    private static float? ReadMapping(string name)
    {
        try
        {
            using var mapping = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < DataSize)
            {
                return null;
            }

            var bytes = new byte[DataSize];
            return view.ReadArray(0, bytes, 0, bytes.Length) == bytes.Length ? ReadHighestTemperature(bytes) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static float? ReadHighestTemperature(ReadOnlySpan<byte> bytes)
    {
        uint coresPerPackage = BinaryPrimitives.ReadUInt32LittleEndian(bytes[CoreCountOffset..]);
        uint packages = BinaryPrimitives.ReadUInt32LittleEndian(bytes[PackageCountOffset..]);
        if (coresPerPackage is 0 or > MaxCores || packages is 0 or > MaxPackages || coresPerPackage * packages > MaxCores)
        {
            return null;
        }

        bool fahrenheit = bytes[FahrenheitOffset] != 0;
        bool deltaToTjMax = bytes[DeltaToTjMaxOffset] != 0;
        int coreCount = (int)(coresPerPackage * packages);
        float? highest = null;
        for (int core = 0; core < coreCount; core++)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(bytes[(TemperatureOffset + core * sizeof(float))..]);
            if (deltaToTjMax)
            {
                int package = core / (int)coresPerPackage;
                uint tjMax = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(TjMaxOffset + package * sizeof(uint))..]);
                value = tjMax - value;
            }

            float celsius = fahrenheit ? (value - 32) * (5f / 9f) : value;
            if (celsius is > 0 and <= 150 && (highest is null || celsius > highest.Value))
            {
                highest = celsius;
            }
        }

        return highest;
    }
}
