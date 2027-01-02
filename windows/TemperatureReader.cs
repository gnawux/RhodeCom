using System.ComponentModel;
using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

namespace RhodeusCompanion;

internal sealed class TemperatureReader : IDisposable
{
    private static readonly string[] CpuPackageSensors =
        ["CPU Package", "Core (Tdie)", "Core (Tctl/Tdie)", "CPU Die (average)", "Core (Tctl)", "Core Max"];

    private readonly Computer computer = new() { IsCpuEnabled = true, IsGpuEnabled = true };
    private readonly AdlxGpuTemperatureReader adlx = new();
    private readonly M600FanReader m600Fan = new();
    private bool opened;

    private readonly record struct Temperature(float Celsius, HeatLevel Heat);

    public Task<HostSnapshot> ReadAsync(CancellationToken cancellation) => Task.Run(Read, cancellation);

    private HostSnapshot Read()
    {
        var (cpu, gpu, rpm) = ReadHardwareMonitor();
        if (cpu is null && CoreTempReader.ReadCelsius() is float coreTemperature)
        {
            cpu = ClassifyCpu(coreTemperature);
        }
        if (gpu is null && adlx.ReadCelsius() is float edgeTemperature)
        {
            gpu = ClassifyGpuCore(edgeTemperature);
        }

        var thermal = new ThermalSnapshot(Warmer(cpu, gpu)?.Heat ?? HeatLevel.Unknown, ToTenths(cpu), ToTenths(gpu));
        return new(thermal, new(m600Fan.ReadDutyPercent(), rpm));
    }

    private (Temperature? Cpu, Temperature? Gpu, int? Rpm) ReadHardwareMonitor()
    {
        if (!opened)
        {
            try
            {
                computer.Open();
                opened = true;
            }
            catch (Exception error) when (HardwareAccessFailed(error))
            {
                Trace.TraceWarning("Could not open temperature sensors: {0}", error.Message);
                return (null, null, null);
            }

            try
            {
                computer.IsMotherboardEnabled = true;
            }
            catch (Exception error) when (HardwareAccessFailed(error))
            {
                Trace.TraceWarning("Could not open motherboard fan sensors: {0}", error.Message);
            }
        }

        Temperature? cpu = null;
        Temperature? gpu = null;
        int? rpm = null;
        foreach (var device in computer.Hardware)
        {
            if (!TryUpdate(device))
            {
                continue;
            }

            if (device.HardwareType == HardwareType.Motherboard)
            {
                rpm ??= ReadCpuFanRpm(device);
                continue;
            }

            var sensors = device.Sensors.Where(sensor => sensor.SensorType == SensorType.Temperature
                && sensor.Value is > 0 and <= 150).ToArray();
            switch (device.HardwareType)
            {
                case HardwareType.Cpu:
                    cpu = Warmer(cpu, ReadCpu(sensors));
                    break;
                case HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.GpuNvidia:
                    gpu = Warmer(gpu, ReadGpu(sensors));
                    break;
            }
        }

        return (cpu, gpu, rpm);
    }

    private static int? ReadCpuFanRpm(IHardware motherboard)
    {
        var sensor = motherboard.SubHardware.Where(TryUpdate).Prepend(motherboard)
            .SelectMany(device => device.Sensors)
            .FirstOrDefault(item => item.SensorType == SensorType.Fan && item.Value is >= 0 and <= ushort.MaxValue
                && (item.Name.StartsWith("CPU Fan", StringComparison.OrdinalIgnoreCase)
                    || item.Name.Equals("CPU_FAN", StringComparison.OrdinalIgnoreCase)
                    || item.Name.Equals("CPU", StringComparison.OrdinalIgnoreCase)));
        return sensor?.Value is float value ? (int)MathF.Round(value, MidpointRounding.AwayFromZero) : null;
    }

    private static bool TryUpdate(IHardware device)
    {
        try
        {
            device.Update();
            return true;
        }
        catch (Exception error) when (HardwareAccessFailed(error))
        {
            Trace.TraceWarning("Could not read sensors for {0}: {1}", device.Name, error.Message);
            return false;
        }
    }

    private static Temperature? ReadCpu(ISensor[] sensors)
    {
        foreach (string name in CpuPackageSensors)
        {
            if (Find(sensors, name) is float package)
            {
                return ClassifyCpu(package);
            }
        }

        float? core = sensors.Where(sensor => sensor.Name.StartsWith("Core #", StringComparison.OrdinalIgnoreCase))
            .Max(sensor => sensor.Value);
        return core is float celsius ? ClassifyCpu(celsius) : null;
    }

    private static Temperature? ReadGpu(ISensor[] sensors)
    {
        if (Find(sensors, "GPU Core") is float core)
        {
            return ClassifyGpuCore(core);
        }

        return Find(sensors, "GPU Hot Spot") is float hotSpot ? Classify(hotSpot, 85, 95, 105) : null;
    }

    private static float? Find(ISensor[] sensors, string name) =>
        sensors.Where(sensor => string.Equals(sensor.Name, name, StringComparison.OrdinalIgnoreCase)).Max(sensor => sensor.Value);

    private static Temperature ClassifyCpu(float celsius) => Classify(celsius, 75, 85, 95);

    private static Temperature ClassifyGpuCore(float celsius) => Classify(celsius, 70, 80, 90);

    private static Temperature Classify(float celsius, int fair, int serious, int critical) => new(celsius, celsius switch
    {
        var value when value >= critical => HeatLevel.Critical,
        var value when value >= serious => HeatLevel.Serious,
        var value when value >= fair => HeatLevel.Fair,
        _ => HeatLevel.Nominal,
    });

    private static Temperature? Warmer(Temperature? first, Temperature? second)
    {
        if (second is not { } other)
        {
            return first;
        }

        if (first is not { } current || other.Heat > current.Heat
            || (other.Heat == current.Heat && other.Celsius > current.Celsius))
        {
            return second;
        }

        return first;
    }

    private static short? ToTenths(Temperature? value) => value is { } temperature
        ? (short)MathF.Round(temperature.Celsius * 10, MidpointRounding.AwayFromZero)
        : null;

    private static bool HardwareAccessFailed(Exception error) => error is IOException or UnauthorizedAccessException
        or Win32Exception or InvalidOperationException or TypeInitializationException or DllNotFoundException;

    public void Dispose()
    {
        m600Fan.Dispose();
        adlx.Dispose();
        computer.Close();
    }
}
