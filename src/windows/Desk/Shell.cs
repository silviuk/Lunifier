using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI;
using Windows.UI;
using Windows.System;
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
    readonly StackPanel page = new(){Spacing=14,Padding=new Thickness(24,18,24,28), MaxWidth=860};
    readonly ScrollViewer scroll = new(){HorizontalScrollMode=ScrollMode.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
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
    SolidColorBrush Accent=>Brush(Dark ? 0xffb381u : 0x984400u);
    SolidColorBrush Muted=>Brush(Dark ? 0xcacacau : 0x55555au);
    SolidColorBrush Stroke=>Brush(Dark ? 0xffffffu : 0x000000u,23);
    static FontIcon Icon(string glyph,int size=17)=>new(){Glyph=glyph,FontSize=size,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")};
    static TextBlock Title(string text,int size) {
        var t=Label(text);
        t.FontSize=size;
        t.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        return t;
    }
    void BuildShell() {
        Root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Root.RowDefinitions.Add(new());
        var brand=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,VerticalAlignment=VerticalAlignment.Center};
        brand.Children.Add(new Image{Source=new BitmapImage(new Uri("ms-appx:///icon.png")),Width=23,Height=23});
        brand.Children.Add(Title("Lunifier",15));
        titleBar.Children.Add(brand);
        Root.Children.Add(titleBar);
        Grid.SetRow(shell,1);
        Root.Children.Add(shell);
        shell.ColumnDefinitions.Add(new(){Width=new GridLength(176)});
        shell.ColumnDefinitions.Add(new());
        shell.Children.Add(new ScrollViewer{Content=rail,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        scroll.Content=page;
        var panel=new Border{Child=scroll,CornerRadius=new CornerRadius(12,0,0,0),BorderThickness=new Thickness(1,1,0,0)};
        Grid.SetColumn(panel,1);
        shell.Children.Add(panel);
        page.Children.Add(tip);
        paint.Add(()=>{
            Root.Background=Brush(Dark?0x19191cu:0xededf1u);
            panel.Background=Brush(Dark?0x202023u:0xf5f5f7u);
            panel.BorderBrush=Stroke;
            tip.Foreground=Muted;
            status.Foreground=Muted;
        });
        Root.ActualThemeChanged+=(_,_)=>Paint();
        Root.SizeChanged+=(_,_)=>Resize();
        scroll.SizeChanged+=(_,_)=>Resize();
        channelGrid.SizeChanged+=(_,_)=>Resize();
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
    }
    void Resize() {
        bool compact=Root.ActualWidth<660;
        shell.ColumnDefinitions[0].Width=new GridLength(compact?60:172);
        foreach(var tab in tabs)tab.text.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        double pad=Root.ActualWidth<540?12:22;
        page.Padding=new Thickness(pad,18,pad,26);
        int columns=channelGrid.ActualWidth<365?1:3;
        Arrange(channelGrid,columns);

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
        var line=new StackPanel{Orientation=Orientation.Horizontal,Spacing=11,VerticalAlignment=VerticalAlignment.Center};
        var mark=new Border{Width=3,Height=21,CornerRadius=new CornerRadius(2)};
        var icon=Icon(glyph);
        var label=Label(name);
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
        if(activeTab!=index)tip.Text=string.Empty;
        activeTab=index;
        foreach(var t in tabs)t.content.Visibility=t.content==tabs[index].content?Visibility.Visible:Visibility.Collapsed;
        tip.Visibility=index==0?Visibility.Collapsed:Visibility.Visible;
        PaintTabs();
        scroll.ChangeView(null,0,null,true);
    }
    void PaintTabs() {
        for(int i=0;i<tabs.Count;i++) {
            var t=tabs[i];
            bool on=i==activeTab;
            t.button.Background=on?Brush(0xff954d,Dark?(byte)32:(byte)48):new SolidColorBrush(Colors.Transparent);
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
        foreach(var c in edges.Values.Append(home).Append(remote)){
            int index=c.SelectedIndex;
            c.ItemsSource=c==home || c==remote ? labels : new[]{"Off"}.Concat(labels).ToArray();
            c.SelectedIndex=index;
        }
        loading=old;
        PaintChannels();
    }
    void ShowResults(string message) {
        deviceRows.Children.Clear();
        var lines=message.Split('\n');
        if(!IsLogitech || lines.Any(line=>!line.Contains(" · "))) {status.Text=message;return;}
        status.Text=lines.Any(line=>line.EndsWith("Sent"))?"Last switch request":"Device status";
        foreach(var line in lines){
            var parts=line.Split(" · ",2);
            var row=new StackPanel{Spacing=3};
            row.Children.Add(Title(parts[0],14));
            row.Children.Add(Label(parts[1]));
            deviceRows.Children.Add(row);
        }
    }
    void AddEdgeMap() {
        for(int i=0;i<3;i++){
            layout.ColumnDefinitions.Add(new(){Width=i==1 ? new GridLength(34) : new GridLength(1,GridUnitType.Star)});
            layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        }
        foreach(var (side,col,row) in new[]{("top",0,0),("left",0,1),("right",2,1),("bottom",0,2)}){
            var box=edges[side];
            Grid.SetColumn(box,col);
            Grid.SetRow(box,row);
            if(row!=1){
                Grid.SetColumnSpan(box,3);
                box.MaxWidth=210;
            }
        }
        var screen=Icon("\uE7F4",28);
        Grid.SetRow(screen,1);
        Grid.SetColumn(screen,1);
        layout.Children.Add(screen);
        paint.Add(()=>screen.Foreground=Accent);
    }
    void AddChannel(int i) {
        var button=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            MinWidth=0,Padding=new Thickness(0),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(9)};
        var stack=new StackPanel{Spacing=5,HorizontalAlignment=HorizontalAlignment.Center};
        var icon=Icon("\uE7F4",22);
        var title=Title($"Channel {i}",15);
        var detail=Label("");
        detail.FontSize=12;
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
            t.border.Background=local?Brush(0xff954d,Dark?(byte)27:(byte)38):new SolidColorBrush(Colors.Transparent);
            t.border.BorderBrush=local?Accent:Stroke;
            t.label.Foreground=Brush(Dark?0xfafafau:0x202024u);
            t.detail.Foreground=local?Accent:Muted;
            t.detail.Text=local?"This computer":"Switch →";
            AutomationProperties.SetName(channels[i],$"{ChannelName(i)}, {t.detail.Text}");
        }
        edgeSummary.Text=enabled.IsOn?"Edge switching is on":"Edge switching is off";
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
        foreach(var width in new[]{734,500,360,900}) {
            Root.Width=width;
            foreach(var mode in new[]{2,1}) {
                theme.SelectedIndex=mode;
                for(int i=0;i<tabs.Count;i++){
                    Select(i);
                    if(i==0)tabs[i].button.Focus(FocusState.Programmatic);
                    await Task.Delay(65);
                    Root.UpdateLayout();
                    if(Root.ActualTheme!=(ElementTheme)mode || scroll.ScrollableWidth>1 || tabs[i].content.ActualWidth<100 ||
                        tabs[i].content.ActualWidth>scroll.ActualWidth+1)
                        throw new Exception($"Width {width} {tabs[i].text.Text} {scroll.ScrollableWidth} {tabs[i].content.ActualWidth}/{scroll.ActualWidth}");
                    if(i==0 && new FrameworkElement[]{provider, home}.Any(c=>c.ActualWidth<100 || c.TransformToVisual(Root).TransformPoint(new()).X+c.ActualWidth>width))
                        throw new Exception("Dropdown overflow");
                    if(i==0 && (channels[2].ActualWidth<80 || channels[2].TransformToVisual(Root).TransformPoint(new()).X+channels[2].ActualWidth>width))
                        throw new Exception("Channel overflow");
                    if(Environment.GetCommandLineArgs().Contains("--capture") && (width==734 || width==360 && mode==2 && i==0)){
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
        Select(0);
    }
}
