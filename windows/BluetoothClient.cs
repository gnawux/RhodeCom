using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace RhodeusCompanion;

internal sealed class BluetoothClient : IDisposable
{
    private static readonly Guid ServiceId = new("6A8B71E0-9D62-4F4C-B0AA-65E3B73E8A44");
    private static readonly Guid SnapshotId = new("6A8B71E1-9D62-4F4C-B0AA-65E3B73E8A44");
    private static readonly Guid FanSnapshotId = new("6A8B71E2-9D62-4F4C-B0AA-65E3B73E8A44");
    private static readonly TimeSpan SendInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan FanWriteTimeout = TimeSpan.FromMilliseconds(500);
    private const int RetryDelayMs = 2000;
    private const int AdvertisementLifetimeMs = 10000;

    private readonly record struct Advertisement(BluetoothAddressType AddressType, long SeenAt);

    // WinRT delivers advertisements on a worker thread. Connection and menu state belong to the UI thread.
    private readonly ConcurrentDictionary<ulong, Advertisement> boards = new();
    private readonly BluetoothLEAdvertisementWatcher watcher = new();
    private readonly Func<CancellationToken, Task<HostSnapshot>> readSnapshot;
    private volatile string? scanError;
    private CancellationTokenSource? connection;
    private Task sending = Task.CompletedTask;
    private long scanRetryAt;
    private long connectionRetryAt;

    public BluetoothClient(ulong? preferredAddress, Func<CancellationToken, Task<HostSnapshot>> readSnapshot)
    {
        PreferredAddress = preferredAddress;
        this.readSnapshot = readSnapshot;
        watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(ServiceId);
        watcher.Received += AdvertisementReceived;
        watcher.Stopped += ScanStopped;
    }

    public ulong? PreferredAddress { get; private set; }
    public ICollection<ulong> NearbyAddresses => boards.Keys;
    public string Status { get; private set; } = "正在启动蓝牙";
    public (DateTimeOffset At, ThermalSnapshot Snapshot)? LastSent { get; private set; }
    public FanSnapshot LastFan { get; private set; }

    public void Select(ulong address)
    {
        if (address == PreferredAddress)
        {
            return;
        }

        PreferredAddress = address;
        LastSent = null;
        LastFan = default;
        connectionRetryAt = 0;
        connection?.Cancel();
        Status = "正在连接设备";
        Poll();
    }

    public void Poll()
    {
        long now = Environment.TickCount64;
        EnsureScanning(now);

        foreach (var board in boards)
        {
            if (now - board.Value.SeenAt > AdvertisementLifetimeMs)
            {
                boards.TryRemove(board);
            }
        }

        if (connection is not null)
        {
            return;
        }

        if (watcher.Status != BluetoothLEAdvertisementWatcherStatus.Started)
        {
            Status = scanError ?? "正在启动蓝牙扫描";
        }
        else if (now >= connectionRetryAt)
        {
            if (PreferredAddress is ulong address && boards.TryGetValue(address, out var board))
            {
                Status = "正在连接设备";
                connection = new CancellationTokenSource();
                sending = SendSnapshotsAsync(address, board.AddressType, connection);
            }
            else
            {
                Status = PreferredAddress is null
                    ? (boards.IsEmpty ? "正在寻找设备" : "请选择设备")
                    : "正在寻找已选设备";
            }
        }
    }

    private void EnsureScanning(long now)
    {
        if (now < scanRetryAt || watcher.Status is BluetoothLEAdvertisementWatcherStatus.Started
            or BluetoothLEAdvertisementWatcherStatus.Stopping)
        {
            return;
        }

        scanRetryAt = now + RetryDelayMs;
        try
        {
            watcher.Start();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            scanError = $"蓝牙扫描失败（0x{error.HResult:X8}），正在重试";
        }
    }

    private void AdvertisementReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        boards[args.BluetoothAddress] = new(args.BluetoothAddressType, Environment.TickCount64);
    }

    private void ScanStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        scanError = args.Error switch
        {
            BluetoothError.RadioNotAvailable => "蓝牙不可用，请检查适配器和蓝牙开关",
            BluetoothError.DisabledByPolicy or BluetoothError.DisabledByUser => "蓝牙访问已禁用，请检查系统设置",
            BluetoothError.NotSupported => "此电脑不支持 BLE 扫描",
            BluetoothError.Success => null,
            _ => $"蓝牙扫描失败（{args.Error}），正在重试",
        };
    }

    private async Task SendSnapshotsAsync(ulong address, BluetoothAddressType addressType, CancellationTokenSource session)
    {
        CancellationToken cancellation = session.Token;
        string operation = "打开设备";
        try
        {
            using var discovery = CreateTimeout(cancellation);
            var openDevice = addressType == BluetoothAddressType.Unspecified
                ? BluetoothLEDevice.FromBluetoothAddressAsync(address)
                : BluetoothLEDevice.FromBluetoothAddressAsync(address, addressType);
            using var device = await openDevice.AsTask(discovery.Token)
                ?? throw new IOException("无法打开设备");
            operation = "读取温度服务";
            var services = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsTask(discovery.Token);
            if (services.Status != GattCommunicationStatus.Success)
            {
                throw new IOException($"读取温度服务失败（{services.Status}）");
            }

            var availableServices = services.Services.ToArray();
            using var temperatureService = availableServices.FirstOrDefault(service => service.Uuid == ServiceId);
            foreach (var extraService in availableServices)
            {
                if (extraService != temperatureService)
                {
                    extraService.Dispose();
                }
            }
            if (temperatureService is null)
            {
                throw new IOException("找不到温度服务");
            }

            operation = "读取温度特征";
            var characteristics = await temperatureService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached)
                .AsTask(discovery.Token);
            if (characteristics.Status != GattCommunicationStatus.Success)
            {
                throw new IOException($"读取温度特征失败（{characteristics.Status}）");
            }
            var output = characteristics.Characteristics.FirstOrDefault(item =>
                item.Uuid == SnapshotId && item.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write))
                ?? throw new IOException("找不到可写入的温度特征");
            var fanOutput = characteristics.Characteristics.FirstOrDefault(item =>
                item.Uuid == FanSnapshotId && item.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write));
            discovery.CancelAfter(Timeout.InfiniteTimeSpan);

            operation = "写入温度样本";
            while (true)
            {
                var snapshot = await readSnapshot(cancellation);
                cancellation.ThrowIfCancellationRequested();
                var payload = snapshot.Thermal.Encode().AsBuffer();
                using (var write = CreateTimeout(cancellation))
                {
                    var result = await output.WriteValueWithResultAsync(payload, GattWriteOption.WriteWithResponse).AsTask(write.Token);
                    if (result.Status != GattCommunicationStatus.Success)
                    {
                        throw new IOException($"温度写入失败（{result.Status}）");
                    }
                }

                cancellation.ThrowIfCancellationRequested();
                LastSent = (DateTimeOffset.Now, snapshot.Thermal);
                LastFan = snapshot.Fan;
                Status = "已连接";
                if (fanOutput is not null && snapshot.Fan.Encode() is { } fanPayload
                    && !await TryWriteFanAsync(fanOutput, fanPayload, cancellation))
                {
                    // Retry the optional characteristic on the next connection.
                    fanOutput = null;
                }
                await Task.Delay(SendInterval, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            Status = $"{operation}超时，正在重连";
        }
        catch (Exception error) when (error is IOException or COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                Status = error is IOException
                    ? $"{error.Message}，正在重连"
                    : $"{operation}失败（0x{error.HResult:X8}），正在重连";
            }
        }
        finally
        {
            if (!cancellation.IsCancellationRequested)
            {
                connectionRetryAt = Environment.TickCount64 + RetryDelayMs;
            }
            connection = null;
            session.Dispose();
        }
    }

    private static async Task<bool> TryWriteFanAsync(GattCharacteristic output, byte[] payload, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(FanWriteTimeout);
        try
        {
            var result = await output.WriteValueWithResultAsync(payload.AsBuffer(), GattWriteOption.WriteWithResponse)
                .AsTask(timeout.Token);
            return result.Status == GattCommunicationStatus.Success;
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested
            && error is (OperationCanceledException or COMException or IOException or InvalidOperationException or UnauthorizedAccessException))
        {
            return false;
        }
    }

    private static CancellationTokenSource CreateTimeout(CancellationToken cancellation)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(OperationTimeout);
        return timeout;
    }

    public Task DisconnectAsync()
    {
        connection?.Cancel();
        return sending;
    }

    public void Dispose()
    {
        watcher.Received -= AdvertisementReceived;
        watcher.Stopped -= ScanStopped;
        if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
        {
            watcher.Stop();
        }
        connection?.Cancel();
    }
}
