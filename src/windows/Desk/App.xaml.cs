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
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if(!PanelView.Testing) {
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Lunifier3Preview.Show",out bool first);
            if(!first){wake.Set();wake.Dispose();Exit();return;}
        }

        window = new Window { Title = "Lunifier 3.0 RC12" };
        var area=Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(window.AppWindow.Id,Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        double scale=Math.Max(1,GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window))/96d);
        void SetMinimum(double dpiScale) {
            if(window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter) {
                presenter.PreferredMinimumWidth=(int)Math.Ceiling(380*dpiScale);
                presenter.PreferredMinimumHeight=(int)Math.Ceiling(340*dpiScale);
            }
        }
        SetMinimum(scale);
        int width=Math.Min((int)Math.Round(1000*scale),area.Width);
        int height=Math.Min((int)Math.Round(810*scale),area.Height);
        window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height));
        var view = new PanelView();
        window.Content = view.Root;
        view.Root.Loaded+=(_,_)=>{
            var root=view.Root.XamlRoot;
            SetMinimum(root.RasterizationScale);
            root.Changed+=(_,_)=>{
                if(scale==root.RasterizationScale)return;
                scale=root.RasterizationScale;
                SetMinimum(scale);
            };
        };
        view.Chrome(window);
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
                view.Show();
            }),null,Timeout.Infinite,false);
        }
    }
}

sealed partial class PanelView
{
    readonly TextBlock status = Label("Wake your mouse or keyboard, then check devices.");
    readonly ComboBox provider = Choice("Connection", ["Automatic · all Logitech devices", "Logi Bolt", "Unifying", "Bluetooth only","USB receivers only"]);
    readonly ComboBox home = Choice("This computer", ["Channel 1","Channel 2","Channel 3"]);
    readonly ComboBox theme = Choice("Theme", ["System","Light","Dark"]);
    readonly Slider delay = new() { Header="Edge delay (ms)", Minimum=50, Maximum=1500, StepFrequency=25,Value=350 };
    readonly TextBlock armHint=Label("");
    readonly ComboBox modifier=Choice("Hold at the edge",["No key required","Ctrl","Shift","Alt","Windows"]);
    readonly ComboBox thumb=Choice("Thumb button",["Off","1 ↔ 2","1 ↔ 3","2 ↔ 3","1 → 2 → 3 → 1"]);
    readonly TextBlock thumbHint=Label("");
    readonly ToggleSwitch follow=new(){Header="Follow Easy-Switch"};
    readonly ToggleSwitch enabled = new() { Header="Switch at the screen edge" };
    readonly ToggleSwitch repeat = new() { Header="Rearm after the pointer returns" };
    (string Edge, int X, int Y)? parked;
    readonly Dictionary<string,ComboBox> edges = new();
    readonly List<Button> channels = new();
    readonly HidppEngine engine = new();
    readonly DeviceScan scanDevices;
    EdgeDetector? detector;
    bool busy;
    public static bool Testing => Environment.GetCommandLineArgs().Contains("--smoke");
    public async Task Check() {
        if(!ValidPeer(Normalize(" 10-23-45-67-89-ab ")) || ValidPeer(Normalize("00-00-00-00-00-00")))throw new Exception("Address normalization");
        if(Environment.GetCommandLineArgs().Contains("--check-tray"))await Desktop.CheckTray();
        if(EdgeDetector.AllowsInput(0,0,true) || EdgeDetector.AllowsInput(1,3,false) ||
           !EdgeDetector.AllowsInput(0,3,false) || !EdgeDetector.AllowsInput(2,2,false)) throw new Exception("Edge guard");
        if(HidppEngine.BluetoothKey(1,"hid#a#first&0001#guid")!=HidppEngine.BluetoothKey(1,"hid#b#first&0002#guid") ||
           HidppEngine.BluetoothKey(1,"hid#a#first&0001#guid")==HidppEngine.BluetoothKey(1,"hid#a#second&0001#guid"))
            throw new Exception("Bluetooth instance grouping");
        int scans=0;
        var candidates=new LogitechDevice[] {
            new(){Path="receiver",Name="sleeping"},new(){Path="receiver",Name="awake",FeatureResolved=true},
            new(){Path="mouse",Name="other"} };
        var prepared=new DeviceScan(()=>{Interlocked.Increment(ref scans);return candidates;});
        await Task.WhenAll(prepared.Get(false),prepared.Get(false),prepared.Get(true));
        if(scans!=1)throw new Exception("Repeated edge scan");
        await prepared.Get(false);
        prepared.Invalidate();
        await prepared.Get(true);
        if(scans!=3)throw new Exception("Stale device scan");
        var other=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool awake=false;
        var replies=await Logitech.Dispatch(candidates,async device=>{
            if(device.Name=="awake") {await other.Task.WaitAsync(TimeSpan.FromSeconds(2));awake=true;}
            if(device.Name=="sleeping" && !awake)throw new Exception("Receiver ordering");
            if(device.Name=="other")other.SetResult(true);
            return device.Name;
        });
        if(!replies.SequenceEqual(candidates.Select(d=>d.Name)))throw new Exception("Device result order");
        // Exercise the same provider as the app, without opening a device.
        var mouse=new LogitechDevice{Path="test",Transport=TransportType.Bolt,DeviceIndex=1};
        var keyboard=new LogitechDevice{Path="test",Transport=TransportType.Bolt,DeviceIndex=2};
        var checking=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written=new List<byte>();
        bool available=true;
        var fake=new DeviceScan(()=>[mouse]) {
            Verify=async (d,ch,token)=>{
                if(ch==null) {
                    checking.TrySetResult();
                    await Task.Delay(Timeout.Infinite,token);
                }
                written.Add(d.DeviceIndex);
                return "Sent";
            },
            Probe=(d,known)=>Task.FromResult(available && known.SetEquals(new byte[]{1}) ? new[]{keyboard} : Array.Empty<LogitechDevice>())
        };
        var desk=new Logitech(fake,null);
        var background=desk.Discover();
        await checking.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await desk.Send(2).WaitAsync(TimeSpan.FromSeconds(3));
        try { await background; throw new Exception("Switch did not preempt refresh"); }
        catch(OperationCanceledException) { }
        if(!desk.AllSent || !written.SequenceEqual(new byte[]{1,2}))throw new Exception("Newly awake keyboard missed");
        int[][] cycles=[[0,0,0],[2,1,0],[3,0,1],[0,3,2],[2,3,1]];
        for(int choice=0;choice<cycles.Length;choice++)
            for(int here=1;here<=3;here++)
                if(HidppEngine.NextChannel(choice,here)!=cycles[choice][here-1])throw new Exception("Thumb button cycle");
        var keyReport=new byte[20];keyReport[0]=17;keyReport[2]=9;keyReport[5]=2;
        if(HidppEngine.HostEvent(keyReport,9,10,7)!=3)throw new Exception("Announcement");
        keyReport[2]=10;keyReport[3]=32;keyReport[5]=210;keyReport[6]=1;
        if(HidppEngine.HostEvent(keyReport,9,10,7)!=2 || HidppEngine.HostEvent(keyReport,9,10,1)!=0)throw new Exception("Key press");
        keyReport[6]=0;
        if(HidppEngine.HostEvent(keyReport,9,10,7)!=0)throw new Exception("Key release");
        written.Clear();
        var relay=new Logitech(new DeviceScan(()=>[keyboard,mouse]){
            Verify=(d,ch,token)=>{written.Add(d.DeviceIndex);return Task.FromResult("Sent");},
            Probe=(d,known)=>Task.FromResult(known.Contains(2)?Array.Empty<LogitechDevice>():new[]{keyboard})
        },null);
        await relay.Send(HidppEngine.NextChannel(1,1));
        if(!written.Order().SequenceEqual(new byte[]{1,2}))throw new Exception("Thumb switch missed a device");
        written.Clear();
        await relay.Follow(2,"test",2);
        if(!written.SequenceEqual(new byte[]{1}))throw new Exception("Re-sent to source");
        written.Clear();
        int retries=0;
        var late=new Logitech(new DeviceScan(()=>[keyboard,mouse]){
            Verify=(d,ch,token)=>{
                if(d==keyboard && retries++==0)return Task.FromResult("No response");
                written.Add(d.DeviceIndex);
                return Task.FromResult("Sent");
            },
            Probe=(d,known)=>Task.FromResult(known.SetEquals(new byte[]{1})?new[]{keyboard}:Array.Empty<LogitechDevice>())
        },null);
        await late.Send(2);
        if(!late.AllSent || !written.SequenceEqual(new byte[]{1,2}))throw new Exception("Retry skipped or resent a device");
        written.Clear();
        var onlySource=new Logitech(new DeviceScan(()=>[keyboard]){
            Verify=(d,ch,token)=>{written.Add(d.DeviceIndex);return Task.FromResult("Sent");},
            Probe=(d,known)=>Task.FromResult(known.SetEquals(new byte[]{2})?new[]{mouse}:Array.Empty<LogitechDevice>())
        },null);
        await onlySource.Follow(2,"test",2);
        if(!written.SequenceEqual(new byte[]{1}))throw new Exception("Skipped source receiver");
        available=false;
        if(!(await desk.Send(3)).Contains("No response") || desk.AllSent)throw new Exception("Missing keyboard reported as sent");
        if(Desktop.RequiresPause(0x2e0,0) || !Desktop.RequiresPause(0x7e,0) || !Desktop.RequiresPause(0x2b1,7))
            throw new Exception("DPI or session handling");
        const string pairedMac="10:23:45:67:89:AB";
        var beacon=Convert.FromHexString("4c554e338205010203043f336fa5adc3");
        if(!MatchesBeacon(beacon,pairedMac) || MatchesBeacon(beacon,"10:23:45:67:89:AA") ||
           !MatchesBeacon(Beacon(pairedMac,2,5),pairedMac) || MatchesBeacon(Beacon(pairedMac,0,5),pairedMac))
            throw new Exception("Discovery packet");
        if(!repeat.IsOn || !confirm.IsOn)throw new Exception("New defaults");
        names[1].Text="Office";
        if(!tiles[1].label.Text.Contains("Office"))throw new Exception("Channel label");
        ShowResults("Test mouse · Bluetooth · Ready\nTest keyboard · Bolt · Ready");
        if(deviceRows.Children.Count!=2)throw new Exception("Device list");
        var info=new byte[20];info[0]=17;info[1]=3;info[2]=9;info[3]=12;info[4]=3;
        if(HidppEngine.ReadChannel(info,20,3,9)!=1 || HidppEngine.ReadChannel(info,20,1,9)!=null ||
           HidppEngine.ReadChannel(info,19,3,9)!=null || HidppEngine.ReadChannel(info,20,3,8)!=null)
            throw new Exception("Channel reply routing");
        info[5]=3;
        if(HidppEngine.ReadChannel(info,20,3,9)!=null)throw new Exception("Invalid host index");
        ShowResults("Keyboard · Unifying · slot 1 · Channel 1 · Ready\nMouse · Unifying · slot 3 · Channel 1 · Ready\nSleeping · Unifying · slot 2 · No response");
        if(deviceRows.Children.Count!=2 || deviceRows.Children.Cast<Grid>().Any(row=>
            row.Children.Last() is not Border {Child:TextBlock {Text:"Channel 1"}}) || status.Text!="Ready")throw new Exception("Receiver slots are not channels");
        ShowResults("Mouse · Unifying · slot 3 · Ready");
        if(((Grid)deviceRows.Children[0]).Children.Count!=2)throw new Exception("Unknown channel guessed");
        deviceRows.Children.Clear();
        status.Text="Wake your mouse or keyboard, then check devices.";
        names[1].Text="";
        var testScreen=new MonitorInfo{Left=-1920,Top=100,Width=1920,Height=1080,Right=0,Bottom=1180};
        if(Bounds(testScreen,"right",55,6)!=(-6,343,6,594) || Bounds(testScreen,"bottom",55,6)!=(-1488,1174,1056,6))
            throw new Exception("Centered edge geometry");
        span.Value=40;
        if(!SampleArea || !previewButton.IsEnabled || enabled.IsEnabled ||
           segments.Values.Any(s=>s.Visibility!=Visibility.Visible) ||
           Snapshot().GetMonitorConfig("0").Edges.Values.Any(c=>c.HasValue))
            throw new Exception("Unassigned edges must be preview-only");
        if(Environment.GetCommandLineArgs().Contains("--check-overlay")){
            ShowPreview(true);
            if(bars.Count!=8)throw new Exception("Missing four-edge sample");
            CheckStripColor();
            theme.SelectedIndex=Root.ActualTheme==ElementTheme.Dark?1:2;
            await Task.Delay(150);
            CheckStripColor();
            theme.SelectedIndex=0;
            ClearPreview();
        }
        firstSide.SelectedIndex=1;
        firstTarget.SelectedIndex=1;
        AssignFirst();
        if(enabled.IsOn || edges["right"].SelectedIndex!=2)throw new Exception("First edge setup");
        Select(0);
        if(SampleArea || segments.Values.Count(s=>s.Visibility==Visibility.Visible)!=1)
            throw new Exception("Assigned edge must replace the sample");
        edges["top"].SelectedIndex=3;
        foreach(int pct in new[]{10,100,55}){
            span.Value=pct;
            if(Math.Abs(segments["right"].Height-zone.Height*pct/100)>0.01 || Math.Abs(segments["top"].Width-zone.Width*pct/100)>0.01 ||
                segments.Values.Count(s=>s.Visibility==Visibility.Visible)!=2)throw new Exception($"Edge preview {pct} {zone.Width} {segments["top"].Width} {segments["right"].Height} {segments.Values.Count(s=>s.Visibility==Visibility.Visible)}");
        }
        useDisplay.IsOn=false;
        if(segments.Values.Any(s=>s.Visibility==Visibility.Visible))throw new Exception("Disabled display preview");
        useDisplay.IsOn=true;
        if(Environment.GetCommandLineArgs().Contains("--check-overlay")){
            ShowPreview(true);
            if(bars.Count!=4)throw new Exception("Missing edge strips");
            var original=bars.ToArray();
            span.Value=100;
            ShowPreview(true);
            if(!bars.SequenceEqual(original))throw new Exception("Recreated preview windows");
            for(int wait=0;wait<35 && bars.Count>0;wait++)await Task.Delay(100);
            if(bars.Count!=0)throw new Exception("Preview remained visible");
            span.Value=55;
        }
        edges["right"].SelectedIndex=edges["top"].SelectedIndex=0;
        span.Value=40;
        if(Environment.GetCommandLineArgs().Contains("--capture")){
            edges["right"].SelectedIndex=2;
            enabled.IsOn=true;
            ShowResults("Logitech MX Keys Keyboard · Unifying · slot 1 · Channel 1 · Ready\nM720 Triathlon Mouse · Unifying · slot 3 · Channel 1 · Ready");
        }
        await CheckLayout();
        enabled.IsOn=false;
        edges["right"].SelectedIndex=0;
        deviceRows.Children.Clear();
        if(ValidPeer("00:00:00:00:00:00") || ValidPeer("bad") || !ValidPeer("10:23:45:67:89:AB")) throw new Exception();
        if(Entry("left")!="right" || Entry("manual")!=null || SafeText(new string('a',4097))!=null) throw new Exception();
        for(int i=0;i<provider.Items.Count;i++) {
            provider.SelectedIndex=i;
            var saved=new Prefs(0,0,350,new(),ProviderId(provider.SelectedIndex));
            var prefs=JsonSerializer.Deserialize<Prefs>(JsonSerializer.Serialize(saved))!;
            if(SavedProvider(prefs.Provider)!=i)throw new Exception("Connection changed on reload");
        }
        provider.SelectedIndex=0;
        var imported=new AppConfig { MyChannel=2,HoldDelayMs=225,KnockEnabled=true,BorderActiveZonePct=80 };
        imported.SetMonitorConfig("0",true,new() {["right"]=3});
        imported.SetMonitorConfig("1",false,new() {["left"]=1});
        Restore(imported,true);Update();
        if(!knock.IsOn || span.Value!=80 || delay.Value!=225 || edges["right"].SelectedIndex!=3 ||
            maps["1"].Enabled || !enabled.IsEnabled || copy.IsOn)throw new Exception("Layout import");
        var actualKeys=outputKeys;
        outputKeys=["primary"];
        KeepUnmatched();
        RememberDisplays();
        outputKeys=["primary","secondary"];
        MatchDisplays();
        if(!unmatched.ContainsKey("1") || maps["1"].Enabled)throw new Exception("Lost undocked layout");
        ApplyUnmatched("1",1);
        if(maps["1"].Edges["left"]!=1 || unmatched.Count!=0 || enabled.IsOn)throw new Exception("Restore imported display");
        edges["top"].SelectedIndex=2;
        if(!enabled.IsEnabled || clearLocal.Visibility!=Visibility.Visible)throw new Exception("Valid edge blocked");
        ClearLocal();
        if(edges["top"].SelectedIndex!=0 || edges["right"].SelectedIndex!=3)throw new Exception("Conflict clearing");
        outputKeys=["primary","secondary"];
        RememberDisplays();
        outputKeys=["secondary","primary"];
        MatchDisplays();
        if(useDisplay.IsOn || maps["1"].Edges["right"]!=3)throw new Exception("Display reorder");
        outputKeys=["primary","secondary"];
        MatchDisplays();
        outputKeys=actualKeys;
        enabled.IsOn=true;
        await Run(()=>Task.FromResult("Mouse · Bluetooth · Ready"));
        if(!enabled.IsOn)throw new Exception("Scan disabled edges");
        var partialSwitch=new TestSwitch();
        for(int i=0;i<2;i++){
            parked=("right",1919,540);
            await SendSwitch(partialSwitch,3,"right",0.5);
            if(!enabled.IsOn || parked==null || deviceRows.Children.Count!=2 || partialSwitch.Count!=i+1)
                throw new Exception("A sleeping receiver slot disabled repeated edge switching");
        }
        repeat.IsOn=false;
        enabled.IsOn=true;
        await SendSwitch(partialSwitch,3,"right",0.5);
        if(enabled.IsOn || parked!=null)throw new Exception("One-shot switching stayed armed");
        repeat.IsOn=true;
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
        }
        if(SavedProvider(6)!=3 || SavedProvider(7)!=4 || SavedProvider(3)!=0 || SavedProvider(4)!=0 || SavedProvider(5)!=0)
            throw new Exception("Connection migration");
        provider.SelectedIndex=4;
        if(!IsLogitech || channels[home.SelectedIndex].IsEnabled || peer!=null)throw new Exception("Offline mode");
    }
    static readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Lunifier3","desk.json");
    static readonly string legacyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Lunifier","config.json");
    bool protectSettings;

    static AppConfig ReadLegacy(string file, out int appearance) {
        using var doc=JsonDocument.Parse(File.ReadAllText(file),new JsonDocumentOptions {
            AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip });
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("my_channel",out _) &&
            !root.TryGetProperty("monitor_configs",out _) && !root.TryGetProperty("edge_channels",out _) &&
            !root.TryGetProperty("trigger_edge",out _)) throw new InvalidDataException();
        var cfg=root.Deserialize<AppConfig>() ?? throw new InvalidDataException();
        // AppConfig defaults include a right edge. Never invent one for an incomplete file.
        if(!root.TryGetProperty("edge_channels",out _)) {
            cfg.EdgeChannels.Clear();
            if(root.TryGetProperty("trigger_edge",out _) && cfg.TriggerEdge is "left" or "right" or "top" or "bottom")
                cfg.EdgeChannels[cfg.TriggerEdge]=cfg.TargetChannel;
        }
        appearance=root.TryGetProperty("theme",out var theme) ? theme.ToString().ToLowerInvariant() switch {
            "dark"=>2, "light"=>1, _=>0 } : 0;
        return cfg;
    }

    static Prefs? ReadSettings(string current,string legacy,out bool migrated) {
        migrated=false;
        try {
            return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(current)) ?? throw new InvalidDataException();
        } catch(IOException ex) when(ex is FileNotFoundException or DirectoryNotFoundException) {
            if(!File.Exists(legacy))return null;
        }
        migrated=true;
        var cfg=ReadLegacy(legacy,out var appearance);
        var peerAddress=Normalize(cfg.BtPeerAddress??"");
        int mode=cfg.ConnectionSupport?.ToLowerInvariant() switch {"bluetooth"=>6,"unifying"=>7,_=>0};
        return new Prefs(Math.Clamp(cfg.MyChannel,1,3)-1,appearance,cfg.HoldDelayMs,new(),mode,
            ValidPeer(peerAddress)?peerAddress:"",Math.Clamp(cfg.TargetChannel,1,3)-1,cfg);
    }
    record Prefs(int Home,int Theme,int Delay,Dictionary<string,int> Edges,int Provider,string Peer="",int Remote=1,AppConfig? Layout=null,bool Resume=false,bool Repeat=true,bool Confirm=true,bool Shortcuts=false,string[]? Names=null,Dictionary<string,MonitorEdgeConfig>? Outputs=null,bool Listen=false,Dictionary<string,MonitorEdgeConfig>? Unmatched=null,int Modifier=0,bool Follow=false,int Thumb=0);

    static readonly DataTemplate choiceText=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        """<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding}" TextWrapping="Wrap"/></DataTemplate>""");
    static ComboBox Choice(string title, string[] items) => new() {MinWidth=0,Header=Label(title),ItemTemplate=choiceText,ItemsSource=items,SelectedIndex=0,MaxWidth=double.PositiveInfinity,HorizontalAlignment=HorizontalAlignment.Stretch};
    static TextBlock Label(string text) => new() {Text=text,TextWrapping=TextWrapping.Wrap};
    public PanelView()
    {
        scanDevices=new DeviceScan(()=>engine.ScanDevices(forceRescan:true).ToArray());
        BuildShell();
        repeat.IsOn=true;
        Tab("Dashboard","\uE80F");
        Card("Edge switching","\uE7F4");
        var switching=new Grid{ColumnSpacing=8};
        switching.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        switching.ColumnDefinitions.Add(new());
        enabled.Header=null;
        enabled.OnContent="Active";
        enabled.OffContent="Off";
        enabled.MinWidth=0;
        enabled.HorizontalAlignment=HorizontalAlignment.Right;
        AutomationProperties.SetName(enabled,"Edge switching");
        Grid.SetColumn(enabled,0);
        switching.Children.Add(enabled);
        var configure=new Button{Content="Screen edges  ›",MinWidth=0};
        configure.Click+=(_,_)=>Select(1);
        Grid.SetColumn(configure,1);
        configure.HorizontalAlignment=HorizontalAlignment.Right;
        switching.Children.Add(configure);
        body.Children.Add(switching);
        body.Children.Add(armHint);
        clearLocal=ActionButton("Clear edges pointing here",ClearLocal);
        body.Children.Add(clearLocal);
        AddSetup();
        Card("Easy-Switch","\uE8C8");
        body.Children.Add(home);
        for(int i=1;i<=3;i++)AddChannel(i);
        body.Children.Add(channelGrid);
        body.Children.Add(Details("Rename channels",names));

        Card("Devices","\uE772");
        connectionOptions=Details("Connection · Automatic",provider,Label("Automatic switches all responding Logitech devices. Use the same channel numbers on each device."));
        body.Children.Add(connectionOptions);
        body.Children.Add(follow);
        body.Children.Add(Label("Use a supported device’s channel key to switch the others. Match channel numbers on each computer."));
        scan.Click+=async (_,_)=>{keepResult=false;await Run(()=>Backend().Discover());};
        provider.SelectionChanged+=(_,_)=>{ keepResult=false; deviceRows.Children.Clear(); QueueRefresh(); };
        body.Children.Add(scan);
        body.Children.Add(status);
        body.Children.Add(deviceRows);
        AutomationProperties.SetLiveSetting(status,Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        status.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>tip.Text=activeTab==0?string.Empty:status.Text);
        Tab("Screen edges","\uE7F4");
        Card("Display layout","\uE81E");
        SetupAdvanced();
        foreach(var edge in new[]{"Left","Right","Top","Bottom"}) {
            var c=Choice(edge,["Off","Channel 1","Channel 2","Channel 3"]);
            layout.Children.Add(c); edges.Add(edge.ToLowerInvariant(),c);
        }
        Card("Active area","\uE7F4");
        AddEdgeMap();
        body.Children.Add(layout);
        AddZonePreview();
        body.Children.Add(modifier);
        body.Children.Add(Label("Hold the key before reaching the edge. Dragging never switches channels."));
        body.Children.Add(repeat);
        body.Children.Add(Label("Turn off rearming to switch only once."));
        Card("Timing","\uE916");
        AddRange(delay,"Edge delay"," ms");
        var timing=body;
        body=new StackPanel{Spacing=10};
        AddRange(cooldown,"Cooldown"," ms");
        body.Children.Add(knock);
        AddRange(knockTime,"Second touch within"," ms");
        timing.Children.Add(Details("Advanced timing",body));
        if(!NoSync)AddLink();
        Tab("Settings","\uE713");
        Card("Appearance and shortcuts","\uE790");
        var shortcutsPanel=body;
        body.Children.Add(theme);
        body.Children.Add(confirm);
        body.Children.Add(hotkeys);
        body.Children.Add(thumb);
        body.Children.Add(thumbHint);
        Diagnostics();
        body=shortcutsPanel;
        Select(0);
        Resize();
        Paint();
        bool migrated=false;
        try {
            if(!Testing && ReadSettings(path,legacyPath,out migrated) is {} p) {
                address.Text=p.Peer??""; remote.SelectedIndex=Math.Clamp(p.Remote,0,2);
                home.SelectedIndex=Math.Clamp(p.Home,0,2); theme.SelectedIndex=Math.Clamp(p.Theme,0,2);
                delay.Value=Math.Clamp(p.Delay,50,1500);
                provider.SelectedIndex=SavedProvider(p.Provider);
                modifier.SelectedIndex=Math.Clamp(p.Modifier,0,4);
                thumb.SelectedIndex=p.Thumb is >=1 and <=4 && p.Provider==ProviderId(provider.SelectedIndex)?p.Thumb:0;
                follow.IsOn=p.Follow && p.Provider==ProviderId(provider.SelectedIndex);
                foreach(var (e,c) in edges)c.SelectedIndex=Math.Clamp(p.Edges?.GetValueOrDefault(e)??0,0,3);
                if(p.Layout!=null)Restore(p.Layout,false);
                resume.IsOn=p.Resume && p.Provider==ProviderId(provider.SelectedIndex);
                listen.IsOn=p.Listen;
                repeat.IsOn=p.Repeat;
                confirm.IsOn=p.Confirm;
                hotkeys.IsOn=p.Shortcuts;
                for(int i=0;i<3;i++)names[i].Text=p.Names?.ElementAtOrDefault(i)??"";
                if(p.Unmatched!=null)unmatched=p.Unmatched;
                if(p.Outputs is not {Count:>0})KeepUnmatched();
                if(p.Outputs!=null) {
                    outputs=p.Outputs;
                    MatchDisplays();
                }
                if(migrated)status.Text="Imported your 2.x settings. Check your displays before enabling screen edges.";
            }
        } catch {
            protectSettings=!migrated;
            status.Text=migrated ? "Couldn’t import 2.x settings. You can retry in Settings."
                : "Couldn’t read your settings. Saving is paused to protect the original file.";
        }
        Rename();
        foreach(var name in names)name.RegisterPropertyChangedCallback(TextBox.TextProperty,(_,_)=>{Rename(); Save();});
        confirm.Toggled+=(_,_)=>Save();
        foreach(var c in edges.Values.Append(home).Append(provider)) c.SelectionChanged+=(_,_)=>Update();
        modifier.SelectionChanged+=(_,_)=>Update();
        thumb.SelectionChanged+=(_,_)=>Update();
        follow.Toggled+=(_,_)=>Update();
        theme.SelectionChanged+=(_,_)=>Save();
        delay.ValueChanged+=(_,_)=>Update();
        enabled.Toggled+=(_,_)=>{if(!enabled.IsOn)parked=null;Update();};
        repeat.Toggled+=(_,_)=>{if(!repeat.IsOn)enabled.IsOn=false;Update();};
        Listen();
        Update();
    }
    // Persist the original IDs so older settings cannot change receiver filters.
    static int ProviderId(int index)=>index>=3 ? index+3 : index;
    static int SavedProvider(int value)=>value switch { 6=>3,7=>4,>=0 and <=2=>value,_=>0 };
    bool IsLogitech=>provider.SelectedIndex is >=0 and <=4;
    static bool NoSync=>Environment.GetEnvironmentVariable("LUNIFIER_NO_BTSYNC")=="1" || Environment.GetCommandLineArgs().Any(a=>a.ToLowerInvariant() is "--no-btsync" or "-nobtsync" or "/nobtsync") || File.Exists(Path.Combine(AppContext.BaseDirectory,"no-btsync"));
    IProvider Backend() => provider.SelectedIndex switch {
        3=>new Logitech(scanDevices,TransportType.Bluetooth),4=>new Logitech(scanDevices,TransportType.Unifying,true),
        1=>new Logitech(scanDevices,TransportType.Bolt),2=>new Logitech(scanDevices,TransportType.Unifying),
        _=>new Logitech(scanDevices,null)
    };
    void Save() {
        if(loading)return;
        Root.RequestedTheme=(ElementTheme)theme.SelectedIndex;
        if(Testing || protectSettings)return;
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp,JsonSerializer.Serialize(new Prefs(home.SelectedIndex,theme.SelectedIndex,(int)delay.Value,
                edges.ToDictionary(k=>k.Key,v=>v.Value.SelectedIndex),ProviderId(provider.SelectedIndex),address.Text,remote.SelectedIndex,Snapshot(),resume.IsOn,repeat.IsOn,confirm.IsOn,hotkeys.IsOn,names.Select(n=>n.Text).ToArray(),RememberDisplays(),listen.IsOn,unmatched,modifier.SelectedIndex,follow.IsOn,thumb.SelectedIndex)));
            File.Move(temp,path,true);
        } catch {status.Text="Couldn’t save your layout.";}
        finally {try {File.Delete(temp);} catch(IOException) {} catch(UnauthorizedAccessException) {}}
    }
    public void Stop() { detector?.Stop(); detector=null; }
    void Update() {
        if(loading || closed)return;
        Stop();
        Capture();
        DrawZone();
        knockTime.IsEnabled=knock.IsOn;
        AppLogger.SetLogLevel(level.SelectedIndex switch {1=>"debug",2=>"none",_=>"normal"});
        Save();
        RefreshLink();
        UpdateFollow();
        connectionOptions.Header=provider.SelectedIndex==0?"Connection · Automatic":$"Connection · {provider.SelectedItem}";
        provider.IsEnabled=!busy;
        for(int i=0;i<3;i++) {
            bool here=i==home.SelectedIndex && IsLogitech;
            channels[i].IsEnabled=!busy && !here;
        }
        var config=Snapshot();
        var active=monitors.Select(m=>config.GetMonitorConfig(m.Id)).Where(m=>m.Enabled)
            .SelectMany(m=>m.Edges.Values).Where(v=>v.HasValue).ToArray();
        bool conflict=active.Contains(config.MyChannel);
        armHint.Text=conflict?"Edges pointing here are inactive. Other assignments still work.":"Assign a channel to an edge to get started.";
        enabled.IsEnabled=IsLogitech && active.Any(c=>c!=config.MyChannel);
        clearLocal.Visibility=conflict ? Visibility.Visible : Visibility.Collapsed;
        armHint.Visibility=enabled.IsEnabled && !conflict?Visibility.Collapsed:Visibility.Visible;
        setup.Visibility=IsLogitech && !protectSettings && useDisplay.IsOn && monitors.Count>0 &&
            !maps.Values.Any(m=>m.Edges.Values.Any(v=>v.HasValue))?Visibility.Visible:Visibility.Collapsed;
        if(firstTarget.SelectedIndex==home.SelectedIndex)firstTarget.SelectedIndex=home.SelectedIndex==0?1:0;
        setup.Header=monitors.Count>1?$"First edge · {display.SelectedItem}":"Set up your first edge";
        desktop?.SetActive(enabled.IsOn && enabled.IsEnabled);
        repeat.IsEnabled=enabled.IsEnabled && !busy;
        if(!enabled.IsEnabled) enabled.IsOn=false;
        PaintChannels();
        scan.IsEnabled=!busy;
        if(!enabled.IsOn || busy || prompt || Testing)return;

        config.MonitorConfigs=maps.ToDictionary(pair=>pair.Key,pair=>new MonitorEdgeConfig {
            Enabled=pair.Value.Enabled, Edges=pair.Value.Edges.ToDictionary(e=>e.Key,e=>e.Value==config.MyChannel ? null : e.Value)
        });
        var current=new EdgeDetector(config){Modifier=modifier.SelectedIndex};
        if(Backend() is Logitech logitech) {
            current.PrepareSwitch=()=>{ _=logitech.Prepare(); };
            if(parked==null) _=logitech.Prepare();
        }
        if(parked is {} pos) current.NotifySwitchedOut(pos.Edge,pos.X,pos.Y);
        current.OnTriggerCallback=(edge,x,y,ratio,mid,ch)=>Root.DispatcherQueue.TryEnqueue(async ()=>{
            if(current==detector && current.InputAllowed() && config.GetMonitorConfig(mid).Edges.TryGetValue(edge,out var requested) && requested is int target && target is >=1 and <=3) {
                if(repeat.IsOn) parked=(edge,x,y);
                await Switch(target,false,edge,ratio);
            }
        });
        detector=current;
        detector.Start();
    }
    async Task Run(Func<Task<string>> operation,bool switching=false) {
        if(busy || closed)return;
        refreshGeneration++;
        busy=true;
        try {
            var work=operation();
            Update(); status.Text="Working…";
            ShowResults(await work,switching);
        }
        catch(Exception ex){status.Text="Couldn’t complete the request. "+ex.Message;}
        finally {busy=false;Update();}
    }
    async Task Switch(int channel,bool manual,string edge="manual",double ratio=0.5) {
        if(prompt || closed || !channels[channel-1].IsEnabled)return;
        if(busy || Testing)return;
        var backend=Backend();
        if(manual && confirm.IsOn) {
            var ask=new ContentDialog { XamlRoot=Root.XamlRoot,Title=$"Switch to {ChannelName(channel-1)}?",
                Content="Use the physical channel button to return if needed.",PrimaryButtonText="Switch",CloseButtonText="Cancel",RequestedTheme=Root.RequestedTheme };
            prompt=true; Stop(); PaintChannels();
            try { if(await ask.ShowAsync()!=ContentDialogResult.Primary)return; }
            finally {prompt=false;Update();}
            if(closed || busy || !channels[channel-1].IsEnabled)return;
        }
        await SendSwitch(backend,channel,edge,ratio);
    }
    sealed class TestSwitch : IProvider {
        public int Count {get;private set;}
        public Task<string> Discover()=>throw new NotSupportedException();
        public Task<string> Send(int channel){
            Count++;
            return Task.FromResult("Keyboard · Sent\nSleeping mouse · No response\nMouse · Sent");
        }
    }
    async Task SendSwitch(IProvider backend,int channel,string edge,double ratio) {
        quietUntil=Environment.TickCount64+1200;
        if(!repeat.IsOn)enabled.IsOn=false;
        var link=peer;
        keepResult=true;
        bool sharing=share;
        bool position=align.IsOn && edge!="manual";
        await Run(async ()=>{
            var result=await backend.Send(channel);
            // A sleeping receiver slot can prevent confirmation. Only sync needs every device.
            bool success=backend is Logitech {AllSent:true};
            if((sharing || position) && !closed && link!=null && link==peer && success &&
                remote.SelectedIndex+1==channel && link.IsConnected)
                _ = Task.Run(()=>{
                    try {
                        if(link==peer)link.ConfirmSwitch(channel,position ? edge : "manual",position ? ratio : 0.5,()=>sharing ? ReadText(link) : null);
                    } catch { /* Optional sync never changes the local result. */ }
                });
            return result;
        },switching:true);
    }
}
