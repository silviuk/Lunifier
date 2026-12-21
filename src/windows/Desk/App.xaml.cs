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
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Window { Title = "Lunifier 3 · Preview", SystemBackdrop = new MicaBackdrop() };
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(750,850));
        var view = new PanelView();
        window.Content = view.Root;
        if (PanelView.Testing) view.Root.Loaded += async (_,_) => {
            try { await view.Check(); Environment.Exit(0); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"smoke-error.txt"),ex.ToString()); Environment.Exit(1); }
        };
        if(!PanelView.Testing) view.Attach(window);
        window.Closed += (_,_) => view.Close();
        window.Activate();
    }
}

sealed partial class PanelView
{
    public ScrollViewer Root { get; } = new();
    readonly StackPanel body = new() { Padding = new Thickness(28), Spacing=14, MaxWidth=730 };
    readonly TextBlock status = Label("Choose a connection and find your devices.");
    readonly TextBox ip = new() { Header="KVM address · unencrypted TCP 5000", PlaceholderText="192.168.1.10" };
    readonly ComboBox provider = Choice("Connection", ["Logitech · all supported devices", "Logi Bolt", "Unifying", "Huawei WYN · discovery only", "TESmart 8×1","Monitor input · primary display (DDC/CI)"]);
    readonly ComboBox home = Choice("This computer", ["Channel 1","Channel 2","Channel 3"]);
    readonly ComboBox theme = Choice("Theme", ["System","Light","Dark"]);
    readonly Slider delay = new() { Header="Edge delay (ms)", Minimum=150, Maximum=1500, StepFrequency=50,Value=350 };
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
    record Prefs(int Home,int Theme,int Delay,Dictionary<string,int> Edges,string Address,int Provider,string Peer="",int Remote=1);

    static ComboBox Choice(string title, string[] items) => new() {Header=title,ItemsSource=items,SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    static TextBlock Label(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap};
    void Heading(string text, int size) {
        var label=Label(text);
        label.FontSize=size;
        label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        body.Children.Add(label);
    }
    public PanelView()
    {
        Root.Content=body;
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
        var layout=new Grid {ColumnSpacing=10,RowSpacing=10};
        for(int i=0;i<2;i++){layout.ColumnDefinitions.Add(new()); layout.RowDefinitions.Add(new(){Height=GridLength.Auto});}
        foreach(var edge in new[]{"Left","Right","Top","Bottom"}) {
            var c=Choice(edge,["Off","Channel 1","Channel 2","Channel 3"]);
            Grid.SetColumn(c,edges.Count%2); Grid.SetRow(c,edges.Count/2);
            layout.Children.Add(c); edges.Add(edge.ToLowerInvariant(),c);
        }
        body.Children.Add(layout);
        body.Children.Add(delay);
        body.Children.Add(enabled);
        body.Children.Add(repeat);
        body.Children.Add(Label("Use the middle of an edge on your primary screen. With rearming off, this works once."));
        AddLink();
        Heading("Appearance",21);
        body.Children.Add(theme);
        try {
            if(!Testing && File.Exists(path) && JsonSerializer.Deserialize<Prefs>(File.ReadAllText(path)) is {} p) {
                address.Text=p.Peer??""; remote.SelectedIndex=Math.Clamp(p.Remote,0,2);
                home.SelectedIndex=Math.Clamp(p.Home,0,2); theme.SelectedIndex=Math.Clamp(p.Theme,0,2);
                delay.Value=Math.Clamp(p.Delay,150,1500);ip.Text=p.Address??"";
                provider.SelectedIndex=Math.Clamp(p.Provider,0,5);
                foreach(var (e,c) in edges)c.SelectedIndex=Math.Clamp(p.Edges?.GetValueOrDefault(e)??0,0,3);
            }
        } catch {status.Text="Couldn’t load the preview settings.";}
        foreach(var c in edges.Values.Append(home).Append(provider)) c.SelectionChanged+=(_,_)=>Update();
        theme.SelectionChanged+=(_,_)=>Save();
        ip.TextChanged+=(_,_)=>Update();
        delay.ValueChanged+=(_,_)=>Update();
        enabled.Toggled+=(_,_)=>{if(!enabled.IsOn)parked=null;Update();};
        repeat.Toggled+=(_,_)=>{if(!repeat.IsOn)enabled.IsOn=false;};
        Update();
    }
    IProvider Backend() => provider.SelectedIndex switch {
        1=>new Logitech(engine,TransportType.Bolt),2=>new Logitech(engine,TransportType.Unifying),
        3=>new Huawei(),4=>new Tesmart(ip.Text),5=>new DisplayInput(),_=>new Logitech(engine,null)
    };
    void Save() {
        Root.RequestedTheme=(ElementTheme)theme.SelectedIndex;
        if(Testing)return;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,JsonSerializer.Serialize(new Prefs(home.SelectedIndex,theme.SelectedIndex,(int)delay.Value,
                edges.ToDictionary(k=>k.Key,v=>v.Value.SelectedIndex),ip.Text,provider.SelectedIndex,address.Text,remote.SelectedIndex)));
        } catch {status.Text="Couldn’t save your layout.";}
    }
    public void Stop() { detector?.Stop(); detector=null; }
    void Update() {
        Stop();
        if(closed)return;
        Save();
        RefreshLink();
        provider.IsEnabled=ip.IsEnabled=!busy;
        bool kvm=provider.SelectedIndex==4;
        ip.Visibility=kvm?Visibility.Visible:Visibility.Collapsed;
        for(int i=0;i<3;i++) {
            bool here=i==home.SelectedIndex && provider.SelectedIndex<4;
            channels[i].Content=provider.SelectedIndex==5 ? DisplayInput.Names[i] : here ? $"Channel {i+1}\nThis computer" : $"Channel {i+1}\nSwitch →";
            channels[i].IsEnabled=!busy && !here && provider.SelectedIndex!=3 && (!kvm || Tesmart.Valid(ip.Text));
        }
        var config=new AppConfig { MyChannel=home.SelectedIndex+1, TriggerEdge="", HoldDelayMs=(int)delay.Value };
        config.EdgeChannels=edges.ToDictionary(x=>x.Key,x=>x.Value.SelectedIndex==0?(int?)null:x.Value.SelectedIndex);
        enabled.IsEnabled=provider.SelectedIndex<3 && config.EdgeChannels.Values.Any(v=>v!=null) && !config.EdgeChannels.Values.Contains(config.MyChannel);
        repeat.IsEnabled=enabled.IsEnabled && !busy;
        if(!enabled.IsEnabled) enabled.IsOn=false;
        if(!enabled.IsOn || busy)return;
        config.SetMonitorConfig("0",true,config.EdgeChannels);
        var current=new EdgeDetector(config);
        if(parked is {} pos) current.NotifySwitchedOut(pos.Edge,pos.X,pos.Y);
        current.OnTriggerCallback=(edge,x,y,ratio,_,ch)=>Root.DispatcherQueue.TryEnqueue(async ()=>{
            if(current==detector && config.EdgeChannels.TryGetValue(edge,out var requested) && requested is int target) {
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
