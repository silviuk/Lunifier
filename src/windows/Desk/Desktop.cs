using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace Desk;

sealed class Desktop : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct IconData {
        public uint size;
        public nint hwnd;
        public uint id, flags, message;
        public nint icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public uint state, mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public uint timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public uint infoFlags;
        public Guid guid;
        public nint balloon;
    }
    delegate nint Proc(nint hwnd,uint msg,nuint wp,nint lp,nuint id,nuint data);
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint hwnd,Proc fn,nuint id,nuint data);
    [DllImport("comctl32")] static extern bool RemoveWindowSubclass(nint hwnd,Proc fn,nuint id);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint hwnd,uint msg,nuint wp,nint lp);
    [DllImport("user32")] static extern bool RegisterHotKey(nint hwnd,int id,uint mod,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] static extern bool DestroyIcon(nint icon);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern nint ExtractIconW(nint h,string file,uint i);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint action,ref IconData icon);
    [DllImport("user32")] static extern nint CreatePopupMenu();
    [DllImport("user32")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenuW(nint menu,uint flags,nuint id,string text);
    [DllImport("user32")] internal static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32")] static extern int TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint owner,nint rect);
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(nint window,int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(nint window);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessageW(string message);
    readonly uint taskbarCreated=RegisterWindowMessageW("TaskbarCreated");
    bool quitting, disposed, endingSession;
    readonly Action changed;
    public Action<bool,bool>? SessionBlocked {get;set;}
    public Action? DevicesChanged { get; set; }
    readonly Func<int,string> label;
    public Func<int> Home=()=>-1;
    public Func<bool> CanToggle=()=>true;
    readonly Func<bool> running;
    readonly Window window;
    readonly Action<int> select;
    readonly Proc proc;
    readonly nint hwnd;
    IconData icon;
    public bool Available {get;private set;}
    readonly List<int> keys=new();
    public Desktop(Window window,Action<int> select,Func<bool> running,Action changed,Func<int,string> label) {
        this.changed=changed; this.label=label;
        this.running=running;
        this.window=window; this.select=select;
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        proc=Message;
        if(!SetWindowSubclass(hwnd,proc,19,0)) return;
        WTSRegisterSessionNotification(hwnd,0);
        icon=new IconData {size=(uint)Marshal.SizeOf<IconData>(),hwnd=hwnd,id=19,flags=7,message=0x8080,
            icon=ExtractIconW(0,Environment.ProcessPath!,0),tip="Open Lunifier 3",info="",title=""};
        Available=Shell_NotifyIconW(0,ref icon);
        window.AppWindow.Closing+=OnClosing;
    }
    void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args) {
        if(quitting || disposed || endingSession || !Available)return;
        args.Cancel=true;
        sender.Hide();
    }
    public void Quit() {
        quitting=true;
        window.Close();
    }
    public void Show() {
        window.AppWindow.Show();
        if(window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter {
            State:Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)presenter.Restore();
        window.Activate();
        SetForegroundWindow(hwnd);
    }
    [DllImport("user32.dll")] static extern nint CreateIcon(nint instance,int w,int h,byte planes,byte bits,byte[] mask,byte[] colors);
    nint activeIcon;
    bool? displayed;
    public void SetActive(bool active){
        if(!Available || displayed==active)return;
        if(active && activeIcon==0){
            // White check on a green disc, with transparent corners.
            byte[] pixels=new byte[32*32*4], mask=new byte[128];
            for(int y=0;y<32;y++)for(int x=0;x<32;x++){
                int i=(31-y)*32+x;
                if(Math.Pow(x-15.5,2)+Math.Pow(y-15.5,2)>231){mask[i/8]|=(byte)(128>>(x%8));continue;}
                bool check=x>=6 && x<=25 && Math.Abs(y-(x<13?x+8:34-x))<3;
                pixels[4*i]=check?(byte)255:(byte)86;
                pixels[4*i+1]=check?(byte)255:(byte)136;
                pixels[4*i+2]=check?(byte)255:(byte)12;
                pixels[4*i+3]=255;
            }
            activeIcon=CreateIcon(0,32,32,1,32,mask,pixels);
        }
        var state=icon;
        if(active && activeIcon!=0)state.icon=activeIcon;
        state.tip=active?"Lunifier · Edge switching active":"Lunifier · Edge switching off";
        if(Shell_NotifyIconW(1,ref state))displayed=active;
    }
    public bool Shortcuts(bool enable) {
        foreach(int id in keys) UnregisterHotKey(hwnd,id);
        keys.Clear();
        if(!enable)return true;
        if(icon.hwnd==0)return false;
        for(int i=1;i<=3;i++) {
            if(!RegisterHotKey(hwnd,1900+i,0x4003,(uint)(48+i))) {Shortcuts(false);return false;}
            keys.Add(1900+i);
        }
        return true;
    }
    internal static bool RequiresPause(uint message,nuint code) =>
        message==0x7e || (message==0x218 && code is 4 or 7 or 18) || (message==0x2b1 && code is 7 or 8);
    nint Message(nint h,uint m,nuint w,nint l,nuint id,nuint data) {
        // Let Windows logoff, shutdown and Restart Manager close the app normally.
        if(m==0x11)endingSession=true;
        if(m==0x16)endingSession=w!=0;
        if(m==taskbarCreated && m!=0 && !disposed) {
            // Explorer discards notification icons when its taskbar restarts.
            Available=Shell_NotifyIconW(0,ref icon) || Shell_NotifyIconW(1,ref icon);
            displayed=null;
            if(Available)SetActive(running());
            else if(!window.AppWindow.IsVisible)Show();
        }
        if(m==0x2b1 && w is 7 or 8 || m==0x218 && w is 4 or 7 or 18)
            SessionBlocked?.Invoke(m==0x2b1,m==0x2b1?w==7:w==4);
        if(m==0x219 || m==0x218) DevicesChanged?.Invoke();
        // The window handles its own DPI changes. Only reset for display, power or session events.
        if(RequiresPause(m,w))
            window.DispatcherQueue.TryEnqueue(()=>changed());
        if((m==0x8080 && l is 0x202 or 0x205) || (m==0x312 && keys.Contains((int)w))) {
            window.DispatcherQueue.TryEnqueue(()=>{
                if(m==0x8080 && l==0x205 && GetCursorPos(out var point)) {
                    var menu=CreatePopupMenu();
                    if(menu!=0) {
                        int command;
                        try {
                            AppendMenuW(menu,0,1,"Show Lunifier");
                            AppendMenuW(menu,(running()?8u:0u)|(CanToggle()?0u:1u),2,"Edge switching");
                            AppendMenuW(menu,0x800,0,"");
                            for(int i=0;i<3;i++)AppendMenuW(menu,Home()==i?9u:0u,(nuint)(4+i),label(i).Replace("&","&&"));
                            AppendMenuW(menu,0x800,0,"");
                            AppendMenuW(menu,0,3,"Quit Lunifier");
                            SetForegroundWindow(hwnd);
                            command=TrackPopupMenu(menu,0x102,point.X,point.Y,0,hwnd,0);
                        } finally {DestroyMenu(menu);}
                        if(command>=4 && command<=6) {
                            Show();
                            select(command-3); return;
                        }
                        if(command==0)return;
                        if(command==3){Quit();return;}
                        if(command==2){select(0);return;}
                    }
                }
                Show();
                if(m==0x312 && keys.Contains((int)w))select((int)w-1900);
            });
            return 0;
        }
        return DefSubclassProc(h,m,w,l);
    }
    [DllImport("user32")] static extern bool PostMessageW(nint hwnd,uint msg,nuint wp,nint lp);
    internal static async Task CheckTray() {
        var test=new Window{Title="Lunifier tray check"};
        var closed=false;
        test.Closed+=(_,_)=>closed=true;
        using var tray=new Desktop(test,_=>{},()=>true,()=>{},i=>i.ToString());
        test.Activate();
        if(!tray.Available)throw new Exception("No Windows tray available");
        tray.SetActive(true);
        for(int i=0;i<2;i++) {
            if(!PostMessageW(tray.hwnd,0x10,0,0))throw new Exception("Could not request close");
            for(int n=0;n<40 && !closed && test.AppWindow.IsVisible;n++)await Task.Delay(25);
            if(closed || test.AppWindow.IsVisible || !tray.Available)throw new Exception("Close did not hide to tray");
            PostMessageW(tray.hwnd,0x8080,19,0x202);
            for(int n=0;n<40 && !test.AppWindow.IsVisible;n++)await Task.Delay(25);
            if(!test.AppWindow.IsVisible)throw new Exception("Tray restore failed");
        }
        tray.Quit();
        if(!closed)throw new Exception("Tray quit failed");
    }
    public void Dispose() {
        if(disposed)return;
        disposed=true;
        if(window.AppWindow is {} appWindow && icon.hwnd!=0)appWindow.Closing-=OnClosing;
        Shortcuts(false);
        if(Available)Shell_NotifyIconW(2,ref icon);
        if(activeIcon!=0)DestroyIcon(activeIcon);
        if(icon.icon>1)DestroyIcon(icon.icon);
        WTSUnRegisterSessionNotification(hwnd);
        RemoveWindowSubclass(hwnd,proc,19);
    }
}
