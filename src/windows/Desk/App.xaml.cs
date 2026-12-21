using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Lunifier.Windows.Config;
using Lunifier.Windows.Core;
using System.Text.Json;

namespace Desk;

public partial class App : Application
{
    private Window? window;
    EventWaitHandle? wake;
    RegisteredWaitHandle? listener;
    public App() {
        if(PanelView.Testing)UnhandledException+=(_,e)=>File.WriteAllText(
            Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),e.Message+"\n"+e.Exception);
        InitializeComponent();
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if(!PanelView.Testing) {
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Lunifier3Preview.Show",out bool first);
            if(!first){wake.Set();wake.Dispose();Exit();return;}
        }
        window = new Window { Title = "Lunifier 3 · Preview", SystemBackdrop = new MicaBackdrop() };
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(750,850));
        var view = new PanelView();
        window.Content = view.Root;
        if (PanelView.Testing) view.Root.Loaded += async (_,_) => {
            try { await view.Check(); Environment.Exit(0); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),ex.ToString()); Environment.Exit(1); }
        };
        if(!PanelView.Testing) view.Attach(window);
        window.Closed += (_,_) => {listener?.Unregister(null);wake?.Dispose();view.Close();};
        window.Activate();
        if(wake!=null) {
            view.OnStart(window);
            listener=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>window.DispatcherQueue.TryEnqueue(()=>{
                window.AppWindow.Show();window.Activate();
            }),null,Timeout.Infinite,false);
        }
    }
}

sealed partial class PanelView
{
    public ScrollViewer Root { get; } = new();
    StackPanel body = null!;
    readonly StackPanel sections = new() { Padding = new Thickness(28), Spacing=14, MaxWidth=730 };
    readonly TextBlock status = Label("Choose a connection and find your devices.");
    readonly TextBox ip = new() { Header="KVM address · unencrypted TCP 5000", PlaceholderText="192.168.1.10" };
    readonly ComboBox provider = Choice("Connection", ["Logitech · all supported devices", "Logi Bolt", "Unifying", "Huawei WYN · discovery only", "TESmart 8×1","Monitor input · primary display (DDC/CI)","Bluetooth only","USB receivers only"]);
    readonly ComboBox home = Choice("This computer", ["Channel 1","Channel 2","Channel 3"]);
    readonly ComboBox theme = Choice("Theme", ["System","Light","Dark"]);
    readonly Slider delay = new() { Header="Edge delay (ms)", Minimum=50, Maximum=1500, StepFrequency=25,Value=350 };
    readonly ToggleSwitch enabled = new() { Header="Switch at the screen edge" };
    readonly ToggleSwitch repeat = new() { Header="Rearm after the pointer returns" };
    (string Edge, int X, int Y)? parked;
    readonly Dictionary<string,ComboBox> edges = new();
    readonly List<Button> channels = new();
    readonly HidppEngine engine = new();
    EdgeDetector? detector;
    bool busy;
    public static bool Testing => Environment.GetCommandLineArgs().Contains("--smoke");
    public async Task Check() {
        if(ValidPeer("00:00:00:00:00:00") || ValidPeer("bad") || !ValidPeer("10:23:45:67:89:AB")) throw new Exception();
        if(Entry("left")!="right" || Entry("manual")!=null || SafeText(new string('a',4097))!=null) throw new Exception();
        if(!DisplayInput.Supports("vcp(60(0f 11 12))",2) || DisplayInput.Supports("vcp(60(0f 11))",3) || DisplayInput.Supports("160(11)",2)) throw new Exception();
        for(int i=0;i<provider.Items.Count;i++) {
            provider.SelectedIndex=i;
            var saved=new Prefs(0,0,350,new(),"",provider.SelectedIndex);
            var prefs=JsonSerializer.Deserialize<Prefs>(JsonSerializer.Serialize(saved))!;
            if(SavedProvider(prefs.Provider)!=i)throw new Exception("Connection changed on reload");
        }
        provider.SelectedIndex=0;
        var sample=Convert.FromHexString("4C554E4901051023456789AB00000000");
        if(ParseBeacon(sample)?.mac!="10:23:45:67:89:AB")throw new Exception("Discovery");
        sample[5]=31;
        if(ParseBeacon(sample)!=null)throw new Exception("Invalid beacon");
        var imported=new AppConfig { MyChannel=2,HoldDelayMs=225,KnockEnabled=true,BorderActiveZonePct=80 };
        imported.SetMonitorConfig("0",true,new() {["right"]=3});
        imported.SetMonitorConfig("1",false,new() {["left"]=1});
        Restore(imported,true);Update();
        if(!knock.IsOn || span.Value!=80 || delay.Value!=225 || edges["right"].SelectedIndex!=3 ||
            maps["1"].Enabled || !enabled.IsEnabled || copy.IsOn)throw new Exception("Layout import");
        useDisplay.IsOn=false;
        if(enabled.IsEnabled)throw new Exception("Disabled monitor");
        var reply=new byte[20];
        reply[0]=17; reply[1]=2; reply[3]=13; reply[4]=8;
        if(!HidppEngine.Matches(reply,20,2) || HidppEngine.Matches(reply,20,1) || HidppEngine.Matches(reply,4,2)) throw new Exception();
        reply[3]=0;
        if(HidppEngine.Matches(reply,20,2)) throw new Exception();
        foreach(var mode in new[]{2,1,0}) {
            theme.SelectedIndex=mode;
            await Task.Delay(150);
            if(mode!=0 && Root.ActualTheme!=(ElementTheme)mode) throw new Exception($"Theme {mode}: {Root.ActualTheme}");
        }
        for(int i=0;i<3;i++) {
            home.SelectedIndex=i;
            await Task.Delay(50);
            if(channels.Where((b,j)=>b.IsEnabled!=(j!=i)).Any()) throw new Exception();
            if(!Tesmart.Packet(i+1).SequenceEqual(new byte[]{170,187,3,1,(byte)(i+1),238})) throw new Exception();
        }
        provider.SelectedIndex=3;
        if(channels.Any(b=>b.IsEnabled)) throw new Exception();
        provider.SelectedIndex=4;
        foreach(var address in new[]{"8.8.8.8","127.0.0.1","localhost","172.32.0.1","10.0.0.255","10.0.0.0"}) {
            ip.Text=address;
            await Task.Delay(50);
            if(channels.Any(b=>b.IsEnabled)) throw new Exception();
        }
        ip.Text="192.168.1.1";
        await Task.Delay(50);
        if(!channels.All(b=>b.IsEnabled) || enabled.IsOn) throw new Exception();
        provider.SelectedIndex=5;
        await Task.Delay(50);
        if(!channels.All(b=>b.IsEnabled) || enabled.IsEnabled || (string)channels[1].Content!="HDMI 1")throw new Exception();
    }
    static readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lunifier3","desk.json");
    record Prefs(int Home,int Theme,int Delay,Dictionary<string,int> Edges,string Address,int Provider,string Peer="",int Remote=1,AppConfig? Layout=null,bool Resume=false,bool Repeat=false);

    static ComboBox Choice(string title, string[] items) => new() {Header=title,ItemsSource=items,SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    static TextBlock Label(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap};
    void Heading(string text, int size) {
        if(size==21 && text!="Devices"){
            var content=new StackPanel{Spacing=12,Visibility=Visibility.Collapsed};
            var button=new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton {
                Content="＋  "+text,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Left,MinHeight=44 };
            AutomationProperties.SetName(button,text);
            button.Checked+=(_,_)=>{button.Content="−  "+text;content.Visibility=Visibility.Visible;};
            button.Unchecked+=(_,_)=>{button.Content="＋  "+text;content.Visibility=Visibility.Collapsed;};
            sections.Children.Add(button);
            sections.Children.Add(content);
            body=content;
            return;
        }
        var label=Label(text);
        label.FontSize=size;
        label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        body.Children.Add(label);
    }
    public PanelView()
    {
        Root.Content=sections;
        body=sections;
        Heading("Your desk",32);
        body.Children.Add(Label("Pair each computer to its own channel. Switching can move your keyboard and mouse away from this screen."));
        var grid=new Grid {ColumnSpacing=12};
        for(int i=1;i<=3;i++) {
            int channel=i;
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var button=new Button {HorizontalAlignment=HorizontalAlignment.Stretch, MinHeight=76};
            button.Click+=async (_,_)=> await Switch(channel,true);
            Grid.SetColumn(button,i-1);
            grid.Children.Add(button);
            channels.Add(button);
        }
        body.Children.Add(grid);
        body.Children.Add(status);
        AutomationProperties.SetLiveSetting(status,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Heading("Devices",21);
        body.Children.Add(provider);
        body.Children.Add(ip);
        var scan=new Button {Content="Check devices"};
        scan.Click+=async (_,_)=>{ enabled.IsOn=false; await Run(()=>Backend().Discover()); };
        body.Children.Add(scan);
        Heading("Screen edges",21);
        body.Children.Add(home);
        SetupAdvanced();
        var layout=new Grid {ColumnSpacing=10,RowSpacing=10};
        for(int i=0;i<2;i++){layout.ColumnDefinitions.Add(new()); layout.RowDefinitions.Add(new(){Height=GridLength.Auto});}
        foreach(var edge in new[]{"Left","Right","Top","Bottom"}) {
            var c=Choice(edge,["Off","Channel 1","Channel 2","Channel 3"]);
            Grid.SetColumn(c,edges.Count%2); Grid.SetRow(c,edges.Count/2);
            layout.Children.Add(c); edges.Add(edge.ToLowerInvariant(),c);
        }
        body.Children.Add(layout);
        body.Children.Add(ActionButton("Preview active edges",PreviewEdges));
        body.Children.Add(delay);
        body.Children.Add(span);
        body.Children.Add(cooldown);
        body.Children.Add(knock);
        body.Children.Add(knockTime);
        body.Children.Add(enabled);
        body.Children.Add(repeat);
        body.Children.Add(Label("Choose an edge on each display. With rearming off, this works once."));
        if(!NoSync)AddLink();
        Heading("Appearance and shortcuts",21);
        var shortcutsPanel=body;
        body.Children.Add(theme);
        Diagnostics();
        body=shortcutsPanel;
        try {
            if(!Testing && File.Exists(path) && JsonSerializer.Deserialize<Prefs>(File.ReadAllText(path)) is {} p) {
                address.Text=p.Peer??""; remote.SelectedIndex=Math.Clamp(p.Remote,0,2);
                home.SelectedIndex=Math.Clamp(p.Home,0,2); theme.SelectedIndex=Math.Clamp(p.Theme,0,2);
                delay.Value=Math.Clamp(p.Delay,50,1500);ip.Text=p.Address??"";
                provider.SelectedIndex=SavedProvider(p.Provider);
                foreach(var (e,c) in edges)c.SelectedIndex=Math.Clamp(p.Edges?.GetValueOrDefault(e)??0,0,3);
                if(p.Layout!=null)Restore(p.Layout,false);
                resume.IsOn=p.Resume;
                repeat.IsOn=p.Repeat;
            }
        } catch {status.Text="Couldn’t load the preview settings.";}
        foreach(var c in edges.Values.Append(home).Append(provider)) c.SelectionChanged+=(_,_)=>Update();
        theme.SelectionChanged+=(_,_)=>Save();
        ip.TextChanged+=(_,_)=>Update();
        delay.ValueChanged+=(_,_)=>Update();
        enabled.Toggled+=(_,_)=>{if(!enabled.IsOn)parked=null;Update();};
        repeat.Toggled+=(_,_)=>{if(!repeat.IsOn)enabled.IsOn=false;Update();};
        Listen();
        Update();
    }
    int SavedProvider(int value) => value>=0 && value<provider.Items.Count ? value : 0;
    bool IsLogitech=>provider.SelectedIndex is 0 or 1 or 2 or 6 or 7;
    static bool NoSync=>Environment.GetEnvironmentVariable("LUNIFIER_NO_BTSYNC")=="1" || Environment.GetCommandLineArgs().Any(a=>a.ToLowerInvariant() is "--no-btsync" or "-nobtsync" or "/nobtsync") || File.Exists(Path.Combine(AppContext.BaseDirectory,"no-btsync"));
    IProvider Backend() => provider.SelectedIndex switch {
        6=>new Logitech(engine,TransportType.Bluetooth),7=>new Logitech(engine,TransportType.Unifying,true),
        1=>new Logitech(engine,TransportType.Bolt),2=>new Logitech(engine,TransportType.Unifying),
        3=>new Huawei(),4=>new Tesmart(ip.Text),5=>new DisplayInput(),_=>new Logitech(engine,null)
    };
    void Save() {
        if(loading)return;
        Root.RequestedTheme=(ElementTheme)theme.SelectedIndex;
        if(Testing)return;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,JsonSerializer.Serialize(new Prefs(home.SelectedIndex,theme.SelectedIndex,(int)delay.Value,
                edges.ToDictionary(k=>k.Key,v=>v.Value.SelectedIndex),ip.Text,provider.SelectedIndex,address.Text,remote.SelectedIndex,Snapshot(),resume.IsOn,repeat.IsOn)));
        } catch {status.Text="Couldn’t save your layout.";}
    }
    public void Stop() { detector?.Stop(); detector=null; }
    void Update() {
        if(loading || closed)return;
        Stop();
        Capture();
        knockTime.IsEnabled=knock.IsOn;
        AppLogger.SetLogLevel(level.SelectedIndex switch {1=>"debug",2=>"none",_=>"normal"});
        Save();
        RefreshLink();
        provider.IsEnabled=ip.IsEnabled=!busy;
        bool kvm=provider.SelectedIndex==4;
        ip.Visibility=kvm?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<3;i++) {
            bool here=i==home.SelectedIndex && IsLogitech;
            channels[i].Content=provider.SelectedIndex==5 ? DisplayInput.Names[i] : here ? $"Channel {i+1}\nThis computer" : $"Channel {i+1}\nSwitch →";
            channels[i].IsEnabled=!busy && !here && provider.SelectedIndex!=3 && (!kvm || Tesmart.Valid(ip.Text));
        }
        var config=Snapshot();
        var active=monitors.Select(m=>config.GetMonitorConfig(m.Id)).Where(m=>m.Enabled)
            .SelectMany(m=>m.Edges.Values).Where(v=>v.HasValue).ToArray();
        enabled.IsEnabled=IsLogitech && active.Length>0 && !active.Contains(config.MyChannel);
        repeat.IsEnabled=enabled.IsEnabled && !busy;
        if(!enabled.IsEnabled) enabled.IsOn=false;
        if(!enabled.IsOn || busy)return;

        var current=new EdgeDetector(config);
        if(parked is {} pos) current.NotifySwitchedOut(pos.Edge,pos.X,pos.Y);
        current.OnTriggerCallback=(edge,x,y,ratio,mid,ch)=>Root.DispatcherQueue.TryEnqueue(async ()=>{
            if(current==detector && config.GetMonitorConfig(mid).Edges.TryGetValue(edge,out var requested) && requested is int target) {
                if(repeat.IsOn) parked=(edge,x,y);
                await Switch(target,false,edge,ratio);
            }
        });
        detector=current;
        detector.Start();
    }
    async Task Run(Func<Task<string>> operation) {
        if(busy || closed)return;
        busy=true; Update(); status.Text="Working…";
        try {status.Text=await operation();}
        catch(Exception ex){status.Text="Couldn’t complete the request. "+ex.Message;}
        finally {busy=false;Update();}
    }
    async Task Switch(int channel,bool manual,string edge="manual",double ratio=0.5) {
        if(prompt || closed || !channels[channel-1].IsEnabled)return;
        if(busy)return;
        if(manual || !repeat.IsOn)enabled.IsOn=false;
        var backend=Backend();
        if(manual) {
            var ask=new ContentDialog { XamlRoot=Root.XamlRoot,Title=backend is DisplayInput ? $"Switch primary display to {DisplayInput.Names[channel-1]}?" : $"Switch to channel {channel}?",
                Content=backend is DisplayInput ? "This can blank the screen. Use the monitor buttons to return. USB devices may stay on this computer." : "Use the physical channel button to return if needed.",PrimaryButtonText="Switch",CloseButtonText="Cancel",RequestedTheme=Root.RequestedTheme };
            prompt=true;
            try { if(await ask.ShowAsync()!=ContentDialogResult.Primary)return; }
            finally {prompt=false;}
        }
        var link=peer;
        bool sharing=share;
        bool success=false;
        await Run(async ()=>{
            var result=await backend.Send(channel);
            success=backend is Logitech {AllSent:true};
            if(!closed && link!=null && link==peer && backend is Logitech {AllSent:true} &&
                remote.SelectedIndex+1==channel && link.IsConnected)
                await Task.Run(()=>link.ConfirmSwitch(channel,edge,ratio,()=>sharing ? ReadText(link) : null));
            return result;
        });
        if(!success && !closed)enabled.IsOn=false;
    }
}
