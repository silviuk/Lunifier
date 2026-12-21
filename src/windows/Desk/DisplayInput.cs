using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Desk;

sealed class DisplayInput : IProvider {
    public static readonly string[] Names = ["DisplayPort 1","HDMI 1","HDMI 2"];
    static readonly byte[] Codes = [15,17,18];
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Physical {
        public nint handle;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
    }
    [DllImport("user32")] static extern nint MonitorFromPoint(long origin, uint flags);
    [DllImport("dxva2")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor,out uint count);
    [DllImport("dxva2")] static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor,uint count,[Out] Physical[] monitors);
    [DllImport("dxva2")] static extern bool DestroyPhysicalMonitor(nint monitor);
    [DllImport("dxva2")] static extern bool GetCapabilitiesStringLength(nint monitor,out uint length);
    [DllImport("dxva2",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern bool CapabilitiesRequestAndCapabilitiesReply(nint monitor,StringBuilder buffer,uint size);
    [DllImport("dxva2")] static extern bool SetVCPFeature(nint monitor,byte code,uint value);
    internal static bool Supports(string caps,int channel) {
        if(channel is <1 or >3)return false;
        var inputs=Regex.Match(caps,@"(?i)(?:^|[\s()])60\s*\(([0-9a-f\s]+)\)");
        return inputs.Success && Regex.Split(inputs.Groups[1].Value,@"\s+").Contains(Codes[channel-1].ToString("X2"),StringComparer.OrdinalIgnoreCase);
    }
    public Task<string> Discover()=>Task.Run(()=>Run(null));
    public Task<string> Send(int channel)=>Task.Run(()=>Run(channel));
    static string Run(int? channel) {
        var monitor=MonitorFromPoint(0,1);
        var physical=new Physical[1];
        if(!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor,out var count) || count!=1 ||
            !GetPhysicalMonitorsFromHMONITOR(monitor,1,physical))return "Select a single primary display with DDC/CI enabled.";
        var h=physical[0].handle;
        try {
            if(!GetCapabilitiesStringLength(h,out var n) || n is <1 or >65536)return "No DDC/CI input list.";
            var caps=new StringBuilder((int)n);
            if(!CapabilitiesRequestAndCapabilitiesReply(h,caps,n))return "Couldn’t read display inputs.";
            var raw=caps.ToString();
            if(channel is not int ch) {
                var names=Names.Where((_,i)=>Supports(raw,i+1)).ToArray();
                return names.Length==0?"No supported inputs reported.":string.Join(" · ",names);
            }
            if(!Supports(raw,ch))return "Display does not advertise this input.";
            return SetVCPFeature(h,0x60,Codes[ch-1])?"Requested "+Names[ch-1]:"Display rejected the change.";
        } finally {DestroyPhysicalMonitor(h);}
    }
}
