using System.Runtime.InteropServices;

namespace Lunifier.Windows.Core;

public partial class HidppEngine
{
    internal static bool Matches(byte[] reply, int length, byte slot) =>
        length == 20 && reply.Length >= length && reply[0] == 0x11 &&
        reply[1] == slot && reply[2] == 0 && reply[3] == 0x0d && reply[4] is > 0 and < 0xff;

    // CHANGE_HOST.getHostInfo returns the number of hosts and a zero-based active host.
    // The HID++ address (receiver slot or 0xff) is independent of that channel.
    internal static int? ReadChannel(byte[] reply,int n,byte slot,byte feature) =>
        n==20 && reply.Length>=n && reply[0]==17 && reply[1]==slot && feature is >0 and <255 &&
        reply[2]==feature && reply[3]==0x0c && reply[4] is >=1 and <=3 && reply[5]<reply[4] ? reply[5]+1 : null;

    static async Task<string> HostInfo(FileStream port,byte slot,byte feature,CancellationToken cancel) {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(140);
        try {
            var report=new byte[20];
            report[0]=17;report[1]=slot;report[2]=feature;report[3]=0x0c;
            await port.WriteAsync(report,limit.Token);
            while(true) {
                int n=await port.ReadAsync(report,limit.Token);
                if(n==0)return "Disconnected";
                if(ReadChannel(report,n,slot,feature) is int channel)return $"Channel {channel} · Ready";
                if(n>=5 && report[1]==slot && report[2]==255 && report[3]==feature && report[4]==12)break;
            }
        } catch(OperationCanceledException) when(!cancel.IsCancellationRequested) { }
        // Some devices support switching but don't report a channel.
        return "Ready";
    }

    // A receiver can gain an awake keyboard without any Windows device-change event.
    // Probe absent slots together, after sending to the already verified devices.
    internal static async Task<LogitechDevice[]> AwakeSlots(LogitechDevice receiver,HashSet<byte> known) {
        if(!receiver.IsReceiver || known.Count==6)return [];
        using var handle=CreateFile(receiver.Path,GENERIC_READ | GENERIC_WRITE,FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,OPEN_EXISTING,FILE_FLAG_OVERLAPPED,IntPtr.Zero);
        if(handle.IsInvalid || !ValidEndpoint(handle,receiver))throw new IOException("Receiver changed during switch.");
        await using var port=new FileStream(handle,FileAccess.ReadWrite,1,true);
        using var deadline=new CancellationTokenSource(120);
        var found=new List<LogitechDevice>();
        var report=new byte[20];
        bool queried=false;
        try {
            for(byte slot=1;slot<=6;slot++) {
                if(known.Contains(slot))continue;
                report[0]=17;report[1]=slot;report[3]=14;report[4]=24;report[5]=20;
                await port.WriteAsync(report,deadline.Token);
            }
            queried=true;
            while(known.Count<6) {
                int n=await port.ReadAsync(report,deadline.Token);
                if(n==0)throw new IOException("Receiver disconnected.");
                byte slot=report[1];
                if(n!=20 || report[0]!=17 || slot is <1 or >6 || report[2]!=0 || report[3]!=14 ||
                   report[4] is 0 or 255 || !known.Add(slot))continue;
                found.Add(new LogitechDevice{Name="Logitech device",Transport=receiver.Transport,
                    DeviceIndex=slot,Path=receiver.Path,Pid=receiver.Pid,FeatureResolved=true});
            }
        } catch(OperationCanceledException) when(deadline.IsCancellationRequested) {
            if(!queried)throw new IOException("Slot check timed out.");
        }
        return found.ToArray();
    }

    static bool ValidEndpoint(Microsoft.Win32.SafeHandles.SafeFileHandle handle,LogitechDevice device) {
        var attrs=new HIDD_ATTRIBUTES { Size=Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if(!HidD_GetAttributes(handle,ref attrs) || attrs.VendorID!=LogitechVid ||
           attrs.ProductID!=device.Pid || !HidD_GetPreparsedData(handle,out var data))return false;
        try {
            var caps=new HIDP_CAPS();
            return HidP_GetCaps(data,ref caps)==0x110000 && caps.UsagePage is 0xff00 or 0xff43 &&
                caps.InputReportByteLength==20 && caps.OutputReportByteLength==20;
        } finally { HidD_FreePreparsedData(data); }
    }

    // Check identity and CHANGE_HOST on the same handle used for the switch.
    // Old scan results and sleeping slot cache entries cannot authorize a write.
    internal static async Task<string> VerifiedRequest(LogitechDevice device, int? channel, CancellationToken token=default)
    {
        if (channel is < 1 or > 3 || device.Vid != LogitechVid ||
            (device.IsReceiver ? device.DeviceIndex is < 1 or > 6 :
             device.Transport != TransportType.Bluetooth || device.DeviceIndex != 0xff))
            return "Unsupported";
        try
        {
            using var handle = CreateFile(device.Path, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle.IsInvalid) return Marshal.GetLastWin32Error()==5 ? "Access denied" : "Unavailable";
            if(!ValidEndpoint(handle,device))return "Device changed or unsupported endpoint";
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(500);
            await using var port = new FileStream(handle, FileAccess.ReadWrite, 1, true);
            byte[] request = new byte[20];
            request[0]=0x11;
            request[1]=device.DeviceIndex;
            request[3]=0x0d;
            request[4]=0x18;
            request[5]=0x14;
            var reply = new byte[20];
            // Retry only discovery. Never repeat a channel command whose write may have succeeded.
            for(int attempt=0;;attempt++) {
                using var probe=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                if(channel.HasValue && attempt==0)probe.CancelAfter(170);
                await port.WriteAsync(request,deadline.Token);
                try {
                    while(true) {
                        int n=await port.ReadAsync(reply,probe.Token);
                        if(n==0)return "Disconnected";
                        if(Matches(reply,n,device.DeviceIndex))break;
                    }
                    break;
                } catch(OperationCanceledException) when(!deadline.IsCancellationRequested && attempt==0 && channel.HasValue) {}
            }
            if (channel is null) return await HostInfo(port,device.DeviceIndex,reply[4],token);
            request[2]=reply[4];
            request[3]=0x1d;
            request[4]=(byte)(channel.Value-1);
            request[5]=0;
            deadline.CancelAfter(250);
            try { await port.WriteAsync(request,deadline.Token); }
            catch(OperationCanceledException) when(!token.IsCancellationRequested) { return "Switch unconfirmed"; }
            return "Sent";
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return "No response"; }
        catch (IOException) { return "Disconnected"; }
        catch (UnauthorizedAccessException) { return "Access denied"; }
    }
}
