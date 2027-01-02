using System.Diagnostics;
using System.Reflection;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32;

namespace RhodeusCompanion;

internal sealed class M600FanReader : IDisposable
{
    private const int IndexPort = 0x4e;
    private const int DataPort = IndexPort + 1;
    private const string LpcModule = "LibreHardwareMonitor.Resources.PawnIo.LpcIO.bin";
    private PawnIo? lpc;
    private bool initializationAttempted;
    private Mutex? bus;
    private bool chipIdentified;

    public float? ReadDutyPercent()
    {
        try
        {
            if (!initializationAttempted)
            {
                initializationAttempted = true;
                Initialize();
            }
            if (lpc is null || bus is null || !AcquireBus(bus))
            {
                return null;
            }

            try
            {
                if (!chipIdentified)
                {
                    Execute("ioctl_select_slot", [1], []); // Super I/O configuration port 0x4e
                    int chip = (ReadConfig(0x20) << 8) | ReadConfig(0x21);
                    if (chip != 0x5571 || ((ReadEc(0x2000) << 8) | ReadEc(0x2001)) != chip)
                    {
                        lpc.Close();
                        lpc = null;
                        return null;
                    }

                    chipIdentified = true;
                }

                return ReadPwm7();
            }
            finally
            {
                bus.ReleaseMutex();
            }
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException
            or TargetInvocationException or System.ComponentModel.Win32Exception)
        {
            Trace.TraceWarning("Could not read M600 PWM7: {0}", error.GetBaseException().Message);
            Dispose();
            return null;
        }
    }

    private void Initialize()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (bios?.GetValue("SystemManufacturer") is not "Win element"
            || bios.GetValue("SystemProductName") is not "M600"
            || bios.GetValue("BIOSVersion") is not "SR500P01_P5C2V20")
        {
            return;
        }

        // LHM already ships the signed PawnIO module. Its resource loader is internal in 0.9.6.
        var loader = typeof(PawnIo).GetMethod("LoadModuleFromResource", BindingFlags.NonPublic | BindingFlags.Static);
        var module = loader?.Invoke(null, [typeof(PawnIo).Assembly, LpcModule]) as PawnIo;
        if (module?.IsLoaded != true)
        {
            module?.Close();
            return;
        }

        lpc = module;
        bus = new Mutex(false, @"Global\Access_ISABUS.HTP.Method");
    }

    private float? ReadPwm7()
    {
        // Verify the pin mux, normal PWM clock, positive polarity, and period observed on this BIOS.
        if ((ReadEc(0x1617) & 0xc0) != 0 || (ReadEc(0x16f0) & 0x0c) == 0x0c
            || (ReadEc(0x1823) & 3) != 2 || (ReadEc(0x180f) & 0x80) != 0
            || (ReadEc(0x180a) & 0x80) != 0 || (ReadEc(0x180d) >> 6) != 1)
        {
            return null;
        }

        int period = ReadEc(0x1801);
        int groupPeriod = ((ReadEc(0x185b) & 3) << 8) | ReadEc(0x1841);
        int duty = ReadEc(0x1809);
        if (groupPeriod != period || period == 0 || duty > period)
        {
            return null;
        }

        return duty == period ? 100f : 100f * duty / (period + 1);
    }

    private byte ReadConfig(byte register) => ReadByte("ioctl_superio_inb", register);

    private byte ReadEc(int address)
    {
        SelectI2ecRegister(0x11);
        WritePort(DataPort, address >> 8);
        SelectI2ecRegister(0x10);
        WritePort(DataPort, address & 0xff);
        SelectI2ecRegister(0x12);
        return ReadByte("ioctl_pio_inb", DataPort);
    }

    private void SelectI2ecRegister(int register)
    {
        WritePort(IndexPort, 0x2e);
        WritePort(DataPort, register);
        WritePort(IndexPort, 0x2f);
    }

    private byte ReadByte(string function, int argument)
    {
        var output = new long[1];
        Execute(function, [argument], output);
        return (byte)output[0];
    }

    private void WritePort(int port, int value) => Execute("ioctl_pio_outb", [port, value], []);

    private void Execute(string function, long[] input, long[] output)
    {
        int result = lpc!.ExecuteHr(function, input, (uint)input.Length, output, (uint)output.Length, out uint count);
        if (result != 0 || count != output.Length)
        {
            throw new IOException($"PawnIO {function} failed (0x{result:X8}, {count} results)");
        }
    }

    private static bool AcquireBus(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(100);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    public void Dispose()
    {
        lpc?.Close();
        lpc = null;
        bus?.Dispose();
        bus = null;
    }
}
