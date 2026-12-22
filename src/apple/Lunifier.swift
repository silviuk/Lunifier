import SwiftUI
@MainActor final class Switcher: ObservableObject {
    @Published var history=[String]()
    @Published var logging=UserDefaults.standard.object(forKey:"logging") as? Bool ?? true {
        didSet { UserDefaults.standard.set(logging,forKey:"logging") }
    }
    @Published var status = "Choose a channel." {
        didSet {
            if logging {
                history.insert(Date().formatted(date:.omitted,time:.standard)+"  "+status,at:0)
                if history.count>60 { history.removeLast() }
            }
        }
    }
    @Published var armed=false
    func destination() -> String {
        (family==3 || slot==0 ? "All verified devices" : "Slot \(slot)")+" · Use the physical buttons to return."
    }
    let monitor=EdgeMonitor()
    @Published var request=0
    @Published var globalKeys=false
    @Published var family=UserDefaults.standard.object(forKey:"family") as? Int ?? 3 {
        didSet { UserDefaults.standard.set(family,forKey:"family"); status="Check your devices." }
    }
    @Published var slot=UserDefaults.standard.integer(forKey:"slot") {
        didSet { UserDefaults.standard.set(slot,forKey:"slot"); status="Check your devices." }
    }
    init() { UserDefaults.standard.removeObject(forKey:"kvm"); monitor.$armed.assign(to:&$armed); monitor.$shortcuts.assign(to:&$globalKeys) }
    @Published var busy = false
    func receiver(_ channel: Int) {
        guard !busy, (0...3).contains(channel) else { return }
        busy = true
        status = "Checking devices…"
        Task {
            let filter=Int32(family), selected=Int32(slot)
            let count = await Task.detached { lunifier_receiver(Int32(channel),filter,selected) }.value
            if count<=0 { monitor.stop() }
            switch count {
            case -3: status = "Device access failed. Check each device before retrying."
            case -2: status = "Connect only one receiver."
            case -1: status = "Check your connection and Input Monitoring access."
            case 0: status = "No verified devices. Wake them and try again."
            default:
                if filter==3 {
                    status = channel==0 ? "Verified devices · \(count)" : "Channel \(channel) requested on \(count) devices."
                } else {
                    status = (channel==0 ? "Verified slots · " : "Channel \(channel) sent to slots · ")+Desk.slots(count).map(String.init).joined(separator:", ")
                }
            }
            busy = false
        }
    }

}

@main struct LunifierApp: App {
    @StateObject private var control=Switcher()
    var body: some Scene {
        Window("Lunifier",id:"desk") {
            DeskView(control:control).frame(minWidth:440,minHeight:540)
        }
        MenuBarExtra("Lunifier", systemImage:"display.2") { Tray(control:control, monitor:control.monitor) }
    }
}

struct Tray: View {
    @ObservedObject var control:Switcher
    @ObservedObject var monitor:EdgeMonitor
    @Environment(\.openWindow) var open
    func show() {
        open(id:"desk")
        NSApp.activate(ignoringOtherApps:true)
    }
    var body: some View {
        Button("Show Lunifier") { show() }
        if monitor.armed { Button("Stop edge switching") { monitor.stop() } }
        Divider()
        ForEach(1...3,id:\.self) { ch in
            Button("Channel \(ch)…") { show(); control.request=ch }.disabled(control.busy)
        }
        Divider()
        Button("Quit Lunifier") { NSApp.terminate(nil) }.keyboardShortcut("q")
    }
}

struct DeskView: View {
    @AppStorage("appearance") private var theme = 0
    @AppStorage("home") private var home=0
    @AppStorage("label1") private var first=""
    @AppStorage("label2") private var second=""
    @AppStorage("label3") private var third=""
    @Environment(\.openWindow) private var open
    @ObservedObject var control: Switcher
    @State private var pending = 0
    @State private var asking = false
    private func title(_ i:Int) -> String {
        guard (1...3).contains(i) else { return "channel" }
        let name=String([first,second,third][i-1].prefix(32)).trimmingCharacters(in:.whitespacesAndNewlines)
        return name.isEmpty ? "Channel \(i)" : "\(i) · "+name
    }
    private func allowed(_ i:Int) -> Bool {
        !control.busy && Desk.allowed(i,home:home)
    }
    private func ask(_ i:Int) {
        guard !asking, allowed(i) else { return }
        control.monitor.stop()
        pending=i
        asking=true
    }
    private func confirm() {
        guard allowed(pending) else { return }
        control.receiver(pending)
    }
    private var connection: some View {
        Section {
                Picker("Connection",selection:$control.family) {
                    Text("Paired mouse or keyboard").tag(3)
                    Text("Any receiver").tag(0)
                    Text("Bolt").tag(1)
                    Text("Unifying").tag(2)
                }
                if control.family != 3 {
                Picker("Receiver slot",selection:$control.slot) {
                    Text("All verified slots").tag(0)
                    ForEach(1...6,id:\.self) { Text("Slot \($0)").tag($0) }
                }
                }
                Picker("This Mac",selection:$home) {
                    Text("Unset").tag(0)
                    ForEach(1...3,id:\.self) { Text(title($0)).tag($0) }
                }
                Button("Check devices") { control.receiver(0) }
        } header: { Text("Devices") } footer: {
            Text("Switch locally using the channels on your mouse or keyboard.")
        }.disabled(control.busy || control.armed)
    }
    private var channels: some View {
        Section("Your desk") {
            ForEach(1...3,id:\.self) { i in
                Button { ask(i) } label: {
                    HStack {
                        Image(systemName:"display")
                        Text(title(i)).font(.headline)
                        Spacer()
                        if i==home { Text("This Mac") }
                        else { Image(systemName:"arrow.right").accessibilityHidden(true) }
                    }.padding(.vertical,9).contentShape(Rectangle())
                }.disabled(!allowed(i)).keyboardShortcut(KeyEquivalent(Character(String(i))),modifiers:[.control,.option])
            }
            if control.busy { ProgressView() }
            Label(control.status,systemImage:"info.circle")
                .foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
        }
    }
    private var preferences: some View {
        Section {
            LoginSetting(model:control)
            Toggle("Global shortcuts · Control + Option + 1, 2, 3",isOn:Binding(get:{ control.globalKeys },set:{ enable in
                let model=control
                let show=open
                model.monitor.setKeys(enable) { channel in
                    guard !model.busy else { return }
                    show(id:"desk")
                    NSApp.activate(ignoringOtherApps:true)
                    model.request=channel
                }
                control.status=control.monitor.shortcuts ? "Shortcuts enabled." : enable ? "Shortcut unavailable." : "Shortcuts off."
            }))
            Picker("Appearance",selection:$theme) {
                Text("System").tag(0)
                Text("Light").tag(1)
                Text("Dark").tag(2)
            }
            DisclosureGroup("Channel names") {
                TextField("Channel 1",text:$first)
                TextField("Channel 2",text:$second)
                TextField("Channel 3",text:$third)
            }
            DisclosureGroup("Diagnostics") {
                Toggle("Record this session",isOn:$control.logging)
                Button("Copy log") {
                    let text=control.history.joined(separator:"\n")
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text,forType:.string)
                }.disabled(control.history.isEmpty)
                Button("Clear") { control.history=[] }
                ForEach(Array(control.history.enumerated()),id:\.offset) { line in Text(line.element).font(.caption.monospaced()) }
            }
            Link("Lunifier 3 · Preview 5 · GitHub and support",destination:URL(string:"https://github.com/silviuk/Lunifier")!)
        }
    }
    var body: some View {
        NavigationStack {
            Form {
                connection
                channels
                EdgeSettings(model:control,monitor:control.monitor,home:home)
                preferences
            }.formStyle(.grouped).navigationTitle("Lunifier")
            .confirmationDialog("Switch to "+title(pending)+"?",isPresented:$asking,titleVisibility:.visible) {
                Button("Switch to "+title(pending)) { confirm() }
                Button("Cancel",role:.cancel) {}
            } message: { Text(control.destination()) }
            .onDisappear { control.monitor.stop() }
            .onChange(of:control.request,initial:true) { _,i in
                if i>0 { control.request=0; ask(i) }
            }
        }.preferredColorScheme(theme==0 ? nil : (theme==1 ? .light : .dark))
    }
}
