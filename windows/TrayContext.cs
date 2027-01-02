using System.Diagnostics;
using System.Globalization;

namespace RhodeusCompanion;

internal sealed class TrayContext : ApplicationContext
{
    private static readonly string PreferencePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rhodeus Companion", "preferred-board.txt");

    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem status = new() { Enabled = false };
    private readonly ToolStripMenuItem lastSent = new() { Enabled = false };
    private readonly ToolStripMenuItem lastFan = new() { Enabled = false, Available = false };
    private readonly ToolStripMenuItem devices = new("选择设备");
    private readonly ToolStripMenuItem demoMode = new("发送固定样本") { CheckOnClick = true };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private readonly TemperatureReader temperatures = new();
    private readonly Icon fishIcon = new(typeof(TrayContext), "Fish.ico");
    private readonly BluetoothClient bluetooth;
    private readonly NotifyIcon tray;

    public TrayContext()
    {
        bluetooth = new(ReadPreference(), ReadSnapshotAsync);
        RefreshDevices();
        devices.DropDownOpening += (_, _) => RefreshDevices();
        var quit = new ToolStripMenuItem("退出 Rhodeus Companion");
        quit.Click += async (_, _) =>
        {
            quit.Enabled = false;
            devices.Enabled = false;
            demoMode.Enabled = false;
            timer.Stop();
            await bluetooth.DisconnectAsync();
            ExitThread();
        };
        menu.Items.AddRange([status, lastSent, lastFan, new ToolStripSeparator(), devices, demoMode, new ToolStripSeparator(), quit]);
        menu.Opening += (_, _) => RefreshStatus();

        tray = new NotifyIcon
        {
            Text = "Rhodeus Companion",
            Icon = fishIcon,
            ContextMenuStrip = menu,
            Visible = true,
        };

        RefreshStatus();
        timer.Tick += (_, _) =>
        {
            bluetooth.Poll();
            RefreshStatus();
        };
        timer.Start();
    }

    private Task<HostSnapshot> ReadSnapshotAsync(CancellationToken cancellation) => demoMode.Checked
        ? Task.FromResult(new HostSnapshot(ThermalSnapshot.Demo))
        : temperatures.ReadAsync(cancellation);

    private void RefreshStatus()
    {
        status.Text = bluetooth.Status;
        lastSent.Text = bluetooth.LastSent is { } sent
            ? $"已发送 {sent.At:HH:mm:ss} · {sent.Snapshot.Temperatures}"
            : "尚未发送温度";
        string? fan = bluetooth.LastFan.Summary;
        lastFan.Available = fan is not null;
        lastFan.Text = fan is null ? string.Empty : $"主机风扇 · {fan}";
    }

    private void RefreshDevices()
    {
        while (devices.DropDownItems.Count > 0)
        {
            var item = devices.DropDownItems[0];
            devices.DropDownItems.RemoveAt(0);
            item.Dispose();
        }

        var addresses = new SortedSet<ulong>(bluetooth.NearbyAddresses);
        if (bluetooth.PreferredAddress is ulong preferred)
        {
            addresses.Add(preferred);
        }

        foreach (ulong address in addresses)
        {
            var item = new ToolStripMenuItem($"Rhodeus Companion · {address:X12}")
            {
                Checked = address == bluetooth.PreferredAddress,
            };
            item.Click += (_, _) =>
            {
                bluetooth.Select(address);
                SavePreference(address);
                RefreshStatus();
            };
            devices.DropDownItems.Add(item);
        }

        if (addresses.Count == 0)
        {
            devices.DropDownItems.Add(new ToolStripMenuItem("未发现设备") { Enabled = false });
        }
    }

    private static ulong? ReadPreference()
    {
        try
        {
            string value = File.ReadAllText(PreferencePath).Trim();
            return ulong.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address)
                ? address
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SavePreference(ulong address)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
            File.WriteAllText(PreferencePath, address.ToString("X12", CultureInfo.InvariantCulture));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save the selected Rhodeus Companion: {0}", error.Message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            bluetooth.Dispose();
            tray.Dispose();
            fishIcon.Dispose();
            temperatures.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
