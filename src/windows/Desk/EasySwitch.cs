using Lunifier.Windows.Core;

namespace Lunifier.Windows.Core {
public partial class HidppEngine {
    // The physical gesture button (0xD0) uses temporary diversion only on opt-in.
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

    internal static int NextChannel(int choice,int home) => (choice,home) switch {
        (1,1) or (3,3) or (4,1)=>2,
        (2,1) or (3,2) or (4,2)=>3,
        (1,2) or (2,3) or (4,3)=>1,
        _=>0
    };

    sealed class KeyWatch(FileStream port,Action<byte,int> press,CancellationToken cancel,bool follow,int thumb) {
        readonly HashSet<byte> down=new(), incomplete=new();
        readonly Dictionary<byte,string> lastStatus=new();
        void Report(byte slot,string message) {
            if(lastStatus.GetValueOrDefault(slot)==message || cancel.IsCancellationRequested)return;
            lastStatus[slot]=message;
            AppLogger.Log("Easy-Switch",(slot==255?"Bluetooth":$"Receiver slot {slot}")+" · "+message);
        }
        readonly Dictionary<byte,(byte host,byte keys,int mask)> routes=new();
        readonly HashSet<(byte slot,byte keys,byte id)> owned=new();

        async Task<byte[]> Read(CancellationToken token) {
            var b=new byte[20];
            int n=await port.ReadAsync(b,token);
            if(n!=20)throw new IOException("Easy-Switch device disconnected");
            if(routes.TryGetValue(b[1],out var route)) {
                int channel=follow?HostEvent(b,route.host,route.keys,route.mask):0;
                if(thumb!=0 && (route.mask&8)!=0 && b[0]==17 && b[2]==route.keys && b[3]==0) {
                    bool held=false;
                    for(int i=4;i<12;i+=2)held|=b[i]==0 && b[i+1]==208;
                    if(held)down.Add(b[1]);
                    else if(down.Remove(b[1]))channel=-1;
                }
                if(channel!=0 && !cancel.IsCancellationRequested)press(b[1],channel);
            }
            return b;
        }

        async Task<byte[]?> Ask(byte slot,byte feature,byte fn,byte a=0,byte b=0,byte flags=0) {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(220);
            var q=new byte[20];
            q[0]=17;q[1]=slot;q[2]=feature;q[3]=(byte)(fn*16+11);
            q[4]=a;q[5]=b;q[b==208?6:9]=flags;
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
            // Some devices announce a host change without exposing programmable controls.
            if(!routes.TryGetValue(slot,out var current) || current.host!=host[4]) {
                routes[slot]=(host[4],0,0);
                down.Remove(slot);
            }
            var controls=await Ask(slot,0,0,27,4);
            if(controls==null){Report(slot,"Listening for channel announcements. No key list received.");return;}
            byte keys=controls[4];
            if(keys==255)keys=0;
            bool known=routes.TryGetValue(slot,out var old) && !incomplete.Contains(slot) && old.keys==keys && old.host==host[4];
            int mask=known?old.mask:0;
            routes[slot]=(host[4],keys,mask);
            if(keys==0){Report(slot,"Listening for channel announcements only.");return;}
            if(!known) {
                var count=await Ask(slot,keys,0);
                if(count==null || count[4]>96){incomplete.Add(slot);return;}
                incomplete.Remove(slot);
                for(byte i=0;i<count[4];i++) {
                    var key=await Ask(slot,keys,1,i);
                    if(key==null) {
                        incomplete.Add(slot);
                        // Keep the host route live. Retry the control list on the next pass.
                        if(mask==0){routes[slot]=(host[4],0,0);Report(slot,"Key list incomplete. Retrying.");return;}
                        break;
                    }
                    if(key[4]==0 && key[5] is >=209 and <=211 && (key[12]&4)!=0)
                        mask|=1<<(key[5]-209);
                    if(key[4]==0 && key[5]==208 && (key[8]&0xa0)==0x20)mask|=8;
                    if((!follow || (mask&7)==7) && (thumb==0 || (mask&8)!=0))break;
                }
                routes[slot]=(host[4],keys,mask);
            }
            if(thumb!=0 && (mask&8)!=0) {
                var state=await Ask(slot,keys,2,0,208);
                if(state!=null && state[4]==0 && state[5]==208 && (state[6]&0x55)==0 &&
                    state[7]==0 && state[8] is 0 or 208 && state[9]==0) {
                    down.Remove(slot);
                    owned.Add((slot,keys,208));
                    await Ask(slot,keys,3,0,208,3);
                }
            }
            if(!follow)return;
            int active=0;
            for(byte id=209;id<=211;id++) {
                if((mask & 1<<(id-209))==0)continue;
                var state=await Ask(slot,keys,2,0,id);
                if(state==null || state[4]!=0 || state[5]!=id)continue;
                if((state[9]&1)!=0){active++;continue;}
                if((state[6]&5)!=0)continue;
                owned.Add((slot,keys,id));
                var echo=await Ask(slot,keys,3,0,id,3);
                if(echo!=null && echo[4]==0 && echo[5]==id && (echo[9]&1)!=0)active++;
            }
            Report(slot,(mask&7)==0 ? "No channel keys reported. Listening for announcements." :
                $"Channel keys reporting · {active} of 3"+(active==0?" · Check other mouse or keyboard software.":""));
        }

        public async Task Listen(byte[] slots) {
            try {
                while(true) {
                    foreach(var slot in slots)await Arm(slot);
                    using var wait=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    wait.CancelAfter(routes.Count>0 && incomplete.Count==0?15000:4000);
                    try {while(true)await Read(wait.Token);}
                    catch(OperationCanceledException) when(!cancel.IsCancellationRequested) {}
                }
            } finally {
                // Change only the notification bit enabled by this session.
                using var deadline=new CancellationTokenSource(300);
                foreach(var (slot,keys,id) in owned) {
                    if(!routes.TryGetValue(slot,out var route) || route.keys!=keys)continue;
                    byte[] q=new byte[20];q[0]=17;q[1]=slot;q[2]=keys;q[3]=59;q[5]=id;q[id==208?6:9]=2;
                    await port.WriteAsync(q,deadline.Token);
                }
            }
        }
    }

    internal static async Task WatchKeys(LogitechDevice[] group,Action<byte,int> press,CancellationToken cancel,bool follow,int thumb) {
        var d=group[0];
        using var handle=CreateFile(d.Path,GENERIC_READ | GENERIC_WRITE,FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,OPEN_EXISTING,FILE_FLAG_OVERLAPPED,IntPtr.Zero);
        if(handle.IsInvalid || !ValidEndpoint(handle,d))
            throw new IOException($"Cannot open {d.Transport} for Easy-Switch. Check access and reconnect the device.");
        await using var port=new FileStream(handle,FileAccess.ReadWrite,1,true);
        byte[] slots=d.IsReceiver ? group.Select(item=>item.DeviceIndex).Concat(new byte[]{1,2,3,4,5,6})
            .Where(slot=>slot is >=1 and <=6).Distinct().ToArray() : [255];
        await new KeyWatch(port,press,cancel,follow,thumb).Listen(slots);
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
        int destination=HidppEngine.NextChannel(thumb.SelectedIndex,home.SelectedIndex+1);
        bool listenKeys=follow.IsOn;
        thumb.IsEnabled=!busy;
        thumbHint.Text=thumb.SelectedIndex>0 && destination==0 ? "Include this computer’s channel in the cycle." :
            "Click the gesture button to switch your mouse and keyboard together. Choose the same cycle on each computer. Other mouse software may still run its gesture.";
        int wanted=(listenKeys || destination!=0) && !Testing && !protectSettings && !closed && !sessionBlocked && !suspended ? provider.SelectedIndex+8*destination+(listenKeys?32:0):-1;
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
                    LogitechDevice[] devices;
                    try { devices=await scanDevices.Get(false).WaitAsync(token); }
                    catch(Exception ex) when(!token.IsCancellationRequested) {
                        AppLogger.Log("Easy-Switch","Discovery failed. Retrying. "+ex.Message);
                        await Task.Delay(5000,token);
                        continue;
                    }
                    foreach(var group in devices.Where(backend.Accepts).GroupBy(d=>d.Path,StringComparer.OrdinalIgnoreCase)) {
                        if(readers.TryGetValue(group.Key,out var task) && !task.IsCompleted)continue;
                        var devicesOnPath=group.ToArray();
                        readers[group.Key]=Watch(devicesOnPath,token,listenKeys,destination);
                    }
                    await Task.Delay(5000,token);
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {}
              catch(Exception e) {AppLogger.LogDebug("Easy-Switch",e.Message);}
            finally {next.Cancel();await Task.WhenAll(readers.Values);}
        });
    }

    async Task Watch(LogitechDevice[] devices,CancellationToken token,bool listenKeys,int destination) {
        try {
            await HidppEngine.WatchKeys(devices,(slot,target)=>{
                long received=Environment.TickCount64;
                Root.DispatcherQueue.TryEnqueue(async ()=>{
                    if(token.IsCancellationRequested || closed)return;
                    string action=target==-1?"Thumb button":$"Channel {target}";
                    if(target==home.SelectedIndex+1) {
                        AppLogger.Log("Easy-Switch",action+" ignored. Check This computer on the dashboard.");
                        return;
                    }
                    if(busy || prompt || received<quietUntil || Environment.TickCount64-received>750) {
                        AppLogger.Log("Easy-Switch",action+" ignored during another operation or cooldown.");
                        return;
                    }
                    AppLogger.Log("Easy-Switch",action+" received. Switching matching devices.");
                    quietUntil=received+1200;
                    var backend=(Logitech)Backend();
                    keepResult=true;
                    await Run(()=>target==-1?backend.Send(destination):backend.Follow(target,devices[0].Path,slot),switching:true);
                });
            },token,listenKeys,destination);
        } catch(OperationCanceledException) {}
          catch(Exception e) {AppLogger.Log("Easy-Switch",e.Message);}
    }
}
}
