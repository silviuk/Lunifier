using System.Runtime.InteropServices;

namespace Lunifier.Windows.Core;

public partial class HidppEngine
{
    internal static bool Matches(byte[] reply, int length, byte slot) =>
        length == 20 && reply.Length >= length && reply[0] == 0x11 &&
        reply[1] == slot && reply[2] == 0 && reply[3] == 0x0d && reply[4] is > 0 and < 0xff;

    // Check identity and CHANGE_HOST on the same handle used for the switch.
    // Old scan results and sleeping slot cache entries cannot authorize a write.
    internal static async Task<string> VerifiedRequest(LogitechDevice device, int? channel)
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
            var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(handle, ref attrs) || attrs.VendorID != LogitechVid ||
                attrs.ProductID != device.Pid || !HidD_GetPreparsedData(handle, out var data)) return "Device changed";
            try {
                var caps = new HIDP_CAPS();
                if (HidP_GetCaps(data, ref caps) != 0x110000 ||
                    caps.UsagePage is not (0xff00 or 0xff43) ||
                    caps.InputReportByteLength != 20 || caps.OutputReportByteLength != 20)
                    return "Unsupported endpoint";
            } finally { HidD_FreePreparsedData(data); }

            using var deadline = new CancellationTokenSource(500);
            await using var port = new FileStream(handle, FileAccess.ReadWrite, 1, true);
            byte[] request = new byte[20];
            request[0]=0x11;
            request[1]=device.DeviceIndex;
            request[3]=0x0d;
            request[4]=0x18;
            request[5]=0x14;
            await port.WriteAsync(request,deadline.Token);
            var reply = new byte[20];
            while (true) {
                int n = await port.ReadAsync(reply,deadline.Token);
                if (n==0) return "Disconnected";
                if (Matches(reply,n,device.DeviceIndex)) break;
            }
            if (channel is null) return "Ready";
            request[2]=reply[4];
            request[3]=0x1d;
            request[4]=(byte)(channel.Value-1);
            request[5]=0;
            await port.WriteAsync(request,deadline.Token);
            return "Sent";
        }
        catch (OperationCanceledException) { return "No response"; }
        catch (IOException) { return "Disconnected"; }
        catch (UnauthorizedAccessException) { return "Access denied"; }
    }
}
