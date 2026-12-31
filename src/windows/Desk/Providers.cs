using Lunifier.Windows.Core;
using Windows.Devices.Enumeration;

namespace Desk;

interface IProvider
{
    Task<string> Discover();
    Task<string> Send(int channel);
}

// One read-only scan can overlap the dwell. Never cache an open handle or a switch result.
sealed class DeviceScan(Func<LogitechDevice[]> scan)
{
    readonly object gate=new();
    public SemaphoreSlim Requests {get;}=new(1,1);
    Task<LogitechDevice[]>? pending;
    long started;
    public void Invalidate() { lock(gate) pending=null; }
    public Task<LogitechDevice[]> Get(bool consume, bool fresh=false) {
        lock(gate) {
            long now=Environment.TickCount64;
            if(fresh || pending==null || pending.IsFaulted ||
                (pending.IsCompleted && (now-started>30000 || pending.Result.Length==0))) {
                started=now;
                pending=Task.Run(scan);
            }
            var result=pending;
            if(consume)pending=null;
            return result;
        }
    }
}

sealed class Logitech(DeviceScan scan, TransportType? filter,bool receivers=false) : IProvider
{
    public bool AllSent { get; private set; }
    public Task<string> Discover() => Task.Run(()=>Request(null));
    public Task<string> Send(int channel) => Task.Run(()=>Request(channel));
    public async Task Prepare() {
        try { await scan.Get(false).ConfigureAwait(false); }
        catch(Exception) { /* A failed speculative scan is retried at the trigger. */ }
    }
    internal static async Task<string[]> Dispatch(LogitechDevice[] devices, Func<LogitechDevice,Task<string>> request) {
        // Serialize slots on the same receiver. Independent handles need not wait for each other.
        var results = new string[devices.Length];
        var groups=Enumerable.Range(0,devices.Length).GroupBy(i=>devices[i].Path,StringComparer.OrdinalIgnoreCase);
        await Task.WhenAll(groups.Select(async group=>{
            foreach(int i in group.OrderByDescending(i=>devices[i].FeatureResolved))
                results[i]=await request(devices[i]).ConfigureAwait(false);
        }));
        return results;
    }
    async Task<string> Request(int? channel) {
        await scan.Requests.WaitAsync().ConfigureAwait(false);
        try { return await RequestExclusive(channel).ConfigureAwait(false); }
        finally { scan.Requests.Release(); }
    }
    async Task<string> RequestExclusive(int? channel) {
        AllSent=false;
        var candidates=await scan.Get(true,channel==null).ConfigureAwait(false);
        var devices=candidates.Where(d => d.Vid == HidppEngine.LogitechVid &&
            (receivers ? d.IsReceiver : filter == null || d.Transport == filter)
            && d.Transport != TransportType.GenericHid).ToArray();
        if (devices.Length == 0) return "No devices found. Check pairing or reconnect the receiver.";
        var replies=await Dispatch(devices,d=>HidppEngine.VerifiedRequest(d,channel)).ConfigureAwait(false);
        AllSent = channel.HasValue && replies.All(r=>r=="Sent");
        return string.Join("\n",devices.Select((device,i)=>{
            var slot = device.IsReceiver ? $" · slot {device.DeviceIndex}" : "";
            return $"{device.Name} · {device.Transport}{slot} · {replies[i]}";
        }));
    }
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
