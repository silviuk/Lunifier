using System.Net;
using System.Net.Sockets;
using Lunifier.Windows.Core;
using Windows.Devices.Enumeration;

namespace Desk;

interface IProvider
{
    Task<string> Discover();
    Task<string> Send(int channel);
}

sealed class Logitech(HidppEngine engine, TransportType? filter,bool receivers=false) : IProvider
{
    private LogitechDevice[] Scan() => engine.ScanDevices(forceRescan:true)
        .Where(d => d.Vid == HidppEngine.LogitechVid && (receivers ? d.IsReceiver : filter == null || d.Transport == filter)
                    && d.Transport != TransportType.GenericHid).ToArray();

    public bool AllSent { get; private set; }
    public Task<string> Discover() => Request(null);
    public Task<string> Send(int channel) => Request(channel);
    Task<string> Request(int? channel) => Task.Run(async () => {
        var devices = Scan();
        if (devices.Length == 0) return "No devices found. Check pairing or reconnect the receiver.";
        var results = new List<string>();
        bool sent = channel.HasValue;
        foreach (var device in devices) {
            var slot = device.IsReceiver ? $" · slot {device.DeviceIndex}" : "";
            var result = await HidppEngine.VerifiedRequest(device,channel);
            sent &= result == "Sent";
            results.Add($"{device.Name} · {device.Transport}{slot} · {result}");
        }
        AllSent = sent;
        return string.Join("\n", results);
    });
}

sealed class Huawei : IProvider
{
    public async Task<string> Discover()
    {
        var selector = Windows.Devices.Bluetooth.GenericAttributeProfile.GattDeviceService
            .GetDeviceSelectorFromUuid(new Guid("0000fe40-cc7a-482a-984a-7f2ed5b3e512"));
        var services = await DeviceInformation.FindAllAsync(selector);
        return $"{services.Count} ScreenHop service(s) found. Read-only until hardware recovery is verified.";
    }
    public Task<string> Send(int channel) => throw new NotSupportedException("Huawei discovery only.");
}

sealed class Tesmart(string address) : IProvider
{
    public static bool Valid(string ip) =>
        IPAddress.TryParse(ip, out var host) && host.ToString() == ip &&
        host.GetAddressBytes() is [var a, var b, _, > 0 and < 255] &&
        (a == 10 || a == 172 && b is >=16 and <=31 || a == 192 && b == 168);
    public static byte[] Packet(int channel) => channel is >=1 and <=3
        ? [0xaa,0xbb,3,1,(byte)channel,0xee] : throw new ArgumentOutOfRangeException();
    public Task<string> Discover() => Task.FromResult(Valid(address)
        ? "Address valid. Requests use TCP 5000 on a trusted network." : "Enter a private IPv4 address.");
    public async Task<string> Send(int channel)
    {
        byte[] bytes = Packet(channel);
        if (!Valid(address)) return "Enter a private IPv4 address.";
        using var client = new TcpClient();
        using var deadline = new CancellationTokenSource(3500);
        await client.ConnectAsync(IPAddress.Parse(address),5000,deadline.Token);
        await client.GetStream().WriteAsync(bytes,deadline.Token);
        return $"Sent request for channel {channel}.";
    }
}
