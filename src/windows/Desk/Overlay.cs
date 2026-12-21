using System.Runtime.InteropServices;
namespace Desk;

sealed partial class PanelView {
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint CreateWindowExW(uint ex,string cls,string text,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint hwnd,uint key,byte alpha,uint flags);
    [DllImport("user32")] static extern bool ShowWindow(nint hwnd,int show);
    async void PreviewEdges() {
        var bars=new List<nint>();
        try {
            var cfg=Snapshot();
            foreach(var m in monitors) {
                var layout=cfg.GetMonitorConfig(m.Id);
                if(!layout.Enabled)continue;
                foreach(var (side,channel) in layout.Edges) {
                    if(channel==null || channel==cfg.MyChannel)continue;
                    bool v=side is "left" or "right";
                    int w=v?6:m.Width*cfg.BorderActiveZonePct/100;
                    int h=v?m.Height*cfg.BorderActiveZonePct/100:6;
                    int x=side=="left"?m.Left:side=="right"?m.Right-w:m.Left+(m.Width-w)/2;
                    int y=side=="top"?m.Top:side=="bottom"?m.Bottom-h:m.Top+(m.Height-h)/2;
                    // Transparent to input, topmost and non-activating.
                    var bar=CreateWindowExW(0x080800a8,"STATIC","",0x80000006,x,y,w,h,0,0,0,0);
                    if(bar==0)continue;
                    bars.Add(bar);
                    SetLayeredWindowAttributes(bar,0,230,2);
                    ShowWindow(bar,4);
                }
            }
            if(bars.Count==0)status.Text="Choose an edge and another channel first.";
            await Task.Delay(1500);
        } finally {foreach(var bar in bars)DestroyWindow(bar);}
    }
}
