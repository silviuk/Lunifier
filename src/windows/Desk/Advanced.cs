using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Lunifier.Windows.Config;
using Lunifier.Windows.Core;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace Desk;

sealed partial class PanelView {
    readonly ComboBox display=Choice("Display",["Primary"]);
    readonly ToggleSwitch useDisplay=new(){Header="Use this display",IsOn=true};
    readonly Slider span=Range("Active center (%)",10,100,5,50);
    readonly Slider cooldown=Range("Cooldown (ms)",200,5000,100,500);
    readonly ToggleSwitch knock=new(){Header="Require two separate touches"};
    readonly Slider knockTime=Range("Second touch within (ms)",200,5000,100,1000);
    readonly TextBox host=new(){Header="Computer name",MaxLength=48,Text=Environment.MachineName};
    readonly ComboBox port=Choice("Bluetooth port",Enumerable.Range(1,30).Select(i=>i.ToString()).ToArray());
    readonly ToggleSwitch align=new(){Header="Move pointer on arrival",IsOn=true};
    readonly ToggleSwitch minimized=new(){Header="Start in the tray"};
    readonly ToggleSwitch resume=new(){Header="Enable configured edges on launch"};
    readonly ComboBox level=Choice("Logging",["Normal","Debug","Off"]);
    readonly TextBox logs=new(){IsReadOnly=true,AcceptsReturn=true,Height=190,MinHeight=128,
        HorizontalAlignment=HorizontalAlignment.Stretch,TextWrapping=TextWrapping.Wrap};
    readonly Dictionary<string,MonitorEdgeConfig> maps=new();
    List<MonitorInfo> monitors=MonitorManager.GetMonitors();
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct DisplayDevice {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string output,int index,ref DisplayDevice device,int flags);
    static string DisplayKey(MonitorInfo m) {
        var device=new DisplayDevice{size=Marshal.SizeOf<DisplayDevice>()};
        if(m.Output.Length>0 && EnumDisplayDevicesW(m.Output,0,ref device,1) && !string.IsNullOrEmpty(device.id))
            return device.id;
        return $"{m.Output}:{m.Left}:{m.Top}:{m.Width}:{m.Height}";
    }
    string[] outputKeys=[];
    Dictionary<string,MonitorEdgeConfig> outputs=new();
    Dictionary<string,MonitorEdgeConfig> RememberDisplays(){
        for(int i=0;i<outputKeys.Length;i++)
            if(maps.TryGetValue(i.ToString(),out var config))outputs[outputKeys[i]]=config;
        return outputs;
    }
    void MatchDisplays(){
        if(outputs.Count==0)return;
        maps.Clear();
        for(int i=0;i<outputKeys.Length;i++){
            var config=outputs.GetValueOrDefault(outputKeys[i]);
            maps[i.ToString()]=config?.Edges!=null ? new MonitorEdgeConfig {
                Enabled=config.Enabled,
                Edges=edges.Keys.ToDictionary(e=>e,e=>config.Edges.TryGetValue(e,out var ch) && ch is >=1 and <=3 ? ch:null)
            } : new MonitorEdgeConfig{Enabled=false};
        }
        DrawLayout();
    }
    void RefreshDisplays(){
        if(closed || loading)return;
        linkToggle.IsOn=false;
        enabled.IsOn=false;
        Stop();
        RememberDisplays();
        loading=true;
        try {
            monitors=MonitorManager.GetMonitors();
            outputKeys=monitors.Select(DisplayKey).ToArray();
            display.ItemsSource=monitors.Select(m=>m.Name).ToArray();
            display.SelectedIndex=0;
            MatchDisplays();
        } finally { loading=false; }
        Update();
        status.Text="Review your displays before turning edges back on.";
    }
    bool loading=true;
    int selected;
    const string startupKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string startupName="Lunifier3";
    static Slider Range(string label,int min,int max,int step,int value) =>
        new(){Header=label,Minimum=min,Maximum=max,StepFrequency=step,Value=value};
    static Button ActionButton(string title,Action click) {
        var b=new Button{Content=title};
        b.Click+=(_,_)=>click();
        return b;
    }
    void DrawLayout() {
        var prev=loading;
        loading=true;
        selected=Math.Max(0,display.SelectedIndex);
        maps.TryGetValue(selected.ToString(),out var cfg);
        useDisplay.IsOn=cfg?.Enabled??true;
        foreach(var (edge,box) in edges) box.SelectedIndex=Math.Clamp(cfg?.Edges?.GetValueOrDefault(edge)??0,0,3);
        loading=prev;
    }
    void Capture() {
        maps[selected.ToString()]=new MonitorEdgeConfig{Enabled=useDisplay.IsOn,
            Edges=edges.ToDictionary(k=>k.Key,v=>v.Value.SelectedIndex>0?(int?)v.Value.SelectedIndex:null)};
        foreach(var c in edges.Values)c.IsEnabled=useDisplay.IsOn;
    }
    AppConfig Snapshot() => new AppConfig {
        HostName=host.Text,MyChannel=home.SelectedIndex+1,TriggerEdge="",HoldDelayMs=(int)delay.Value,
        CooldownMs=(int)cooldown.Value,BorderActiveZonePct=(int)span.Value,
        KnockEnabled=knock.IsOn,KnockTimeoutMs=(int)knockTime.Value,MonitorConfigs=maps,
        SyncCursorPosition=align.IsOn,BtRfcommPort=port.SelectedIndex+1,StartMinimized=minimized.IsOn,
        LogLevel=AppLogger.GetLogLevel()
    };
    void Restore(AppConfig cfg,bool import) {
        loading=true;
        try {
            home.SelectedIndex=Math.Clamp(cfg.MyChannel-1,0,2);
            host.Text=cfg.HostName??Environment.MachineName;
            delay.Value=Math.Clamp(cfg.HoldDelayMs,50,1500);
            cooldown.Value=Math.Clamp(cfg.CooldownMs,200,5000);
            span.Value=Math.Clamp(cfg.BorderActiveZonePct,10,100);
            knock.IsOn=cfg.KnockEnabled;
            knockTime.Value=Math.Clamp(cfg.KnockTimeoutMs,200,5000);
            port.SelectedIndex=Math.Clamp(cfg.BtRfcommPort-1,0,29);
            align.IsOn=cfg.SyncCursorPosition;
            if(!import) {
                minimized.IsOn=cfg.StartMinimized;
                level.SelectedIndex=cfg.LogLevel switch {"debug"=>1,"none"=>2,_=>0};
            }
            maps.Clear();
            if(cfg.MonitorConfigs!=null)foreach(var (id,m) in cfg.MonitorConfigs) {
                if(m?.Edges==null || !int.TryParse(id,out int n) || n<0 || n>63)continue;
                maps[id]=new MonitorEdgeConfig {Enabled=m.Enabled,Edges=edges.Keys.ToDictionary(e=>e,e=>
                    m.Edges.TryGetValue(e,out var c) && c is >=1 and <=3 ? c:null)};
            }
            if(!maps.ContainsKey("0") && cfg.EdgeChannels!=null)
                maps["0"]=new MonitorEdgeConfig{Edges=edges.Keys.ToDictionary(e=>e,e=>cfg.EdgeChannels.TryGetValue(e,out var c) && c is >=1 and <=3 ? c:null)};
            display.SelectedIndex=0;
            DrawLayout();
        } finally { loading=false; }
    }
    void Import() {
        if(busy || Testing)return;
        try {
            var cfg=ReadLegacy(legacyPath,out _);
            enabled.IsOn=false; linkToggle.IsOn=false; resume.IsOn=false;
            outputs.Clear(); Restore(cfg,true); Update();
            status.Text="Imported 2.x layout and timing. Review each display before enabling edges.";
        } catch {status.Text="Couldn’t load the 2.x settings."; }
    }
    void SetupAdvanced() {
        outputKeys=monitors.Select(DisplayKey).ToArray();
        display.ItemsSource=monitors.Select(m=>m.Name).ToArray();
        display.SelectedIndex=0;
        port.SelectedIndex=4;
        body.Children.Add(display);
        body.Children.Add(useDisplay);
    }
    void Listen() {
        display.SelectionChanged+=(_,_)=>{if(!loading){DrawLayout();Update();}};
        foreach(var c in new[]{span,cooldown,knockTime})c.ValueChanged+=(_,_)=>Update();
        span.ValueChanged+=(_,_)=>{
            if(!loading && !closed && !Testing && activeTab==1)ShowPreview(false);
        };
        foreach(var c in new[]{knock,useDisplay,minimized,align,resume})c.Toggled+=(_,_)=>Update();
        host.TextChanged+=(_,_)=>Update();
        level.SelectionChanged+=(_,_)=>Update();
        port.SelectionChanged+=(_,_)=>Update();
        AppLogger.LogReceived+=Log;
        loading=false;
    }
    void Log(string line) {
        Root.DispatcherQueue.TryEnqueue(()=>{
            if(closed)return;
            var text=line+"\n"+logs.Text;
            logs.Text=text.Length>24000?text[..24000]:text;
        });
    }
    void Diagnostics() {
        Card("Startup","\uE7E8");
        var login=new ToggleSwitch{Header="Launch at sign-in"};
        if(!Testing) {
            using var key=Registry.CurrentUser.OpenSubKey(startupKey);
            login.IsOn=key?.GetValue(startupName)!=null;
        }
        login.Toggled+=(_,_)=>{
            if(Testing)return;
            try {
                using var key=Registry.CurrentUser.CreateSubKey(startupKey);
                if(login.IsOn)key.SetValue(startupName,"\""+Environment.ProcessPath+"\"");
                else key.DeleteValue(startupName,false);
            } catch {status.Text="Windows blocked the startup change.";}
        };
        body.Children.Add(login);
        body.Children.Add(minimized);
        body.Children.Add(resume);
        body.Children.Add(ActionButton("Import 2.x layout and timing",Import));
        var about=new StackPanel{Spacing=5,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,14,0,4)};
        about.Children.Add(new Image{Source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///icon.png")),Width=54,Height=54});
        var version=Title("Lunifier 3.0 RC8",19);
        version.HorizontalAlignment=HorizontalAlignment.Center;
        about.Children.Add(version);
        about.Children.Add(Label("Silviu Vlasceanu · MIT License"));
        var website=new HyperlinkButton{Content="Lunifier website ↗",NavigateUri=new Uri("https://silviuk.github.io/Lunifier/"),HorizontalAlignment=HorizontalAlignment.Center};
        about.Children.Add(website);
        current.Children.Add(about);
        Tab("Diagnostics","\uE9D9");
        Card("Activity log","\uE9F9");
        body.Children.Add(level);
        ScrollViewer.SetVerticalScrollBarVisibility(logs,ScrollBarVisibility.Auto);
        logs.Loaded+=(_,_)=>FitLog();
        body.Children.Add(logs);
        var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        row.Children.Add(ActionButton("Copy logs",()=>CopyText(logs.Text)));
        row.Children.Add(ActionButton("Clear view",()=>logs.Text=""));
        body.Children.Add(row);

    }
    void CopyText(string text) {
        try { var data=new DataPackage();data.SetText(text);Clipboard.SetContent(data); }
        catch {status.Text="Clipboard unavailable.";}
    }
    public void OnStart(Window window) {
        var args=Environment.GetCommandLineArgs().Select(a=>a.ToLowerInvariant()).ToArray();
        if(resume.IsOn && enabled.IsEnabled)enabled.IsOn=true;
        if(desktop?.Available==true && !args.Any(a=>a is "--gui" or "--show" or "-gui" or "/gui" or "-show") &&
            (minimized.IsOn || args.Any(a=>a is "--minimized" or "--daemon" or "-d" or "-minimized" or "/minimized" or "/daemon")))window.AppWindow.Hide();
    }
}
