using Lunifier.Windows.Config;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Lunifier.Windows.Core;
using System.Text.RegularExpressions;

namespace Desk;

sealed partial class PanelView {
    bool prompt, closed;
    Desktop? desktop;
    volatile BluetoothPeer? peer;
    EdgeDetector? tracker;
    volatile bool share;
    readonly TextBox address = new() { Header="Other computer’s Bluetooth address", PlaceholderText="10:23:45:67:89:AB", MaxLength=17 };
    readonly ComboBox remote = Choice("Other computer",["Channel 1","Channel 2","Channel 3"]);
    readonly ToggleSwitch linkToggle = new() { Header="Sync pointer or text" };
    readonly ToggleSwitch listen=new(){Header="Other computer is a Mac"};
    readonly ToggleSwitch copy = new() { Header="Share plain text after switching" };
    readonly TextBlock connection = Label("");
    static string Normalize(string mac)=>mac.Trim().Replace('-',':').ToUpperInvariant();
    static bool ValidPeer(string mac) => Regex.IsMatch(mac,@"\A(?:[0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}\z")
        && BluetoothEndPoint.ParseMac(mac) is > 0 and < 0xffffffffffff;
    static string? Entry(string edge) => edge switch {
        "left"=>"right", "right"=>"left","top"=>"bottom","bottom"=>"top",_=>null
    };
    static string? SafeText(string? value) => value is { Length: >0 and <=4096 } && !value.Contains('\0') ? value : null;
    string? ReadText(BluetoothPeer source) => share && source==peer ? SafeText(ClipboardHelper.GetText()) : null;

    public void Attach(Window window) {
        desktop=new Desktop(window,async channel=>{
            if(channel==0){if(enabled.IsEnabled && !busy)enabled.IsOn=!enabled.IsOn;}
            else await Switch(channel,true);
        },()=>enabled.IsOn,RefreshDisplays,ChannelName);
        desktop.Home=()=>home.SelectedIndex;
        desktop.CanToggle=()=>enabled.IsEnabled && !busy;
        desktop.SessionBlocked=(session,blocked)=>{if(session)sessionBlocked=blocked;else suspended=blocked;UpdateFollow();};
        desktop.DevicesChanged=()=>{scanDevices.Invalidate();Root.DispatcherQueue.TryEnqueue(QueueRefresh);};
        window.Activated+=(_,_)=>QueueRefresh();
        foreground=()=>window.AppWindow.IsVisible && window.AppWindow.Presenter is not
            Microsoft.UI.Windowing.OverlappedPresenter{State:Microsoft.UI.Windowing.OverlappedPresenterState.Minimized};
        refreshTimer.Tick+=async (_,_)=>await RefreshDevices();
        QueueRefresh();
        hotkeys.Toggled+=(_,_)=>{
            if(!desktop.Shortcuts(hotkeys.IsOn)) {
                hotkeys.IsOn=false;
                status.Text="Shortcut unavailable. Another app may already use it.";
            }
        };
        hotkeys.Toggled+=(_,_)=>Save();
        if(hotkeys.IsOn && !desktop.Shortcuts(true)){
            hotkeys.IsOn=false;
            status.Text="Shortcut unavailable. Another app may already use it.";
        }
        if(desktop.Available)body.Children.Add(Label("Closing the window keeps Lunifier in the system tray."));
        body.Children.Add(ActionButton("Quit Lunifier",desktop.Quit));
    }

    readonly DispatcherTimer refreshTimer=new();
    Func<bool> foreground=()=>false;
    int refreshGeneration;
    bool refreshing, keepResult;
    void QueueRefresh(){
        if(closed || Testing || desktop==null)return;
        refreshGeneration++;
        refreshTimer.Stop();
        refreshTimer.Interval=TimeSpan.FromMilliseconds(750);
        refreshTimer.Start();
    }
    async Task RefreshDevices(){
        refreshTimer.Interval=TimeSpan.FromSeconds(12);
        if(closed || refreshing || busy || prompt || activeTab!=0 || !foreground() || Backend() is not Logitech backend)return;
        refreshing=true;
        int generation=refreshGeneration;
        try{
            var results=await backend.Discover();
            if(generation!=refreshGeneration || closed || busy || prompt || activeTab!=0 || !foreground())return;
            var previous=status.Text;
            ShowResults(results);
            if(keepResult || previous.StartsWith("Imported") || previous.StartsWith("Couldn’t") || protectSettings)status.Text=previous;
        }catch(Exception ex){AppLogger.LogDebug("Devices",ex.Message);}
        finally{refreshing=false;}
    }

    void AddLink() {
        Tab("Bluetooth sync","\uE702");
        Card("Optional sync","\uE895");
        body.Children.Add(Label("Pair both computers in Bluetooth settings, then choose Find computers on both. Only paired computers running a search appear here."));
        find.Click+=(_,_)=>FindPeers();
        body.Children.Add(find);
        body.Children.Add(discovery);
        body.Children.Add(nearby);
        remote.SelectedIndex=1;
        body.Children.Add(remote);
        localAddress.IsTextSelectionEnabled=true;
        body.Children.Add(localAddress);
        var manual=new StackPanel{Spacing=10};
        manual.Children.Add(address);
        manual.Children.Add(port);
        manual.Children.Add(listen);
        manual.Children.Add(Label("A Mac always starts the connection. For other computers, Lunifier chooses automatically."));
        body.Children.Add(new Expander{Header="Manual setup",Content=manual,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch});
        listen.Toggled+=(_,_)=>Save();
        Card("Sharing","\uE8C8");
        body.Children.Add(linkToggle);
        body.Children.Add(align);
        body.Children.Add(connection);
        body.Children.Add(copy);
        body.Children.Add(Label("Text sharing can include passwords. Only use it with a trusted computer. Text sharing turns off when you disconnect."));
        address.TextChanged+=(_,_)=>Update();
        remote.SelectionChanged+=(_,_)=>Update();
        linkToggle.Toggled+=(_,_)=>Update();
        copy.Toggled+=(_,_)=>share=copy.IsOn;
    }

    async void RefreshAddress(){
        var mac=await LocalAddress();
        if(!closed)localAddress.Text=ValidPeer(mac)?"This computer · "+mac:"Bluetooth address unavailable";
    }
    void Disconnect() {
        var old=peer;
        peer=null;
        share=false;
        copy.IsOn=false;
        tracker?.Stop();
        tracker=null;
        old?.Stop();
    }
    public void Show() => desktop?.Show();
    public void Close() {
        closed=true;
        systemColors.ColorValuesChanged-=SystemColorsChanged;
        keyCancel?.Cancel();
        try {keyWorker.Wait(450);} catch(AggregateException) {}
        refreshTimer.Stop();
        StopSearch();
        ClearPreview();
        AppLogger.LogReceived-=Log;
        Stop();
        Disconnect();
        desktop?.Dispose();
    }
    void RefreshLink() {
        bool valid=!NoSync && IsLogitech && ValidPeer(Normalize(address.Text)) && home.SelectedIndex!=remote.SelectedIndex;
        linkToggle.IsEnabled=valid && !Testing;
        if(!valid)linkToggle.IsOn=false;
        bool active=linkToggle.IsOn && linkToggle.IsEnabled;
        if(active)StopSearch();
        nearby.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        find.IsEnabled=address.IsEnabled=remote.IsEnabled=home.IsEnabled=!active;
        listen.IsEnabled=port.IsEnabled=host.IsEnabled=!active;
        copy.IsEnabled=active && peer?.IsConnected==true;
        if(!active) {
            Disconnect();
            connection.Text=valid ? $"Ready to connect · {Normalize(address.Text)}" : "Choose a paired computer and two different channels.";
            return;
        }
        if(peer!=null)return;
        var link=new BluetoothPeer(host.Text,Normalize(address.Text),port.SelectedIndex+1) { LocalChannel=home.SelectedIndex+1 };
        peer=link;
        var motion=new EdgeDetector(new AppConfig {TriggerEdge=""});
        tracker=motion;
        motion.Start();
        link.Movement=()=>motion.LastMovement;
        string role=listen.IsOn || home.SelectedIndex<remote.SelectedIndex?"Listening":"Connecting";
        var waiting=$"{role} on port {port.SelectedIndex+1} · Check pairing and port on both computers.";
        connection.Text=waiting;
        link.OnPeerStatusChanged=ok=>Root.DispatcherQueue.TryEnqueue(()=>{
            if(peer!=link)return;
            copy.IsEnabled=ok;
            if(!ok)copy.IsOn=false;
            connection.Text=ok?"Connected":waiting;
        });
        link.OnSwitchReceived=(edge,ratio,text)=>Root.DispatcherQueue.TryEnqueue(()=>{
            if(peer!=link || !link.IsConnected || !double.IsFinite(ratio) || ratio<0 || ratio>1 || (edge!="manual" && Entry(edge)==null))return;
            if(align.IsOn && Entry(edge) is string entry) {
                parked=null;
                detector?.NotifySwitchedIn(entry);
                detector?.PrepareSwitch?.Invoke();
                if(Desktop.GetCursorPos(out var point) &&
                   MonitorManager.GetMonitorForPoint(MonitorManager.GetMonitors(),point.X,point.Y) is { } display)
                    CursorHelper.PositionAtEntry(entry,ratio,(display.Left,display.Top,display.Right,display.Bottom));
            }
            if(share && SafeText(text) is string safe) {
                try {
                    var data=new Windows.ApplicationModel.DataTransfer.DataPackage();
                    data.SetText(safe);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                } catch {connection.Text="Couldn’t update clipboard.";}
            }
        });
        link.StartPaired(remote.SelectedIndex+1,listen.IsOn);
    }
}
