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
    [DllImport("user32")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32")] static extern int TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint owner,nint rect);
    readonly Func<bool> running;
    readonly Window window;
    readonly Action<int> select;
    readonly Proc proc;
    readonly nint hwnd;
    IconData icon;
    public bool Available {get;}
    readonly List<int> keys=new();
    public Desktop(Window window,Action<int> select,Func<bool> running) {
        this.running=running;
        this.window=window; this.select=select;
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        proc=Message;
        if(!SetWindowSubclass(hwnd,proc,19,0)) return;
        icon=new IconData {size=(uint)Marshal.SizeOf<IconData>(),hwnd=hwnd,id=19,flags=7,message=0x8080,
            icon=ExtractIconW(0,Environment.ProcessPath!,0),tip="Open Lunifier 3",info="",title=""};
        Available=Shell_NotifyIconW(0,ref icon);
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
    nint Message(nint h,uint m,nuint w,nint l,nuint id,nuint data) {
        if((m==0x8080 && l is 0x202 or 0x205) || (m==0x312 && keys.Contains((int)w))) {
            window.DispatcherQueue.TryEnqueue(()=>{
                if(m==0x8080 && l==0x205 && GetCursorPos(out var point)) {
                    var menu=CreatePopupMenu();
                    if(menu!=0) {
                        int command;
                        try {
                            AppendMenuW(menu,0,1,"Show Lunifier");
                            AppendMenuW(menu,0,2,running()?"Stop edge switching":"Start edge switching");
                            AppendMenuW(menu,0,3,"Exit");
                            SetForegroundWindow(hwnd);
                            command=TrackPopupMenu(menu,0x102,point.X,point.Y,0,hwnd,0);
                        } finally {DestroyMenu(menu);}
                        if(command==0)return;
                        if(command==3){window.Close();return;}
                        if(command==2){select(0);if(running())return;}
                    }
                }
                window.AppWindow.Show();
                if(window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter p)p.Restore();
                window.Activate();
                SetForegroundWindow(hwnd);
                if(m==0x312 && keys.Contains((int)w))select((int)w-1900);
            });
            return 0;
        }
        return DefSubclassProc(h,m,w,l);
    }
    public void Dispose() {
        Shortcuts(false);
        if(Available)Shell_NotifyIconW(2,ref icon);
        if(icon.icon>1)DestroyIcon(icon.icon);
        RemoveWindowSubclass(hwnd,proc,19);
    }
}
