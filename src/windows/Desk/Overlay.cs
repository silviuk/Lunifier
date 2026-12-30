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
            foreach(var strip in segments.Values)strip.Background=Brush(Dark?0xffa45eu:0xc34d00u);
            zoneHint.Foreground=Muted;
        });
        body.Children.Add(zone);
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
    void ShowPreview(bool explicitRequest){
        fade.Stop();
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
                // A dark backing keeps the bright strip visible on light desktops.
                foreach(int thickness in new[]{10,6}){
                    var (x,y,w,h)=Bounds(m,side,cfg.BorderActiveZonePct,thickness);
                    if(count==bars.Count){
                        // STATIC black/white rectangles, click-through and never focused.
                        var bar=CreateWindowExW(0x080800a8,"STATIC","",thickness==10?0x80000004u:0x80000006u,x,y,w,h,0,0,0,0);
                        if(bar==0){ClearPreview();status.Text="Couldn’t show the edge preview.";return;}
                        bars.Add(bar);
                        SetLayeredWindowAttributes(bar,0,235,2);
                    }
                    SetWindowPos(bars[count++],-1,x,y,w,h,0x0050);
                }
            }
        }
        while(bars.Count>count){DestroyWindow(bars[^1]);bars.RemoveAt(bars.Count-1);}
        if(count>0)fade.Start();
        else if(explicitRequest)status.Text="Choose an edge and another channel first.";
    }
}
