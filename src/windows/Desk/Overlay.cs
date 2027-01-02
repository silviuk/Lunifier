using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Lunifier.Windows.Core;
namespace Desk;

sealed partial class PanelView {
    readonly Grid zone=new(){HorizontalAlignment=HorizontalAlignment.Center};
    readonly Dictionary<string,Border> segments=new();
    readonly TextBlock percent=Title("",19), zoneHint=Label("");
    readonly Button previewButton=new(){Content="Preview active edges"};
    void AddZonePreview(){
        fade.Tick+=(_,_)=>ClearPreview();
        var frame=new Border{BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(6),Margin=new Thickness(2)};
        zone.Children.Add(frame);
        percent.HorizontalAlignment=HorizontalAlignment.Center;
        percent.VerticalAlignment=VerticalAlignment.Center;
        zone.Children.Add(percent);
        foreach(var side in edges.Keys){
            var strip=new Border{CornerRadius=new CornerRadius(3),
                HorizontalAlignment=side=="left"?HorizontalAlignment.Left:side=="right"?HorizontalAlignment.Right:HorizontalAlignment.Center,
                VerticalAlignment=side=="top"?VerticalAlignment.Top:side=="bottom"?VerticalAlignment.Bottom:VerticalAlignment.Center};
            segments.Add(side,strip);
            zone.Children.Add(strip);
        }
        paint.Add(()=>{
            frame.BorderBrush=Brush(Dark?0x77777fu:0x93939au);
            frame.Background=Brush(Dark?0x202023u:0xf5f5f7u);
            foreach(var strip in segments.Values)strip.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(EdgeColor);
            zoneHint.Foreground=Muted;
        });
        span.Header="Active length";
        AutomationProperties.SetName(span,"Centered portion of each assigned edge");
        body.Children.Add(span);
        body.Children.Add(zoneHint);
        previewButton.Click+=(_,_)=>ShowPreview(true);
        body.Children.Add(previewButton);
        DrawZone();
    }
    void DrawZone(){
        var m=monitors.ElementAtOrDefault(selected);
        double aspect=m is {Width:>0,Height:>0} ? (double)m.Width/m.Height : 16d/9;
        zone.Width=Math.Min(204,124*aspect);
        zone.Height=Math.Min(124,204/aspect);
        percent.Text=$"{span.Value:0}%";
        bool sample=SampleArea;
        foreach(var (side,strip) in segments){
            bool vertical=side is "left" or "right";
            bool visible=sample || (useDisplay.IsOn && edges[side].SelectedIndex>0 && edges[side].SelectedIndex!=home.SelectedIndex+1);
            strip.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            strip.Width=vertical?6:zone.Width*span.Value/100;
            strip.Height=vertical?zone.Height*span.Value/100:6;
        }
        double margin=(100-span.Value)/2;
        zoneHint.Text=!useDisplay.IsOn?"This display is disabled.":
            edges.Values.Any(e=>e.SelectedIndex==home.SelectedIndex+1)?"Choose a channel other than this computer’s.":
            sample?"Sample only. Choose a destination channel above to use an edge.":
            margin==0?"The full length of each highlighted edge is active.":
            $"The middle {span.Value:0}% is active. The outer {margin:0.#}% at each end stays off.";
        previewButton.Content=sample?"Preview all four edges":"Preview active edges";
        previewButton.IsEnabled=sample || maps.Values.Any(map=>map.Enabled && map.Edges.Values.Any(c=>c.HasValue && c!=home.SelectedIndex+1));
    }
    bool SampleArea=>useDisplay.IsOn && edges.Values.All(e=>e.SelectedIndex<=0);

    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint CreateWindowExW(uint ex,string cls,string text,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint hwnd,uint key,byte alpha,uint flags);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    delegate nint StripProc(nint hwnd,uint msg,nuint wp,nint lp,nuint id,nuint color);
    static readonly StripProc paintStrip=PaintStrip;
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint hwnd,StripProc proc,nuint id,nuint color);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint hwnd,uint msg,nuint wp,nint lp);
    [DllImport("user32")] static extern bool InvalidateRect(nint hwnd,nint rect,bool erase);
    [DllImport("user32")] static extern bool UpdateWindow(nint hwnd);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd,out StripRect rect);
    [DllImport("user32")] static extern nint BeginPaint(nint hwnd,out PaintData data);
    [DllImport("user32")] static extern bool EndPaint(nint hwnd,ref PaintData data);
    [DllImport("user32")] static extern int FillRect(nint dc,ref StripRect rect,nint brush);
    [DllImport("gdi32")] static extern nint GetStockObject(int index);
    [DllImport("gdi32")] static extern uint SetDCBrushColor(nint dc,uint color);
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32")] static extern uint GetPixel(nint dc,int x,int y);
    void CheckStripColor() {
        var expected=systemColors.GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
        if(segments.Values.Any(s=>s.Background is not Microsoft.UI.Xaml.Media.SolidColorBrush b || b.Color!=expected)
           || StripColor!=(uint)(expected.R | expected.G<<8 | expected.B<<16))
            throw new Exception("Windows accent mismatch");
        var bar=bars[1];
        var dc=GetDC(bar);
        try {
            uint actual=GetPixel(dc,2,2);
            if(actual!=StripColor)throw new Exception($"Strip color {actual:x} expected {StripColor:x}");
        } finally {ReleaseDC(bar,dc);}
    }
    [StructLayout(LayoutKind.Sequential)] struct StripRect {public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential,Size=72)] struct PaintData { public nint dc; }
    static nint PaintStrip(nint hwnd,uint msg,nuint wp,nint lp,nuint id,nuint color) {
        if(msg==0x14)return 1; // WM_ERASEBKGND
        if(msg!=0x0f && msg!=0x318)return DefSubclassProc(hwnd,msg,wp,lp);
        PaintData data=default;
        var dc=msg==0x0f?BeginPaint(hwnd,out data):(nint)wp;
        if(dc!=0 && GetClientRect(hwnd,out var rect)) {
            var old=SetDCBrushColor(dc,(uint)color);
            FillRect(dc,ref rect,GetStockObject(18)); // DC_BRUSH
            SetDCBrushColor(dc,old);
        }
        if(msg==0x0f)EndPaint(hwnd,ref data);
        return 0;
    }
    uint StripColor {
        get { var c=EdgeColor; return (uint)(c.R | c.G<<8 | c.B<<16); }
    }
    readonly List<nint> bars=new();
    readonly DispatcherTimer fade=new(){Interval=TimeSpan.FromSeconds(2)};
    void ClearPreview(){
        fade.Stop();
        foreach(var bar in bars)DestroyWindow(bar);
        bars.Clear();
    }
    static (int x,int y,int w,int h) Bounds(MonitorInfo m,string side,int pct,int thickness){
        bool vertical=side is "left" or "right";
        int w=vertical?thickness:m.Width*pct/100;
        int h=vertical?m.Height*pct/100:thickness;
        int x=side=="left"?m.Left:side=="right"?m.Right-w:m.Left+(m.Width-w)/2;
        int y=side=="top"?m.Top:side=="bottom"?m.Bottom-h:m.Top+(m.Height-h)/2;
        return (x,y,w,h);
    }
    void ShowPreview(bool explicitRequest,bool refresh=false){
        if(!refresh)fade.Stop();
        int count=0;
        bool sample=SampleArea;
        var cfg=Snapshot();
        foreach(var m in monitors){
            // Samples are visual only. Never put them into the switching configuration.
            if(sample && m!=monitors.ElementAtOrDefault(selected))continue;
            var map=cfg.GetMonitorConfig(m.Id);
            if(!sample && !map.Enabled)continue;
            foreach(var side in segments.Keys){
                if(!sample && (map.Edges.GetValueOrDefault(side) is not int channel || channel==cfg.MyChannel))continue;
                // Contrast backing and accent share the same click-through window pair.
                foreach(int thickness in new[]{10,6}){
                    var (x,y,w,h)=Bounds(m,side,cfg.BorderActiveZonePct,thickness);
                    if(count==bars.Count){
                        var bar=CreateWindowExW(0x080800a8,"STATIC","",0x80000000u,x,y,w,h,0,0,0,0);
                        if(bar==0){ClearPreview();status.Text="Couldn’t show the edge preview.";return;}
                        bars.Add(bar);
                        SetLayeredWindowAttributes(bar,0,thickness==10?(byte)190:(byte)255,2);
                    }
                    var hwnd=bars[count++];
                    uint color=thickness==10?(Dark?0x101010u:0xffffffu):StripColor;
                    if(!SetWindowSubclass(hwnd,paintStrip,1,color)){
                        ClearPreview();status.Text="Couldn’t paint the edge preview.";return;
                    }
                    SetWindowPos(hwnd,-1,x,y,w,h,0x0050);
                    InvalidateRect(hwnd,0,false);
                    UpdateWindow(hwnd);
                }
            }
        }
        while(bars.Count>count){DestroyWindow(bars[^1]);bars.RemoveAt(bars.Count-1);}
        if(count>0){if(!refresh)fade.Start();}
        else if(explicitRequest)status.Text="Choose an edge and another channel first.";
    }
}
