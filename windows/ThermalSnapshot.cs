using System.Buffers.Binary;

namespace RhodeusCompanion;

internal enum HeatLevel : byte
{
    Nominal = 0,
    Fair = 1,
    Serious = 2,
    Critical = 3,
    Unknown = 255,
}

internal readonly record struct ThermalSnapshot(HeatLevel Heat, short? CpuTenths, short? GpuTenths)
{
    public static ThermalSnapshot Demo { get; } = new(HeatLevel.Fair, 650, 520);

    public byte[] Encode()
    {
        byte[] payload = [1, 2, (byte)Heat, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(3), CpuTenths ?? short.MinValue);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(5), GpuTenths ?? short.MinValue);
        return payload;
    }

    public string Temperatures => $"CPU {Format(CpuTenths)} · GPU {Format(GpuTenths)}";

    private static string Format(short? tenths) => tenths is short value ? $"{value / 10.0:0.#} °C" : "—";
}
