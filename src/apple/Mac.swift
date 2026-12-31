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
    var paused = false
    private var gate = EdgeGate()
    private var timer: Timer?
    private var bars=[NSPanel]()
    init() {
        if let data=UserDefaults.standard.data(forKey:"layouts"),
           let value=try? JSONDecoder().decode([String:Layout].self,from:data) {
            layouts=value.filter { $0.value.channels.count==4 }
            for screen in screens {
                let key = Self.id(screen)
                if let old = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")],
                   let saved = layouts.removeValue(forKey: String(describing: old)), layouts[key] == nil {
                    layouts[key] = saved
                }
            }
        }
    }
    static func id(_ screen: NSScreen) -> String {
        guard let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber,
              let uuid = CGDisplayCreateUUIDFromDisplayID(number.uint32Value)?.takeRetainedValue()
        else { return screen.localizedName }
        return CFUUIDCreateString(nil, uuid) as String
    }
    func stop() {
        timer?.invalidate()
        timer=nil
        armed=false
        gate=EdgeGate()
    }
    func guardArrival() {
        gate.suppress(until: ProcessInfo.processInfo.systemUptime + 0.6)
    }
    func start(home:Int, span:Double, dwell:Double, cooldown:Double, twice:Bool, interval:Double, action:@escaping (Int,String,Double)->Void) {
        stop()
        gate.dwell=dwell/1000
        gate.cooldown=cooldown/1000
        gate.twice=twice
        gate.interval=interval/1000
        armed=true
        let modifier=UserDefaults.standard.integer(forKey:"edgeModifier")
        let choices:[NSEvent.ModifierFlags]=[[],.control,.shift,.option,.command]
        let tick=Timer(timeInterval:0.025,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.armed, !self.paused else { return }
                let point=NSEvent.mouseLocation
                var contact:Contact?
                var ratio = 0.5
                if let screen=self.screens.first(where: { $0.frame.contains(point) }),
                   let edge=EdgeGate.edge(point,in:screen.frame,percent:span) {
                    let id=Self.id(screen)
                    if let channel=self.layouts[id]?.target(edge,home:home) {
                        let frame = screen.frame
                        ratio = edge < 2 ? (frame.maxY-point.y)/frame.height : (point.x-frame.minX)/frame.width
                        contact=Contact(display:id,edge:edge,channel:channel)
                    }
                }
                let flags=NSEvent.modifierFlags.intersection([.control,.shift,.option,.command])
                let allowed=NSEvent.pressedMouseButtons==0 && (modifier==0 ||
                    (choices.indices.contains(modifier) && flags==choices[modifier]))
                if let destination=self.gate.sample(contact,at:point,now:ProcessInfo.processInfo.systemUptime,allowed:allowed) {
                    if let contact { action(destination, ["left","right","top","bottom"][contact.edge], ratio) }
                }
            }
        }
        timer=tick
        RunLoop.main.add(tick,forMode:.common)
    }
    func preview(home:Int, span:Double, display:String) {
        for bar in bars { bar.orderOut(nil) }
        bars=[]
        for screen in screens where Self.id(screen) == display {
            let layout = layouts[display] ?? Layout()
            let f=screen.frame, h=f.height*span/100, w=f.width*span/100
            for edge in layout.highlights(home:home) {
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
    @AppStorage("edgeModifier") var modifier=0
    @AppStorage("span") var span=50.0
    @AppStorage("delay") var dwell=350.0
    @AppStorage("cooldown") var cooldown=500.0
    @AppStorage("knock") var twice=false
    @AppStorage("interval") var interval=1000.0
    @AppStorage("repeat") var repeatSwitch=true
    let names: [String]
    @Binding var selected: String

    private var id:String { selected.isEmpty ? monitor.screens.first.map(EdgeMonitor.id) ?? "" : selected }
    private var layout:Binding<Layout> {
        Binding(get:{ monitor.layouts[id] ?? Layout() },set:{ monitor.layouts[id]=$0 })
    }
    private func edgeMenu(_ edge: Int) -> some View {
        let side = ["Left","Right","Top","Bottom"][edge]
        return VStack(spacing: 3) {
            Text(side).font(.caption).foregroundStyle(.secondary)
            Picker(side, selection: layout.channels[edge]) {
                Text("Off").tag(0)
                ForEach(1...3, id: \.self) { ch in
                    Text(ch == home ? "This Mac · inactive" : names[ch-1]).tag(ch).disabled(ch == home)
                }
            }.labelsHidden().controlSize(.small).frame(width: 116)
        }
    }

    private var ready:Bool {
        model.canArm(home)
    }
    var body: some View {
        Section("Screen edges") {
            if home==0 { Text("Choose this Mac’s channel first.").foregroundStyle(.secondary) }
            else if !ready { Text("Assign an edge to another channel to start switching.").foregroundStyle(.secondary) }
            if monitor.armed { Text("Turn off switching to change the layout.").foregroundStyle(.secondary) }
            Picker("Hold at the edge", selection:$modifier) {
                Text("No key required").tag(0)
                Text("Control").tag(1)
                Text("Shift").tag(2)
                Text("Option").tag(3)
                Text("Command").tag(4)
            }.disabled(monitor.armed || model.busy)
            Toggle("Rearm after the pointer returns", isOn: $repeatSwitch)
                .disabled(monitor.armed || model.busy)
        }
        Section("Display Layout") {
            Picker("Display",selection:Binding(get:{id},set:{selected=$0})) {
                ForEach(monitor.screens,id:\.self) { screen in Text(screen.localizedName).tag(EdgeMonitor.id(screen)) }
            }
            Toggle("Use this display",isOn:layout.enabled)
        }.disabled(monitor.armed || model.busy)
        Section("Active Area") {
            if home > 0 && layout.wrappedValue.channels.contains(home) {
                Text("Edges pointing to this Mac are inactive.").foregroundStyle(.secondary)
                Button("Clear those edges") {
                    layout.wrappedValue.channels = layout.wrappedValue.channels.map { $0 == home ? 0 : $0 }
                }.disabled(monitor.armed || model.busy)
            }
            if layout.wrappedValue.sample {
                Text("Sample only. Choose a destination below to use an edge.").foregroundStyle(.secondary)
            }
            let sides = layout.wrappedValue.highlights(home: home)
            let frame = monitor.screens.first { EdgeMonitor.id($0) == id }?.frame
            let aspect = min(3.5, max(0.55, (frame?.width ?? 16) / max(1, frame?.height ?? 9)))
            let w = min(200, 120 * aspect), h = min(120, 200 / aspect)
            let diagram = ZStack {
                RoundedRectangle(cornerRadius: 7).stroke(.secondary,lineWidth:2)
                Text("\(Int(span))%").font(.title2.monospacedDigit())
                ForEach(sides, id: \.self) { side in
                    Capsule().fill(Color.accentColor)
                        .frame(width:side < 2 ? 6 : w*span/100, height:side < 2 ? h*span/100 : 6)
                        .offset(x:side == 0 ? -w/2 : side == 1 ? w/2 : 0,
                                y:side == 2 ? -h/2 : side == 3 ? h/2 : 0)
                }
            }.frame(width:w,height:h)
            ViewThatFits(in:.horizontal) {
                VStack(spacing:8) {
                    edgeMenu(2)
                    HStack(spacing:12) { edgeMenu(0); diagram; edgeMenu(1) }
                    edgeMenu(3)
                }.fixedSize()
                VStack(spacing:8) {
                    HStack { edgeMenu(0); edgeMenu(2) }
                    diagram
                    HStack { edgeMenu(3); edgeMenu(1) }
                }
            }.disabled(!layout.wrappedValue.enabled).frame(maxWidth:.infinity).padding(.vertical,8)
            Slider(value:$span,in:10...100,step:5) { Text("Active length") }
                .onChange(of:span) { _, value in monitor.preview(home:home,span:value,display:id) }
            Button(layout.wrappedValue.sample ? "Preview all four edges" : "Preview active edges") {
                monitor.preview(home:home,span:span,display:id)
            }.disabled(sides.isEmpty)
        }.disabled(monitor.armed || model.busy)
        Section("Timing") {
            Slider(value:$dwell,in:50...1500,step:25) { Text("Delay · \(Int(dwell)) ms") }
            DisclosureGroup("Advanced Timing") {
            Slider(value:$cooldown,in:200...5000,step:100) { Text("Cooldown · \(Int(cooldown)) ms") }
            Toggle("Require two separate touches",isOn:$twice)
            if twice { Slider(value:$interval,in:200...5000,step:100) { Text("Second touch · \(Int(interval)) ms") } }
            }
        }.disabled(monitor.armed || model.busy)
    }
}

// Hide only the main window on the first launch, never on a menu-bar reopen.
struct LaunchWindow: NSViewRepresentable {
    let model: Switcher
    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async {
            guard let window = view.window else { return }
            model.launch(window)
        }
        return view
    }
    func updateNSView(_ view: NSView, context: Context) {}
}

struct LoginSetting: View {
    @ObservedObject var model:Switcher
    @State private var login = SMAppService.mainApp.status == .enabled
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
