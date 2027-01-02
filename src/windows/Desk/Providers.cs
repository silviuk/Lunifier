using Lunifier.Windows.Core;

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
    internal Func<LogitechDevice,int?,CancellationToken,Task<string>> Verify { get; init; }=HidppEngine.VerifiedRequest;
    internal Func<LogitechDevice,HashSet<byte>,Task<LogitechDevice[]>> Probe { get; init; }=HidppEngine.AwakeSlots;
    CancellationTokenSource? checking;
    int switches;
    public CancellationTokenSource? Begin(bool switching) {
        lock(gate) {
            if(switching) {
                switches++;
                checking?.Cancel();
                return null;
            }
            if(switches>0 || checking!=null)throw new OperationCanceledException();
            return checking=new();
        }
    }
    public void End(CancellationTokenSource? check) {
        lock(gate) {
            if(check==null)switches--;
            else { checking=null; check.Dispose(); }
        }
    }
    public SemaphoreSlim Requests {get;}=new(1,1);
    Task<LogitechDevice[]>? pending;
    long started;
    // Requests are serialized. Retain recently verified slots across dashboard refreshes.
    readonly Dictionary<(string Path, ushort Pid, byte Slot),long> seen=new();
    internal LogitechDevice[] Missing(LogitechDevice[] devices,string[] replies) {
        long now=Environment.TickCount64;
        foreach(var key in seen.Where(p=>now-p.Value>=30000).Select(p=>p.Key).ToArray())seen.Remove(key);
        for(int i=0;i<devices.Length;i++) {
            var d=devices[i];
            if(d.IsReceiver && (replies[i] is "Ready" or "Sent" || replies[i].EndsWith(" · Ready",StringComparison.Ordinal)))seen[(d.Path,d.Pid,d.DeviceIndex)]=now;
        }
        var missing=new List<LogitechDevice>();
        foreach(var (path,pid,slot) in seen.Keys) {
            var receiver=devices.FirstOrDefault(d=>d.IsReceiver && d.Path==path && d.Pid==pid);
            if(receiver!=null && !devices.Any(d=>d.Path==path && d.DeviceIndex==slot))
                missing.Add(new(){Path=path,Pid=pid,DeviceIndex=slot,Name="Logitech device",Transport=receiver.Transport});
        }
        return missing.ToArray();
    }
    public void Invalidate() { lock(gate) pending=null; }
    public Task<LogitechDevice[]> Get(bool consume, bool fresh=false) {
        lock(gate) {
            long now=Environment.TickCount64;
            if((fresh && pending?.IsCompleted==true) || pending==null || pending.IsFaulted ||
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
    internal bool Accepts(LogitechDevice d) => d.Vid==HidppEngine.LogitechVid &&
        (receivers ? d.IsReceiver : filter==null || d.Transport==filter) && d.Transport!=TransportType.GenericHid;
    internal Task<string> Follow(int channel,string path,byte slot) =>
        Task.Run(()=>Request(channel,path,slot));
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
    async Task<string> Request(int? channel,string? source=null,byte slot=0) {
        var check=scan.Begin(channel.HasValue);
        var token=check?.Token ?? CancellationToken.None;
        try {
            await scan.Requests.WaitAsync(token).ConfigureAwait(false);
            try { return await RequestExclusive(channel,token,source,slot).ConfigureAwait(false); }
            finally { scan.Requests.Release(); }
        } finally { scan.End(check); }
    }
    async Task<string> RequestExclusive(int? channel,CancellationToken token,string? source,byte slot) {
        AllSent=false;
        var candidates=await scan.Get(channel.HasValue,channel==null).WaitAsync(token).ConfigureAwait(false);
        bool Origin(LogitechDevice d) => source!=null && d.DeviceIndex==slot &&
            string.Equals(d.Path,source,StringComparison.OrdinalIgnoreCase);
        var devices=candidates.Where(d=>Accepts(d) && !Origin(d)).ToArray();
        async Task<string> SendOne(LogitechDevice d) {
            token.ThrowIfCancellationRequested();
            return await scan.Verify(d,channel,token).ConfigureAwait(false);
        }
        var replies=await Dispatch(devices,SendOne).ConfigureAwait(false);
        if(channel.HasValue) {
            // The initiating keyboard can be the only known slot. Still check its receiver.
            var receivers=candidates.Where(d=>Accepts(d) && d.IsReceiver).GroupBy(d=>d.Path,StringComparer.OrdinalIgnoreCase);
            var results=await Task.WhenAll(receivers.Select(async group=>{
                var indexes=Enumerable.Range(0,devices.Length)
                    .Where(i=>string.Equals(devices[i].Path,group.Key,StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(i=>devices[i].DeviceIndex);
                var known=indexes.Where(pair=>replies[pair.Value]!="No response").Select(pair=>pair.Key).ToHashSet();
                if(string.Equals(group.Key,source,StringComparison.OrdinalIgnoreCase))known.Add(slot);
                try {
                    var found=await scan.Probe(group.First(),known).ConfigureAwait(false);
                    var extra=new List<LogitechDevice>();
                    var sent=new List<string>();
                    foreach(var d in found) {
                        if(Origin(d) || !Accepts(d) || !string.Equals(d.Path,group.Key,StringComparison.OrdinalIgnoreCase))continue;
                        if(indexes.TryGetValue(d.DeviceIndex,out var index)) {
                            if(replies[index]=="No response")replies[index]=await SendOne(devices[index]).ConfigureAwait(false);
                        } else {
                            extra.Add(d);
                            sent.Add(await SendOne(d).ConfigureAwait(false));
                        }
                    }
                    return (extra.ToArray(),sent.ToArray());
                } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
                    return (new[]{group.First()},new[]{"Could not check remaining slots"});
                }
            })).ConfigureAwait(false);
            devices=[..devices,..results.SelectMany(pair=>pair.Item1)];
            replies=[..replies,..results.SelectMany(pair=>pair.Item2)];
        }
        if(devices.Length==0)return "No other matching devices found. Wake them and check the connection filter.";
        var missing=scan.Missing(devices,replies).Where(d=>!Origin(d)).ToArray();
        if(channel.HasValue && missing.Length>0) {
            devices=[..devices,..missing];
            replies=[..replies,..Enumerable.Repeat("No response",missing.Length)];
        }
        AllSent = channel.HasValue && replies.All(r=>r=="Sent");
        return string.Join("\n",devices.Select((device,i)=>{
            var slot = device.IsReceiver ? $" · slot {device.DeviceIndex}" : "";
            return $"{device.Name} · {device.Transport}{slot} · {replies[i]}";
        }));
    }
}
