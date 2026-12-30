import SwiftUI
import AppKit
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
    @AppStorage("home") private var home = 0
    var body: some Scene {
        Window("Lunifier",id:"desk") {
            DeskView(control:control).frame(minWidth:540,minHeight:440)
        }
        .defaultSize(width: 880, height: 680)
        .windowResizability(.contentMinSize)
        .commands {
            CommandMenu("Channels") {
                ForEach(1...3, id: \.self) { i in
                    Button("Switch to Channel \(i)…") { control.request = i }
                        .keyboardShortcut(KeyEquivalent(Character(String(i))), modifiers: [.control, .option])
                        .disabled(control.busy || i == home)
                }
            }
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

enum Pane: String, CaseIterable, Identifiable {
    case dashboard = "Dashboard"
    case edges = "Screen Edges"
    case settings = "Settings"
    case diagnostics = "Diagnostics"

    var id: Self { self }
    var symbol: String {
        switch self {
        case .dashboard: "rectangle.grid.2x2"
        case .edges: "display.2"
        case .settings: "gearshape"
        case .diagnostics: "waveform.path.ecg"
        }
    }
}

struct DeskView: View {
    @State private var selection: Pane? = .dashboard
    @State private var displayID = ""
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
        Section("Devices") {
            Picker("Connection", selection: $control.family) {
                Text("Paired mouse or keyboard").tag(3)
                Text("Any receiver").tag(0)
                Text("Bolt").tag(1)
                Text("Unifying").tag(2)
            }
            if control.family != 3 {
                Picker("Receiver slot", selection: $control.slot) {
                    Text("All verified slots").tag(0)
                    ForEach(1...6, id: \.self) { Text("Slot \($0)").tag($0) }
                }
            }
            HStack {
                if control.busy { ProgressView().controlSize(.small) }
                Text(control.status).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer()
                Button("Check Devices") { control.receiver(0) }
            }
        }.disabled(control.busy || control.armed)
    }

    private var channels: some View {
        Section("Easy-Switch") {
            Picker("This Mac", selection: $home) {
                Text("Choose a channel").tag(0)
                ForEach(1...3, id: \.self) { Text(title($0)).tag($0) }
            }.disabled(control.busy || control.armed)
            ForEach(1...3, id: \.self) { i in
                if i == home {
                    HStack {
                        Label(title(i), systemImage: "desktopcomputer").fontWeight(.medium)
                        Spacer()
                        Label("This Mac", systemImage: "checkmark.circle.fill")
                    }.foregroundStyle(Color.accentColor).padding(.vertical, 5)
                } else {
                    Button { ask(i) } label: {
                        HStack {
                            Label(title(i), systemImage: "display")
                            Spacer()
                            Label("Switch", systemImage: "arrow.right.circle").foregroundStyle(Color.accentColor)
                        }.padding(.vertical, 5).contentShape(Rectangle())
                    }.buttonStyle(.plain).disabled(!allowed(i))
                }
            }
            Button { selection = .edges } label: {
                HStack {
                    Label("Screen Edges", systemImage: Pane.edges.symbol)
                    Spacer()
                    Text(control.armed ? "On" : "Off").foregroundStyle(.secondary)
                    Image(systemName: "chevron.right").foregroundStyle(.tertiary)
                }.contentShape(Rectangle())
            }.buttonStyle(.plain)
        }
    }

    private var preferences: some View {
        Section("General") {
            LoginSetting(model:control)
            Toggle("Global shortcuts (⌃⌥1, 2, 3)",isOn:Binding(get:{ control.globalKeys },set:{ enable in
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
        }
        Section("Channel Names") {
            TextField("Channel 1", text: $first, prompt: Text("Optional"))
            TextField("Channel 2", text: $second, prompt: Text("Optional"))
            TextField("Channel 3", text: $third, prompt: Text("Optional"))
        }
        Text(control.status).foregroundStyle(.secondary)
    }

    private var diagnostics: some View {
        Section("Activity Log") {
            Toggle("Record this session", isOn: $control.logging)
            HStack {
                Button("Copy Log") {
                    let text = control.history.joined(separator: "\n")
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text, forType: .string)
                }
                Button("Clear") { control.history.removeAll() }
            }.disabled(control.history.isEmpty)
            if control.history.isEmpty {
                Text("No activity yet. Check your devices on the dashboard to get started.")
                    .foregroundStyle(.secondary)
            }
            ForEach(Array(control.history.enumerated()), id: \.offset) { line in
                Text(line.element).font(.caption.monospaced()).textSelection(.enabled)
            }
        }
        Section("About") {
            LabeledContent("Lunifier", value: "3.0 Preview 9")
            Link("GitHub and Support", destination: URL(string:"https://github.com/silviuk/Lunifier")!)
        }
    }

    #if DEBUG
    @MainActor private func capturePages(_ folder: String) async {
        try? await Task.sleep(for: .seconds(1))
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.canBecomeMain }),
              let view = window.contentView else { exit(2) }
        let output = URL(fileURLWithPath: folder, isDirectory: true)
        for width in [880, 600] {
            window.setContentSize(NSSize(width: CGFloat(width), height: 660))
            for item in Pane.allCases {
                selection = item
                try? await Task.sleep(for: .milliseconds(500))
                view.layoutSubtreeIfNeeded()
                guard pane == item, view.bounds.width >= 530,
                      let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(3) }
                view.cacheDisplay(in: view.bounds, to: bitmap)
                guard let png = bitmap.representation(using: .png, properties: [:]) else { exit(4) }
                do {
                    try png.write(to: output.appendingPathComponent("\(item)-\(width).png"))
                } catch { exit(5) }
            }
        }
        exit(0)
    }
    #endif

    private var pane: Pane { selection ?? .dashboard }

    var body: some View {
        NavigationSplitView {
            List(Pane.allCases, selection: $selection) { item in
                Label(item.rawValue, systemImage: item.symbol).tag(item)
            }
            .listStyle(.sidebar)
            .navigationTitle("Lunifier")
            .navigationSplitViewColumnWidth(min: 154, ideal: 190, max: 250)
        } detail: {
            Form {
                switch pane {
                case .dashboard:
                    channels
                    connection
                case .edges:
                    EdgeSettings(model: control, monitor: control.monitor, home: home, selected: $displayID)
                case .settings: preferences
                case .diagnostics: diagnostics
                }
            }
            .formStyle(.grouped)
            .id(pane)
            .navigationTitle(pane.rawValue)
            .frame(minWidth: 380)
        }
        #if DEBUG
        .task {
            if let folder = ProcessInfo.processInfo.environment["LUNIFIER_UI_CHECK"] {
                await capturePages(folder)
            }
        }
        #endif
        .preferredColorScheme(theme == 0 ? nil : (theme == 1 ? .light : .dark))
        .confirmationDialog("Switch to "+title(pending)+"?", isPresented: $asking, titleVisibility: .visible) {
            Button("Switch to "+title(pending)) { confirm() }
            Button("Cancel", role: .cancel) {}
        } message: { Text(control.destination()) }
        .onDisappear { control.monitor.stop() }
        .onChange(of: control.request, initial: true) { _, i in
            if i > 0 { control.request = 0; ask(i) }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didChangeScreenParametersNotification)) { _ in
            control.monitor.stop()
            control.monitor.screens = NSScreen.screens
            displayID = ""
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.willSleepNotification)) { _ in
            control.monitor.stop()
        }
    }
}
