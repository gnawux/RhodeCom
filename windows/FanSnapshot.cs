using System.Globalization;
using System.Text;

namespace RhodeusCompanion;

internal readonly record struct HostSnapshot(ThermalSnapshot Thermal, FanSnapshot Fan = default);

internal readonly record struct FanSnapshot(float? DutyPercent, int? Rpm)
{
    private string? DutyText => DutyPercent is >= 0 and <= 100
        ? DutyPercent.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%"
        : null;
    private string? RpmText => Rpm is >= 0 and <= ushort.MaxValue
        ? Rpm.Value.ToString(CultureInfo.InvariantCulture)
        : null;

    public byte[]? Encode()
    {
        string? duty = DutyText;
        string? rpm = RpmText;
        string? text = (duty, rpm) switch
        {
            (not null, not null) => $"Fan={duty},RPM={rpm}",
            (not null, null) => $"Fan={duty}",
            (null, not null) => $"RPM={rpm}",
            _ => null,
        };
        return text is null ? null : Encoding.ASCII.GetBytes(text);
    }

    public string? Summary => (DutyText, RpmText) switch
    {
        ({ } duty, { } rpm) => $"PWM {duty} · {rpm} RPM",
        ({ } duty, null) => $"PWM {duty}",
        (null, { } rpm) => $"{rpm} RPM",
        _ => null,
    };
}
