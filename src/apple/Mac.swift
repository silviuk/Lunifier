import SwiftUI
import AppKit
import ServiceManagement

@MainActor final class EdgeMonitor: ObservableObject {
    @Published var armed=false
    @Published var layouts: [String:Layout] = [:] {
        didSet { if let data=try? JSONEncoder().encode(layouts) { UserDefaults.standard.set(data,forKey:"layouts") } }
    }
    @Published var screens = NSScreen.screens
    @Published var shortcuts=false
    private var keyTimer:Timer?
    func setKeys(_ enable:Bool, action:@escaping (Int)->Void) {
        keyTimer?.invalidate()
        keyTimer=nil
        let available=lunifier_keys(enable ? 1:0) != 0
        shortcuts=enable && available
        if shortcuts {
            keyTimer=Timer.scheduledTimer(withTimeInterval:0.1,repeats:true) { _ in
                MainActor.assumeIsolated {
                    let channel=Int(lunifier_pending())
                    if channel>0 { action(channel) }
                }
            }
        }
    }
    private var gate = EdgeGate()
    private var timer: Timer?
    private var bars=[NSPanel]()
    init() {
        if let data=UserDefaults.standard.data(forKey:"layouts"),
           let value=try? JSONDecoder().decode([String:Layout].self,from:data) {
            layouts=value.filter { $0.value.channels.count==4 }
        }
    }
    static func id(_ screen: NSScreen) -> String {
        String(describing: screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] ?? screen.localizedName)
    }
    func stop() {
        timer?.invalidate()
        timer=nil
        armed=false
        gate=EdgeGate()
    }
    func start(home:Int, span:Double, dwell:Double, cooldown:Double, twice:Bool, interval:Double, action:@escaping (Int)->Void) {
        stop()
        gate.dwell=dwell/1000
        gate.cooldown=cooldown/1000
        gate.twice=twice
        gate.interval=interval/1000
        armed=true
        let tick=Timer(timeInterval:0.025,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.armed else { return }
                let point=NSEvent.mouseLocation
                var contact:Contact?
                if let screen=self.screens.first(where: { $0.frame.contains(point) }),
                   let edge=EdgeGate.edge(point,in:screen.frame,percent:span) {
                    let id=Self.id(screen)
                    if let channel=self.layouts[id]?.target(edge,home:home) {
                        contact=Contact(display:id,edge:edge,channel:channel)
                    }
                }
                if let destination=self.gate.sample(contact,at:point,now:ProcessInfo.processInfo.systemUptime) {
                    action(destination)
                }
            }
        }
        timer=tick
        RunLoop.main.add(tick,forMode:.common)
    }
    func preview(home:Int, span:Double) {
        for bar in bars { bar.orderOut(nil) }
        bars=[]
        for screen in screens {
            guard let layout=layouts[Self.id(screen)] else { continue }
            let f=screen.frame, h=f.height*span/100, w=f.width*span/100
            for edge in 0..<4 where layout.target(edge,home:home) != nil {
                let frame=edge<2 ? NSRect(x:edge==0 ? f.minX : f.maxX-5,y:f.midY-h/2,width:5,height:h) :
                    NSRect(x:f.midX-w/2,y:edge==2 ? f.maxY-5 : f.minY,width:w,height:5)
                let panel=NSPanel(contentRect:frame,styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
                panel.level = .floating
                panel.ignoresMouseEvents=true
                panel.backgroundColor = .controlAccentColor
                panel.orderFrontRegardless()
                bars.append(panel)
            }
        }
        let visible=bars
        Task {
            try? await Task.sleep(for:.milliseconds(1500))
            for panel in visible { panel.orderOut(nil) }
        }
    }
}

struct EdgeSettings: View {
    @ObservedObject var model: Switcher
    @ObservedObject var monitor: EdgeMonitor
    let home:Int
    @AppStorage("span") var span=50.0
    @AppStorage("delay") var dwell=350.0
    @AppStorage("cooldown") var cooldown=500.0
    @AppStorage("knock") var twice=false
    @AppStorage("interval") var interval=1000.0
    @AppStorage("repeat") var repeatSwitch=false
    @State private var selected=""

    private var id:String { selected.isEmpty ? monitor.screens.first.map(EdgeMonitor.id) ?? "" : selected }
    private var layout:Binding<Layout> {
        Binding(get:{ monitor.layouts[id] ?? Layout() },set:{ monitor.layouts[id]=$0 })
    }
    private var ready:Bool {
        monitor.screens.contains { screen in
            let config=monitor.layouts[EdgeMonitor.id(screen)]
            return (0..<4).contains { config?.target($0,home:home) != nil }
        }
    }
    var body: some View {
        Section("Screen edges") {
            Toggle("Switch at the screen edge",isOn:Binding(get:{monitor.armed},set:{ enabled in
                guard enabled else { monitor.stop(); return }
                monitor.start(home:home,span:span,dwell:dwell,cooldown:cooldown,twice:twice,interval:interval) { channel in
                    if !repeatSwitch { monitor.stop() }
                    model.receiver(channel)
                }
            })).disabled(!ready || model.busy)
            if home==0 { Text("Choose this Mac’s channel first.").foregroundStyle(.secondary) }
            DisclosureGroup("Displays and timing") {
                Picker("Display",selection:Binding(get:{id},set:{selected=$0})) {
                    ForEach(monitor.screens,id:\.self) { screen in Text(screen.localizedName).tag(EdgeMonitor.id(screen)) }
                }
                Toggle("Use this display",isOn:layout.enabled)
                ForEach(0..<4,id:\.self) { edge in
                    Picker(["Left","Right","Top","Bottom"][edge],selection:layout.channels[edge]) {
                        Text("Off").tag(0)
                        ForEach(1...3,id:\.self) { ch in
                            Text(ch==home ? "This Mac · inactive" : "Channel \(ch)").tag(ch).disabled(ch==home)
                        }
                    }.disabled(!layout.wrappedValue.enabled)
                }
                Button("Preview active edges") { monitor.preview(home:home,span:span) }.disabled(!ready)
                Slider(value:$span,in:10...100,step:5) { Text("Active center · \(Int(span))%") }
                Slider(value:$dwell,in:50...1500,step:25) { Text("Delay · \(Int(dwell)) ms") }
                Slider(value:$cooldown,in:200...5000,step:100) { Text("Cooldown · \(Int(cooldown)) ms") }
                Toggle("Require two separate touches",isOn:$twice)
                if twice { Slider(value:$interval,in:200...5000,step:100) { Text("Second touch · \(Int(interval)) ms") } }
                Toggle("Rearm after the pointer returns",isOn:$repeatSwitch)
                Text("An active edge sends immediately. Turn off switching to change the layout.").foregroundStyle(.secondary)
            }.disabled(monitor.armed || model.busy)
        }
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didChangeScreenParametersNotification)) { _ in
            monitor.stop()
            monitor.screens=NSScreen.screens
            selected=""
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for:NSWorkspace.willSleepNotification)) { _ in monitor.stop() }
    }
}

struct LoginSetting: View {
    @ObservedObject var model:Switcher
    @State private var login=SMAppService.mainApp.status == .enabled
    var body: some View {
        Toggle("Launch at login",isOn:Binding(get:{login},set:{ enabled in
            do {
                if enabled { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
                login=SMAppService.mainApp.status == .enabled
                if login != enabled { model.status="Review Login Items in System Settings." }
            } catch { model.status="Check Login Items and the app signature." }
        }))
    }
}
