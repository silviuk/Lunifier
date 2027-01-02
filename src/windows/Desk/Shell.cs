using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI;
using Windows.UI;
using Windows.System;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Desk;

sealed partial class PanelView {
    public Grid Root { get; } = new();
    readonly Grid shell = new();
    readonly Grid titleBar = new(){Height=42,Padding=new Thickness(16,0,0,0)};
    readonly StackPanel rail = new(){Spacing=5,Padding=new Thickness(8,16,8,0)};
    readonly StackPanel page = new(){Spacing=14,VerticalAlignment=VerticalAlignment.Top};
    readonly ScrollViewer scroll = new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,HorizontalScrollMode=ScrollMode.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly List<(Button button,StackPanel content,TextBlock text,Border mark,FontIcon icon)> tabs=new();
    readonly List<Action> paint=new();
    readonly Grid channelGrid=new(){ColumnSpacing=10,RowSpacing=8};
    readonly Grid layout=new(){ColumnSpacing=12,RowSpacing=10};
    readonly List<(Border border,FontIcon icon,TextBlock label,TextBlock detail)> tiles=new();
    readonly TextBlock edgeSummary=Label("");
    readonly TextBlock tip=Label("");
    readonly Button scan=new(){Content="Check devices"};
    StackPanel body=null!, current=null!;
    int activeTab;
    bool Dark=>Root.ActualTheme==ElementTheme.Dark;
    static SolidColorBrush Brush(uint rgb,byte alpha=255)=>new(Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    readonly UISettings systemColors=new();
    Color EdgeColor=>systemColors.GetColorValue(UIColorType.Accent);
    SolidColorBrush Accent=>new(systemColors.GetColorValue(Dark?UIColorType.AccentLight2:UIColorType.AccentDark1));
    SolidColorBrush Tint(byte opacity) {
        var c=EdgeColor;
        return new(Color.FromArgb(opacity,c.R,c.G,c.B));
    }
    void SystemColorsChanged(UISettings sender,object args) {
        colorQueue?.TryEnqueue(()=>{if(!closed)Paint();});
    }
    Microsoft.UI.Dispatching.DispatcherQueue? colorQueue;
    SolidColorBrush Muted=>Brush(Dark ? 0xcacacau : 0x55555au);
    SolidColorBrush Stroke=>Brush(Dark ? 0xffffffu : 0x000000u,23);
    static FontIcon Icon(string glyph,int size=17)=>new(){Glyph=glyph,FontSize=size,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")};
    static TextBlock Title(string text,int size) {
        var t=Label(text);
        t.FontSize=size;
        t.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        return t;
    }
    Image Logo(int size) {
        var logo=new Image{Width=size,Height=size};
        var light=new SvgImageSource(new Uri("ms-appx:///marks/lunifier-light.svg"));
        var dark=new SvgImageSource(new Uri("ms-appx:///marks/lunifier-dark.svg"));
        paint.Add(()=>logo.Source=Dark?dark:light);
        return logo;
    }
    void BuildShell() {
        Root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Root.RowDefinitions.Add(new());
        var brand=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,VerticalAlignment=VerticalAlignment.Center};
        brand.Children.Add(Logo(23));
        brand.Children.Add(Title("Lunifier",15));
        brand.Children.Add(edgeSummary);
        titleBar.Children.Add(brand);
        Root.Children.Add(titleBar);
        Grid.SetRow(shell,1);
        Root.Children.Add(shell);
        shell.ColumnDefinitions.Add(new(){Width=new GridLength(176)});
        shell.ColumnDefinitions.Add(new());
        shell.Children.Add(new ScrollViewer{Content=rail,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        scroll.VerticalContentAlignment=VerticalAlignment.Top;
        scroll.Content=page;
        scroll.SizeChanged+=(_,_)=>FitLog();
        page.SizeChanged+=(_,_)=>FitLog();
        var panel=new Border{Child=scroll,CornerRadius=new CornerRadius(12,0,0,0),BorderThickness=new Thickness(1,1,0,0)};
        Grid.SetColumn(panel,1);
        shell.Children.Add(panel);
        page.Children.Add(tip);
        paint.Add(()=>{
            Root.Background=Brush(Dark?0x19191cu:0xededf1u);
            panel.Background=Brush(Dark?0x202023u:0xf5f5f7u);
            panel.BorderBrush=Stroke;
            armHint.Foreground=Muted;
            tip.Foreground=Muted;
            status.Foreground=Muted;
        });
        colorQueue=Root.DispatcherQueue;
        systemColors.ColorValuesChanged+=SystemColorsChanged;
        Root.ActualThemeChanged+=(_,_)=>Paint();
        Root.SizeChanged+=(_,_)=>Resize();
        channelGrid.SizeChanged+=(_,e)=>Arrange(channelGrid,e.NewSize.Width<365?1:3);
    }
    public void Chrome(Window window) {
        window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"icon.ico"));
        window.ExtendsContentIntoTitleBar=true;
        window.SetTitleBar(titleBar);
        var bar=window.AppWindow.TitleBar;
        paint.Add(()=>{
            bar.ButtonBackgroundColor=bar.ButtonInactiveBackgroundColor=Colors.Transparent;
            bar.ButtonForegroundColor=Dark?Colors.White:Colors.Black;
            bar.ButtonHoverBackgroundColor=Stroke.Color;
            bar.ButtonHoverForegroundColor=bar.ButtonForegroundColor;
        });
        Paint();
    }
    void Paint() {
        foreach(var apply in paint)apply();
        PaintTabs();
        PaintChannels();
        if(bars.Count>0)ShowPreview(false,refresh:true);
    }
    void FitLog() {
        if(!logs.IsLoaded || activeTab!=tabs.Count-1 || logs.ActualHeight<=0 || scroll.ActualHeight<=0)return;
        // Account for wrapped labels, text scaling and extra status lines.
        double height=Math.Max(logs.MinHeight,Math.Floor(scroll.ActualHeight-(page.DesiredSize.Height-logs.ActualHeight)));
        if(Math.Abs(logs.Height-height)>=1)logs.Height=height;
    }
    void Resize() {
        // Let the rail grow gradually so expanding labels never displaces the page.
        double width=Root.ActualWidth;
        if(tiles.Count==3)PaintChannels();
        double railWidth=Math.Clamp(width-500,60,172);
        shell.ColumnDefinitions[0].Width=new GridLength(railWidth);
        foreach(var tab in tabs)tab.text.Visibility=railWidth<126?Visibility.Collapsed:Visibility.Visible;
        double pad=Math.Clamp((width-360)/14+12,12,22);
        page.Padding=new Thickness(pad,18,pad,26);
    }
    static void Arrange(Grid grid,int columns) {
        int count=grid.Children.Count;
        if(count==0 || grid.ColumnDefinitions.Count==columns)return;
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for(int i=0;i<columns;i++)grid.ColumnDefinitions.Add(new());
        for(int i=0;i<count;i++){
            if(i%columns==0)grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            Grid.SetColumn((FrameworkElement)grid.Children[i],i%columns);
            Grid.SetRow((FrameworkElement)grid.Children[i],i/columns);
        }
    }
    void Tab(string name,string glyph) {
        int index=tabs.Count;
        var button=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            MinHeight=42,MinWidth=0,Padding=new Thickness(0),CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(0)};
        var line=new Grid{ColumnSpacing=11,VerticalAlignment=VerticalAlignment.Center};
        line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        line.ColumnDefinitions.Add(new());
        var mark=new Border{Width=3,Height=21,CornerRadius=new CornerRadius(2)};
        var icon=Icon(glyph);
        var label=Label(name);
        Grid.SetColumn(icon,1);
        Grid.SetColumn(label,2);
        label.VerticalAlignment=VerticalAlignment.Center;
        line.Children.Add(mark);line.Children.Add(icon);line.Children.Add(label);
        button.Content=line;
        ToolTipService.SetToolTip(button,name);
        AutomationProperties.SetName(button,name);
        button.Click+=(_,_)=>Select(index);
        button.KeyDown+=(_,e)=>{
            int d=e.Key==VirtualKey.Up?-1:e.Key==VirtualKey.Down?1:0;
            if(d==0)return;
            int next=(index+d+tabs.Count)%tabs.Count;
            Select(next);
            tabs[next].button.Focus(FocusState.Keyboard);
            e.Handled=true;
        };
        rail.Children.Add(button);
        current=new StackPanel{Spacing=14,Visibility=Visibility.Collapsed};
        current.Children.Add(Title(name,27));
        page.Children.Insert(page.Children.Count-1,current);
        tabs.Add((button,current,label,mark,icon));
    }
    void Select(int index) {
        if(activeTab!=index)ClearPreview();
        if(activeTab!=index)tip.Text=string.Empty;
        activeTab=index;
        if(index==0)QueueRefresh();
        if(!NoSync && index==2 && !Testing)RefreshAddress();
        foreach(var t in tabs)t.content.Visibility=t.content==tabs[index].content?Visibility.Visible:Visibility.Collapsed;
        tip.Visibility=index==0?Visibility.Collapsed:Visibility.Visible;
        PaintTabs();
        scroll.ChangeView(null,0,null,true);
    }
    void PaintTabs() {
        for(int i=0;i<tabs.Count;i++) {
            var t=tabs[i];
            bool on=i==activeTab;
            t.button.Background=on?Tint(Dark?(byte)32:(byte)48):new SolidColorBrush(Colors.Transparent);
            t.mark.Background=on?Accent:null;
            t.icon.Foreground=t.text.Foreground=on?Accent:Muted;
            t.text.FontWeight=on?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
            AutomationProperties.SetItemStatus(t.button,on?"Selected":"");
        }
    }
    void Card(string name,string glyph) {
        body=new StackPanel{Spacing=12};
        var head=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        var icon=Icon(glyph);
        head.Children.Add(icon);head.Children.Add(Title(name,16));
        body.Children.Add(head);
        var border=new Border{Padding=new Thickness(16),CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),Child=body};
        current.Children.Add(border);
        paint.Add(()=>{
            icon.Foreground=Accent;
            border.Background=Brush(Dark?0x2b2b2fu:0xffffffu);
            border.BorderBrush=Stroke;
        });
    }
    readonly TextBox[] names = Enumerable.Range(1,3).Select(i=>new TextBox { Header=$"Channel {i}", MaxLength=32 }).ToArray();
    readonly ToggleSwitch hotkeys=new(){Header="Global shortcuts · Ctrl + Alt + 1, 2, 3"};
    readonly ToggleSwitch confirm=new(){Header="Confirm manual switches",IsOn=true};
    readonly StackPanel deviceRows=new(){Spacing=8};
    string ChannelName(int index) => string.IsNullOrWhiteSpace(names[index].Text)
        ? $"Channel {index+1}" : $"{index+1} · {names[index].Text.Trim()}";
    void Rename() {
        var old=loading;
        loading=true;
        var labels=Enumerable.Range(0,3).Select(ChannelName).ToArray();
        for(int i=0;i<3;i++){
            tiles[i].label.Text=labels[i];
            AutomationProperties.SetName(channels[i],labels[i]);
        }
        foreach(var c in edges.Values.Append(home).Append(remote).Append(firstTarget)){
            int index=c.SelectedIndex;
            c.ItemsSource=c==home || c==remote || c==firstTarget ? labels : new[]{"Off"}.Concat(labels).ToArray();
            c.SelectedIndex=index;
        }
        loading=old;
        PaintChannels();
    }
    static Expander Details(string title,params FrameworkElement[] fields){
        var stack=new StackPanel{Spacing=10};
        foreach(var field in fields)stack.Children.Add(field);
        return new Expander{Header=title,Content=stack,HorizontalAlignment=HorizontalAlignment.Stretch,
            HorizontalContentAlignment=HorizontalAlignment.Stretch};
    }
    readonly ComboBox firstSide=Choice("Screen edge",["Left","Right","Top","Bottom"]);
    readonly ComboBox firstTarget=Choice("Switch to",["Channel 1","Channel 2","Channel 3"]);
    Expander setup=null!,connectionOptions=null!;
    void AddSetup(){
        firstSide.SelectedIndex=1;
        firstTarget.SelectedIndex=1;
        setup=Details("Set up your first edge",firstSide,firstTarget,ActionButton("Assign and review",AssignFirst));
        firstTarget.SelectionChanged+=(_,_)=>{
            if(!loading && firstTarget.SelectedIndex==home.SelectedIndex)
                firstTarget.SelectedIndex=home.SelectedIndex==0?1:0;
        };
        body.Children.Add(setup);
    }
    void AssignFirst(){
        if(firstTarget.SelectedIndex<0 || firstTarget.SelectedIndex==home.SelectedIndex || !useDisplay.IsOn)return;
        var box=edges[((string)firstSide.SelectedItem).ToLowerInvariant()];
        if(box.SelectedIndex!=0)return;
        box.SelectedIndex=firstTarget.SelectedIndex+1;
        Select(1);
    }
    void ShowResults(string message,bool switching=false) {
        deviceRows.Children.Clear();
        var lines=message.Split('\n');
        if(!IsLogitech || lines.Any(line=>!line.Contains(" · "))) {status.Text=message;return;}
        foreach(var line in lines){
            var parts=line.Split(" · ");
            if(parts[^1]=="Sent")Lunifier.Windows.Core.AppLogger.Log("Devices",line);
            else if(parts[^1]=="Ready")Lunifier.Windows.Core.AppLogger.LogDebug("Devices",line);
            if(parts[^1] is not ("Ready" or "Sent")){
                Lunifier.Windows.Core.AppLogger.Log("Devices",line);
                continue;
            }
            var row=new Grid{ColumnSpacing=12};
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var kind=parts.Length>2?parts[1]:"";
            FrameworkElement symbol=kind is "Bolt" or "Unifying" or "Bluetooth"
                ?new Image{Width=24,Height=24,Source=new SvgImageSource(new Uri($"ms-appx:///marks/{kind.ToLowerInvariant()}.svg"))}
                :Icon("\uE772",20);
            ToolTipService.SetToolTip(symbol,kind);
            AutomationProperties.SetName(symbol,kind);
            row.Children.Add(symbol);
            var name=System.Text.RegularExpressions.Regex.Replace(parts[0],@"(?i)\s*\(?(?:receiver )?slot \d+\)?$","").Trim();
            var title=Title(name=="Receiver Device"?"Logitech device":name,14);
            title.VerticalAlignment=VerticalAlignment.Center;
            Grid.SetColumn(title,1);
            row.Children.Add(title);
            if(parts.Length>3 && parts[^2] is "Channel 1" or "Channel 2" or "Channel 3"){
                var key=new Border{Child=Title(parts[^2],13),Padding=new Thickness(9,3,9,3),
                    VerticalAlignment=VerticalAlignment.Center,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Muted};
                ToolTipService.SetToolTip(key,"Current Easy-Switch channel reported by this device");
                AutomationProperties.SetName(key,parts[^2]);
                Grid.SetColumn(key,2);
                row.Children.Add(key);
            }
            deviceRows.Children.Add(row);
        }
        status.Text=deviceRows.Children.Count==0?"No devices responded. Wake them and try again. See Diagnostics for details.":
            deviceRows.Children.Count!=lines.Length && switching?"Some devices didn’t respond. See Diagnostics for details.":
            lines.Any(line=>line.EndsWith(" · Access denied"))?"Some devices need access. See Diagnostics for details.":
            lines.Any(line=>line.EndsWith("Sent"))?"Switch requested":"Ready";
    }
    void AddEdgeMap() {
        for(int i=0;i<3;i++){
            layout.ColumnDefinitions.Add(new());
            layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        }
        layout.Children.Add(zone);
        Grid.SetRow(zone,1);
        zone.VerticalAlignment=VerticalAlignment.Center;
        void ArrangeEdges(double width){
            bool compact=width<480;
            layout.ColumnDefinitions[1].Width=compact?new GridLength(0):new GridLength(212);
            layout.ColumnSpacing=compact?0:12;
            Grid.SetColumn(zone,compact?0:1);
            Grid.SetColumnSpan(zone,compact?3:1);
            foreach(var (side,box) in edges){
                bool middle=side=="left" || side=="right";
                Grid.SetColumn(box,middle && side=="right"?2:0);
                Grid.SetColumnSpan(box,middle || compact?1:3);
                Grid.SetRow(box,compact?(side is "left" or "top"?0:2):middle?1:side=="top"?0:2);
                if(compact && !middle)Grid.SetColumn(box,side=="top"?2:0);
                box.HorizontalAlignment=compact || !middle?HorizontalAlignment.Center:
                    side=="left"?HorizontalAlignment.Right:HorizontalAlignment.Left;
                box.Width=compact?Math.Clamp(width/2-6,92,146):Math.Clamp((width-236)/2,112,162);
                box.VerticalAlignment=VerticalAlignment.Center;
            }
        }
        ArrangeEdges(480);
        layout.SizeChanged+=(_,e)=>ArrangeEdges(e.NewSize.Width);
    }
    void AddChannel(int i) {
        var button=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            MinWidth=0,Padding=new Thickness(0),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(9)};
        var stack=new StackPanel{Spacing=5,HorizontalAlignment=HorizontalAlignment.Center};
        var icon=Icon("\uE7F4",22);
        var title=Title($"Channel {i}",15);
        var detail=Label("");
        detail.FontSize=14;
        title.TextAlignment=detail.TextAlignment=TextAlignment.Center;
        stack.Children.Add(icon);stack.Children.Add(title);stack.Children.Add(detail);
        var tile=new Border{Child=stack,Padding=new Thickness(3,14,3,14),CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1)};
        tiles.Add((tile,icon,title,detail));
        button.Content=tile;
        button.Click+=async (_,_)=>await Switch(i,true);
        channelGrid.Children.Add(button);
        channels.Add(button);
    }
    void PaintChannels() {
        for(int i=0;i<tiles.Count;i++){
            bool local=i==home.SelectedIndex && IsLogitech;
            var t=tiles[i];
            t.icon.Foreground=local?Accent:Muted;
            t.border.Background=local?Tint(Dark?(byte)27:(byte)38):new SolidColorBrush(Colors.Transparent);
            t.border.BorderBrush=local?Accent:Stroke;
            t.label.Foreground=Brush(Dark?0xfafafau:0x202024u);
            t.detail.Foreground=local?Accent:Muted;
            t.detail.Text=local?"This computer":"Switch →";
            AutomationProperties.SetName(channels[i],$"{ChannelName(i)}, {t.detail.Text}");
        }
        edgeSummary.Text=enabled.IsOn?(busy||prompt?"• Paused":"● Active"):"○ Off";
        ToolTipService.SetToolTip(enabled,enabled.IsEnabled?"Switch at the screen edge":"Choose a different channel under Screen edges.");
        if(Root.ActualWidth>=500)edgeSummary.Text="Edge switching  "+edgeSummary.Text;
        edgeSummary.Foreground=enabled.IsOn?Accent:Muted;
    }
    void AddRange(Slider slider,string title,string suffix) {
        void Value()=>slider.Header=$"{title} · {slider.Value:0}{suffix}";
        Value();
        slider.ValueChanged+=(_,_)=>Value();
        body.Children.Add(slider);
    }
    async Task CheckLayout() {
        var old=Root.HorizontalAlignment;
        Root.HorizontalAlignment=HorizontalAlignment.Left;
        double? previousX=null;
        int previousWidth=0;
        foreach(var width in new[]{360,500,625,626,659,660,734,1200,900,360}) {
            Root.Width=width;
            foreach(var mode in new[]{2,1}) {
                theme.SelectedIndex=mode;
                for(int i=0;i<tabs.Count;i++){
                    Select(i);
                    if(i==0)tabs[i].button.Focus(FocusState.Programmatic);
                    await Task.Delay(65);
                    Root.UpdateLayout();
                    double x=page.TransformToVisual(Root).TransformPoint(new()).X;
                    if(i==0 && mode==2){
                        if(previousX is double last && Math.Abs(x-last)>(Math.Min(width,previousWidth)>=672?0:Math.Abs(width-previousWidth))+0.5)
                            throw new Exception($"Page jumped at {width}: {last} to {x}");
                        previousX=x;
                        previousWidth=width;
                    }
                    if(x+page.ActualWidth>width+1 || x<0)
                        throw new Exception($"Page clipped at {width}: {x}+{page.ActualWidth}");
                    if(i==0 && Math.Abs(connectionOptions.ActualWidth-deviceRows.ActualWidth)>2)throw new Exception($"Width cap {provider.ActualWidth} vs {deviceRows.ActualWidth}");
                    if(i==1 && edges.Values.Any(box=>box.ActualWidth<90 || box.TransformToVisual(Root).TransformPoint(new()).X+box.ActualWidth>width))
                        throw new Exception($"Edge selector overflow at {width}");
                    if(Root.ActualTheme!=(ElementTheme)mode || scroll.ScrollableWidth>1 || tabs[i].content.ActualWidth<100 ||
                        tabs[i].content.ActualWidth>scroll.ActualWidth+1)
                        throw new Exception($"Width {width} {tabs[i].text.Text} {scroll.ScrollableWidth} {tabs[i].content.ActualWidth}/{scroll.ActualWidth}");
                    if(i==0 && new FrameworkElement[]{connectionOptions, home}.Any(c=>c.ActualWidth<100 || c.TransformToVisual(Root).TransformPoint(new()).X+c.ActualWidth>width))
                        throw new Exception("Dropdown overflow");
                    if(i==0 && (channels[2].ActualWidth<80 || channels[2].TransformToVisual(Root).TransformPoint(new()).X+channels[2].ActualWidth>width))
                        throw new Exception("Channel overflow");
                    if(Environment.GetCommandLineArgs().Contains("--capture") && (width==734 || width==360 && mode==2 || width==1200 && mode==1 && i==0)){
                        if(i==1){
                            scroll.ChangeView(null,zone.TransformToVisual(page).TransformPoint(new()).Y-100,null,true);
                            await Task.Delay(100);
                        }
                        var bmp=new RenderTargetBitmap();
                        await bmp.RenderAsync(Root);
                        var pixels=await bmp.GetPixelsAsync();
                        using var stream=new InMemoryRandomAccessStream();
                        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
                        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bmp.PixelWidth,(uint)bmp.PixelHeight,96,96,pixels.ToArray());
                        await encoder.FlushAsync();
                        stream.Seek(0);
                        using var file=File.Create(Path.Combine(AppContext.BaseDirectory,$"ui-{width}-{mode}-{i}.png"));
                        await stream.AsStreamForRead().CopyToAsync(file);
                    }
                }
            }
        }
        Root.Width=double.NaN;
        Root.HorizontalAlignment=old;
        Select(tabs.Count-1);
        Root.Height=510;
        await Task.Delay(130);
        Root.UpdateLayout();
        double compact=logs.ActualHeight;
        Root.Height=850;
        await Task.Delay(150);
        Root.UpdateLayout();
        if(logs.ActualHeight<compact+160 || scroll.ScrollableHeight>2)
            throw new Exception($"Log sizing: {compact} to {logs.ActualHeight}, overflow {scroll.ScrollableHeight}");
        Root.Height=double.NaN;
        Select(0);
    }
}
