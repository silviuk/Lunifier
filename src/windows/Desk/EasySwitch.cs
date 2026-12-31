using Lunifier.Windows.Core;

namespace Lunifier.Windows.Core {
public partial class HidppEngine {
    // Listen only to CHANGE_HOST and to press notifications for the three host controls.
    // No keyboard diversion, persistent remapping, or ordinary keystroke capture.
    internal static int HostEvent(byte[] b,byte host,byte keys,int mask) {
        if(b.Length!=20 || b[0]!=17 || b[2] is 0 or 255)return 0;
        if(b[2]==host && b[3]==0 && b[4]<3 && b[5]<3 && b[4]!=b[5])return b[5]+1;
        if(b[2]==keys && b[3]==32)
            for(int i=4;i<=16;i+=3)
                if(b[i]==0 && b[i+1] is >=209 and <=211 && b[i+2]==1 &&
                    (mask & 1<<(b[i+1]-209))!=0)return b[i+1]-208;
        return 0;
    }

    sealed class KeyWatch(FileStream port,Action<byte,int> press,CancellationToken cancel) {
        readonly Dictionary<byte,(byte host,byte keys,int mask)> routes=new();
        readonly HashSet<(byte slot,byte keys,byte id)> owned=new();

        async Task<byte[]> Read(CancellationToken token) {
            var b=new byte[20];
            int n=await port.ReadAsync(b,token);
            if(n!=20)throw new IOException("Easy-Switch device disconnected");
            if(routes.TryGetValue(b[1],out var route)) {
                int channel=HostEvent(b,route.host,route.keys,route.mask);
                if(channel!=0 && !cancel.IsCancellationRequested)press(b[1],channel);
            }
            return b;
        }

        async Task<byte[]?> Ask(byte slot,byte feature,byte fn,byte a=0,byte b=0,byte flags=0) {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(220);
            var q=new byte[20];
            q[0]=17;q[1]=slot;q[2]=feature;q[3]=(byte)(fn*16+11);
            q[4]=a;q[5]=b;q[9]=flags;
            try {
                await port.WriteAsync(q,timeout.Token);
                while(true) {
                    var r=await Read(timeout.Token);
                    if(r[1]!=slot)continue;
                    if(r[2]==feature && r[3]==q[3])return r;
                    if(r[2]==255 && r[3]==feature && r[4]==q[3])return null;
                }
            } catch(OperationCanceledException) when(!cancel.IsCancellationRequested) {return null;}
        }

        async Task Arm(byte slot) {
            var host=await Ask(slot,0,0,24,20);
            if(host==null)return;
            if(host[4] is 0 or 255){routes.Remove(slot);return;}
            var controls=await Ask(slot,0,0,27,4);
            if(controls==null)return;
            byte keys=controls[4];
            if(keys==255)keys=0;
            bool known=routes.TryGetValue(slot,out var old) && old.keys==keys && old.host==host[4];
            int mask=known?old.mask:0;
            routes[slot]=(host[4],keys,mask);
            if(keys==0)return;
            if(!known) {
                var count=await Ask(slot,keys,0);
                if(count==null || count[4]>96){routes.Remove(slot);return;}
                for(byte i=0;i<count[4];i++) {
                    var key=await Ask(slot,keys,1,i);
                    if(key==null){routes.Remove(slot);return;}
                    if(key[4]==0 && key[5] is >=209 and <=211 && (key[12]&4)!=0)
                        mask|=1<<(key[5]-209);
                    if(mask==7)break;
                }
                routes[slot]=(host[4],keys,mask);
            }
            for(byte id=209;id<=211;id++) {
                if((mask & 1<<(id-209))==0)continue;
                var state=await Ask(slot,keys,2,0,id);
                if(state==null || state[4]!=0 || state[5]!=id || (state[9]&1)!=0 || (state[6]&5)!=0)continue;
                owned.Add((slot,keys,id));
                await Ask(slot,keys,3,0,id,3);
            }
        }

        public async Task Listen(byte[] slots) {
            try {
                while(true) {
                    foreach(var slot in slots)await Arm(slot);
                    using var wait=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    wait.CancelAfter(routes.Count>0?15000:4000);
                    try {while(true)await Read(wait.Token);}
                    catch(OperationCanceledException) when(!cancel.IsCancellationRequested) {}
                }
            } finally {
                // Change only the notification bit enabled by this session.
                using var deadline=new CancellationTokenSource(300);
                foreach(var (slot,keys,id) in owned) {
                    if(!routes.TryGetValue(slot,out var route) || route.keys!=keys)continue;
                    byte[] q=new byte[20];q[0]=17;q[1]=slot;q[2]=keys;q[3]=59;q[5]=id;q[9]=2;
                    await port.WriteAsync(q,deadline.Token);
                }
            }
        }
    }

    internal static async Task WatchKeys(LogitechDevice[] group,Action<byte,int> press,CancellationToken cancel) {
        var d=group[0];
        using var handle=CreateFile(d.Path,GENERIC_READ | GENERIC_WRITE,FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,OPEN_EXISTING,FILE_FLAG_OVERLAPPED,IntPtr.Zero);
        if(handle.IsInvalid || !ValidEndpoint(handle,d))return;
        await using var port=new FileStream(handle,FileAccess.ReadWrite,1,true);
        await new KeyWatch(port,press,cancel).Listen(d.IsReceiver ? [1,2,3,4,5,6] : [(byte)255]);
    }
}
}

namespace Desk {
sealed partial class PanelView {
    CancellationTokenSource? keyCancel;
    Task keyWorker=Task.CompletedTask;
    int keyFilter=-1;
    long quietUntil;
    bool sessionBlocked, suspended;

    void UpdateFollow() {
        int wanted=follow.IsOn && !Testing && !protectSettings && !closed && !sessionBlocked && !suspended ? provider.SelectedIndex:-1;
        if(wanted==keyFilter)return;
        keyFilter=wanted;
        keyCancel?.Cancel();
        var previous=keyWorker;
        var old=keyCancel;
        var next=keyCancel=wanted<0?null:new CancellationTokenSource();
        var backend=(Logitech)Backend();
        keyWorker=Task.Run(async ()=>{
            await previous;
            old?.Dispose();
            if(next==null)return;
            var token=next.Token;
            var readers=new Dictionary<string,Task>(StringComparer.OrdinalIgnoreCase);
            try {
                while(!token.IsCancellationRequested) {
                    var devices=await scanDevices.Get(false).WaitAsync(token);
                    foreach(var group in devices.Where(backend.Accepts).GroupBy(d=>d.Path,StringComparer.OrdinalIgnoreCase)) {
                        if(readers.TryGetValue(group.Key,out var task) && !task.IsCompleted)continue;
                        var devicesOnPath=group.ToArray();
                        readers[group.Key]=Watch(devicesOnPath,token);
                    }
                    await Task.Delay(5000,token);
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {}
              catch(Exception e) {AppLogger.LogDebug("Easy-Switch",e.Message);}
            finally {next.Cancel();await Task.WhenAll(readers.Values);}
        });
    }

    async Task Watch(LogitechDevice[] devices,CancellationToken token) {
        try {
            await HidppEngine.WatchKeys(devices,(slot,target)=>{
                long received=Environment.TickCount64;
                Root.DispatcherQueue.TryEnqueue(async ()=>{
                    if(token.IsCancellationRequested || closed || busy || prompt || !follow.IsOn ||
                       received<quietUntil || Environment.TickCount64-received>750 || target==home.SelectedIndex+1)return;
                    quietUntil=received+1200;
                    var backend=(Logitech)Backend();
                    keepResult=true;
                    await Run(()=>backend.Follow(target,devices[0].Path,slot),switching:true);
                });
            },token);
        } catch(OperationCanceledException) {}
          catch(Exception e) {AppLogger.LogDebug("Easy-Switch",e.Message);}
    }
}
}
