using System.Runtime.InteropServices;

namespace RhodeusCompanion;

internal sealed class AdlxGpuTemperatureReader : IDisposable
{
    private const string LibraryName = "amdadlx64.dll";
    private const ulong SdkVersion = (1UL << 48) | (4UL << 32) | 110;

    // The public ADLX 1.4 C interface defines these vtable slots.
    private const int ReleaseSlot = 1;
    private const int GetGpusSlot = 1;
    private const int GetPerformanceMonitoringServicesSlot = 9;
    private const int GpuListSizeSlot = 3;
    private const int GpuListAtSlot = 11;
    private const int GetCurrentGpuMetricsSlot = 18;
    private const int GetSupportedGpuMetricsSlot = 21;
    private const int IsSupportedGpuTemperatureSlot = 6;
    private const int GpuTemperatureSlot = 7;

    private bool initializationAttempted;
    private nint system;
    private nint performance;

    public float? ReadCelsius()
    {
        if (!initializationAttempted)
        {
            Initialize();
        }
        if (performance == 0)
        {
            return null;
        }

        nint gpus = 0;
        try
        {
            if (Method<GetObject>(system, GetGpusSlot)(system, out gpus) != 0 || gpus == 0)
            {
                return null;
            }

            uint count = Method<GetListSize>(gpus, GpuListSizeSlot)(gpus);
            float? warmest = null;
            for (uint index = 0; index < count; index++)
            {
                nint gpu = 0;
                try
                {
                    if (Method<GetListItem>(gpus, GpuListAtSlot)(gpus, index, out gpu) == 0 && gpu != 0
                        && ReadEdgeTemperature(gpu) is float value && (warmest is null || value > warmest.Value))
                    {
                        warmest = value;
                    }
                }
                finally
                {
                    Release(gpu);
                }
            }
            return warmest;
        }
        finally
        {
            Release(gpus);
        }
    }

    private void Initialize()
    {
        initializationAttempted = true;
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return;
        }

        try
        {
            if (ADLXInitialize(SdkVersion, out var services) != 0)
            {
                return;
            }
            system = services;
            if (system == 0 || Method<GetObject>(system, GetPerformanceMonitoringServicesSlot)(system, out performance) != 0
                || performance == 0)
            {
                Dispose();
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // The AMD runtime is optional and comes from the installed graphics driver.
        }
    }

    private float? ReadEdgeTemperature(nint gpu)
    {
        nint supported = 0;
        nint metrics = 0;
        try
        {
            if (Method<GetGpuObject>(performance, GetSupportedGpuMetricsSlot)(performance, gpu, out supported) != 0 || supported == 0
                || Method<GetFlag>(supported, IsSupportedGpuTemperatureSlot)(supported, out byte hasTemperature) != 0 || hasTemperature == 0)
            {
                return null;
            }

            if (Method<GetGpuObject>(performance, GetCurrentGpuMetricsSlot)(performance, gpu, out metrics) != 0 || metrics == 0
                || Method<GetTemperature>(metrics, GpuTemperatureSlot)(metrics, out double celsius) != 0)
            {
                return null;
            }

            return celsius is > 0 and <= 150 ? (float)celsius : null;
        }
        finally
        {
            Release(metrics);
            Release(supported);
        }
    }

    public void Dispose()
    {
        Release(performance);
        performance = 0;
        if (system != 0)
        {
            ADLXTerminate();
            system = 0;
        }
    }

    private static void Release(nint instance)
    {
        if (instance != 0)
        {
            Method<ReleaseObject>(instance, ReleaseSlot)(instance);
        }
    }

    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADLXInitialize(ulong version, out nint system);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ADLXTerminate();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetObject(nint instance, out nint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GetListSize(nint instance);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetListItem(nint instance, uint index, out nint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetGpuObject(nint instance, nint gpu, out nint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFlag(nint instance, out byte value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetTemperature(nint instance, out double value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReleaseObject(nint instance);
}
