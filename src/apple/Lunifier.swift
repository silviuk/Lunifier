import SwiftUI
import AppKit
import Combine
struct DeviceLine: Identifiable, Sendable {
    let id = UUID()
    let name: String
    let detail: String
    let slot: Int32
    let channel: Int32
}

// The synchronous C callback only accesses this collector on the scan worker.
private actor DeviceQueue {
    static let shared = DeviceQueue()
    func run(_ channel:Int32, _ family:Int32, _ slot:Int32, _ origin:UInt64=0, _ source:Int32=0) -> (Int32,[DeviceLine]) {
        ScanReport.run(channel,family,slot,origin,source)
    }
}

private final class ScanReport {
    var rows = [DeviceLine]()
    static func run(_ channel: Int32, _ family: Int32, _ slot: Int32, _ origin:UInt64, _ source:Int32) -> (Int32, [DeviceLine]) {
        let report = ScanReport()
        let context = Unmanaged.passUnretained(report).toOpaque()
        let count = lunifier_receiver(channel, family, slot, { ptr, name, kind, slot, result, activeHost in
            guard let ptr, let name, let kind else { return }
            let report = Unmanaged<ScanReport>.fromOpaque(ptr).takeUnretainedValue()
            guard result > 0 else { return }
            report.rows.append(DeviceLine(name:String(cString:name),detail:String(cString:kind),slot:slot,channel:activeHost))
        }, context, origin, source)
        return (count, report.rows)
    }
}

@MainActor final class Switcher: ObservableObject {
    @Published var devices = [DeviceLine]()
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
        (family>=3 || slot==0 ? "All verified devices" : "Slot \(slot)")+" · Use the physical buttons to return."
    }
    let sync = SyncLink()
    let monitor=EdgeMonitor()
    @Published var request=0
    @Published var globalKeys=false
    @Published var family=UserDefaults.standard.object(forKey:"family") as? Int ?? 4 {
        didSet { UserDefaults.standard.set(family,forKey:"family"); devices=[]; status="Check your devices."; updateWatch() }
    }
    @Published var slot=UserDefaults.standard.integer(forKey:"slot") {
        didSet { UserDefaults.standard.set(slot,forKey:"slot"); devices=[]; status="Check your devices."; updateWatch() }
    }
    @Published var thumb = UserDefaults.standard.integer(forKey:"thumbCycle") {
        didSet { UserDefaults.standard.set(thumb,forKey:"thumbCycle"); updateWatch() }
    }
    func homeChanged() { updateWatch() }
    @Published var follow = UserDefaults.standard.bool(forKey:"follow") {
        didSet { UserDefaults.standard.set(follow,forKey:"follow"); updateWatch() }
    }
    private static weak var current: Switcher?
    private let watcher = DispatchQueue(label:"Lunifier.EasySwitch",qos:.utility)
    private var watchID:Int32 = 0
    private var watchBlocked = false
    private var sleeping = false
    private var quietUntil:TimeInterval = 0
    private func updateWatch() {
        watchID = lunifier_reset_watch()
        let destination=Desk.nextChannel(thumb,home:UserDefaults.standard.integer(forKey:"home"))
        let options:Int32=(follow ? 1 : 0) | (destination>0 ? 2 : 0)
        guard launched, options != 0, !watchBlocked, !sleeping, (0...4).contains(family), family>=3 || slot==0 else { return }
        Self.current = self
        let filter=Int32(family), generation=watchID
        watcher.async {
            lunifier_watch(generation,filter,options) { token, origin, source, target in
                let received=ProcessInfo.processInfo.systemUptime
                DispatchQueue.main.async {
                    guard let model=Switcher.current, token==model.watchID, !model.busy,
                          !model.monitor.paused, received>=model.quietUntil,
                          ProcessInfo.processInfo.systemUptime-received<0.75,
                          Int(target) != UserDefaults.standard.integer(forKey:"home") else { return }
                    if target == -1 {
                        let home = UserDefaults.standard.integer(forKey:"home")
                        let next = Desk.nextChannel(model.thumb,home:home)
                        if next != 0 { model.receiver(next,thumbPress:true) }
                    } else { model.receiver(Int(target),origin:origin,source:source) }
                }
            }
        }
    }
    private func blockWatch(_ blocked:Bool) {
        watchBlocked=blocked
        updateWatch()
    }
    private var observers = Set<AnyCancellable>()
    private var launched = false
    init() {
        UserDefaults.standard.removeObject(forKey:"kvm")
        monitor.objectWillChange.sink { [weak self] _ in self?.objectWillChange.send() }.store(in:&observers)
        monitor.$armed.assign(to:&$armed)
        monitor.$shortcuts.assign(to:&$globalKeys)
        sync.suppressEdges = { [weak monitor = self.monitor] in monitor?.guardArrival() }
        // Keep the safety observers alive even when only the menu bar is visible.
        let workspace = NSWorkspace.shared.notificationCenter
        for event in [NSWorkspace.sessionDidResignActiveNotification, NSWorkspace.screensDidSleepNotification,
                      NSWorkspace.willSleepNotification] {
            workspace.publisher(for:event).receive(on:DispatchQueue.main)
                .sink { [weak self] _ in
                    guard let self else { return }
                    if event==NSWorkspace.sessionDidResignActiveNotification { self.blockWatch(true) }
                    else { self.sleeping=true; self.updateWatch() }
                    self.pause()
                }.store(in:&observers)
        }
        workspace.publisher(for:NSWorkspace.screensDidWakeNotification)
            .receive(on:DispatchQueue.main).sink { [weak self] _ in
                self?.sleeping=false
                self?.updateWatch()
            }.store(in:&observers)
        DistributedNotificationCenter.default().publisher(for:Notification.Name("com.apple.screenIsLocked"))
            .receive(on:DispatchQueue.main).sink { [weak self] _ in self?.blockWatch(true); self?.pause() }.store(in:&observers)
        workspace.publisher(for:NSWorkspace.sessionDidBecomeActiveNotification)
            .receive(on:DispatchQueue.main).sink { [weak self] _ in self?.blockWatch(false) }.store(in:&observers)
        DistributedNotificationCenter.default().publisher(for:Notification.Name("com.apple.screenIsUnlocked"))
            .receive(on:DispatchQueue.main).sink { [weak self] _ in self?.blockWatch(false) }.store(in:&observers)
        NotificationCenter.default.publisher(for:NSApplication.willTerminateNotification).sink { [weak self] _ in
            self?.blockWatch(true)
            let done=DispatchSemaphore(value:0)
            self?.watcher.async { done.signal() }
            _ = done.wait(timeout:.now()+0.5)
        }.store(in:&observers)
        NotificationCenter.default.publisher(for:NSApplication.didChangeScreenParametersNotification)
            .receive(on:DispatchQueue.main).sink { [weak self] _ in
                guard let self else { return }
                self.pause()
                self.monitor.screens = NSScreen.screens
            }.store(in:&observers)
    }
    @Published private(set) var pauseID = UUID()
    private func pause() {
        pauseID = UUID()
        monitor.stop()
        sync.stop()
        request = 0
        status = "Check your displays before turning switching back on."
    }
    func canArm(_ home: Int) -> Bool {
        Desk.canArm(home:home, displays:monitor.screens.map(EdgeMonitor.id), layouts:monitor.layouts)
    }
    func arm(_ home: Int) {
        guard !busy, !monitor.armed, canArm(home) else { return }
        let prefs = UserDefaults.standard
        func value(_ key:String, _ fallback:Double, _ range:ClosedRange<Double>) -> Double {
            let number = prefs.double(forKey:key)
            return range.contains(number) ? number : fallback
        }
        let rearm = prefs.object(forKey:"repeat") as? Bool ?? true
        monitor.start(home:home,span:value("span",50,10...100),dwell:value("delay",350,50...1500),
                      cooldown:value("cooldown",500,200...5000),twice:prefs.bool(forKey:"knock"),
                      interval:value("interval",1000,200...5000)) { [weak self] channel, edge, ratio in
            guard let self, !self.busy else { return }
            if !rearm { self.monitor.stop() }
            self.receiver(channel, edge:edge, ratio:ratio)
        }
    }
    weak var deskWindow: NSWindow?
    func launch(_ window:NSWindow) {
        deskWindow = window
        guard !launched, ProcessInfo.processInfo.environment["LUNIFIER_UI_CHECK"] == nil else { return }
        launched = true
        updateWatch()
        let prefs = UserDefaults.standard
        let home = prefs.integer(forKey:"home")
        if prefs.bool(forKey:"resume") { arm(home) }
        if prefs.bool(forKey:"minimized") && (1...3).contains(home) && request == 0 {
            window.orderOut(nil)
        }
    }
    private var refreshing = false
    private var keepResult=false
    func refresh() async {
        guard !busy, !refreshing, !monitor.paused, deskWindow?.isVisible == true,
              ProcessInfo.processInfo.environment["LUNIFIER_UI_CHECK"] == nil else { return }
        refreshing = true
        defer { refreshing = false }
        let filter=family, selected=slot
        let (_,rows) = await DeviceQueue.shared.run(0,Int32(filter),Int32(selected))
        guard !busy, family == filter, slot == selected, !Task.isCancelled else { return }
        devices = rows
        let message = rows.isEmpty ? "Wake your devices or check Input Monitoring." : "Ready"
        if !keepResult && status != message { status = message }
    }
    @Published var busy = false
    func receiver(_ channel: Int, edge:String = "manual", ratio:Double = 0.5, origin:UInt64=0, source:Int32=0, thumbPress:Bool=false) {
        guard !busy, (0...3).contains(channel), (0...4).contains(family), (0...6).contains(slot) else { return }
        busy = true
        if channel != 0 { quietUntil=ProcessInfo.processInfo.systemUptime+1.2 }
        keepResult = channel != 0
        monitor.paused = true
        let session = sync.generation, share = sync.share
        status = "Checking devices…"
        Task {
            let filter=Int32(family), selected=Int32(slot)
            let (count, rows) = await DeviceQueue.shared.run(Int32(channel),filter,selected,origin,source)
            // If a previously verified slot slept during this switch, keep local
            // successes but never authorize a partial clipboard transfer.
            let missing = origin == 0 && channel > 0 && devices.contains { prior in
                !rows.contains { $0.detail == prior.detail && $0.slot == prior.slot && $0.name == prior.name }
            }
            if !thumbPress && origin == 0 && channel > 0 && count > 0 && !missing && sync.generation == session {
                sync.switched(channel, edge:edge, ratio:ratio, sharing:share)
            }
            devices = rows
            // A sleeping receiver slot must not turn off automatic rearming.
            monitor.paused = false
            switch missing && count > 0 ? -3 : count {
            case -3: status = "Some devices may have switched. Check each device before retrying."
            case -2: status = "Connect only one receiver."
            case -1: status = "Check your connection and Input Monitoring access."
            case 0: status = "No verified devices. Wake them and try again."
            default:
                if filter>=3 {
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
    @Environment(\.openWindow) private var open
    @AppStorage("home") private var home = 0
    var body: some Scene {
        WindowGroup("Lunifier", id:"desk", for:String.self) { _ in
            DeskView(control:control).frame(minWidth:540,minHeight:440)
                .background(LaunchWindow(model:control))
        } defaultValue: { "main" }
        .defaultSize(width: 880, height: 680)
        .windowResizability(.contentMinSize)
        .commands {
            CommandGroup(replacing:.newItem) {}
            CommandMenu("Channels") {
                ForEach(1...3, id: \.self) { i in
                    Button("Switch to Channel \(i)…") {
                        if let window = control.deskWindow { window.makeKeyAndOrderFront(nil) }
                        else { open(id:"desk",value:"main") }
                        control.request = i
                    }
                        .keyboardShortcut(KeyEquivalent(Character(String(i))), modifiers: [.control, .option])
                        .disabled(control.busy || i == home)
                }
            }
        }
        MenuBarExtra("Lunifier", systemImage:control.armed ? "checkmark.circle.fill" : "pause.circle") { Tray(control:control, monitor:control.monitor, sync:control.sync) }
    }
}

struct Tray: View {
    @AppStorage("home") private var home = 0
    @ObservedObject var control:Switcher
    @ObservedObject var monitor:EdgeMonitor
    @ObservedObject var sync:SyncLink
    @Environment(\.openWindow) var open
    func show() {
        if let window = control.deskWindow { window.makeKeyAndOrderFront(nil) }
        else { open(id:"desk",value:"main") }
        NSApp.activate(ignoringOtherApps:true)
    }
    var body: some View {
        Button("Show Lunifier") { show() }
        Divider()
        Toggle("Edge Switching", isOn:Binding(get:{monitor.armed},set:{ on in
            if on { control.arm(home) } else { monitor.stop() }
        })).disabled(control.busy || (!monitor.armed && !control.canArm(home)))
        if sync.active { Button("Disconnect Bluetooth sync") { sync.stop() } }
        Divider()
        ForEach(1...3,id:\.self) { ch in
            let label = UserDefaults.standard.string(forKey:"label\(ch)") ?? ""
            Button(Desk.channelName(ch,label:label)) {
                if UserDefaults.standard.object(forKey:"confirmManual") as? Bool ?? true {
                    show()
                    control.request = ch
                } else {
                    if !(UserDefaults.standard.object(forKey:"repeat") as? Bool ?? true) { monitor.stop() }
                    control.receiver(ch)
                }
            }.disabled(control.busy || home == ch || monitor.paused)
        }
        Divider()
        Button("Quit Lunifier") { NSApp.terminate(nil) }.keyboardShortcut("q")
    }
}

enum Pane: String, CaseIterable, Identifiable {
    static var visible: [Pane] {
        let hide = CommandLine.arguments.contains("--no-btsync") ||
            ProcessInfo.processInfo.environment["LUNIFIER_NO_BTSYNC"] == "1"
        return allCases.filter { !hide || $0 != .sync }
    }
    case dashboard = "Dashboard"
    case edges = "Screen Edges"
    case sync = "Bluetooth Sync"
    case settings = "Settings"
    case diagnostics = "Diagnostics"

    var id: Self { self }
    var symbol: String {
        switch self {
        case .dashboard: "rectangle.grid.2x2"
        case .edges: "display.2"
        case .sync: "antenna.radiowaves.left.and.right"
        case .settings: "gearshape"
        case .diagnostics: "waveform.path.ecg"
        }
    }
}

struct DeskView: View {
    @Environment(\.colorScheme) private var colorScheme
    @State private var selection: Pane? = .dashboard
    @State private var displayID = ""
    @AppStorage("appearance") private var theme = 0
    @AppStorage("home") private var home=0
    @AppStorage("label1") private var first=""
    @AppStorage("label2") private var second=""
    @AppStorage("label3") private var third=""
    @Environment(\.openWindow) private var open
    @ObservedObject var control: Switcher
    @AppStorage("confirmManual") private var confirmManual = true
    @AppStorage("resume") private var resume = false
    @AppStorage("minimized") private var minimized = false
    @AppStorage("keysEnabled") private var keysEnabled = false
    @AppStorage("repeat") private var persistentEdges = true
    @State private var side = 1
    @State private var destination = 2
    @State private var pending = 0
    @State private var asking = false
    private func title(_ i:Int) -> String {
        guard (1...3).contains(i) else { return "channel" }
        return Desk.channelName(i,label:[first,second,third][i-1])
    }
    private func allowed(_ i:Int) -> Bool {
        !control.busy && Desk.allowed(i,home:home)
    }
    private func ask(_ i:Int) {
        guard !asking, allowed(i) else { return }
        pending=i
        if !confirmManual { confirm(); return }
        control.monitor.paused = true
        asking=true
    }
    private func confirm() {
        guard allowed(pending) else { return }
        if !persistentEdges { control.monitor.stop() }
        control.receiver(pending)
    }
    private var connection: some View {
        Section("Devices") {
            DisclosureGroup(control.family == 4 ? "Connection · Automatic" : "Connection · Custom") {
            Picker("Connection", selection: $control.family) {
                Text("All supported Logitech devices").tag(4)
                Text("Paired mouse or keyboard").tag(3)
                Text("Any receiver").tag(0)
                Text("Bolt").tag(1)
                Text("Unifying").tag(2)
            }
            .disabled(control.armed)
            if control.family < 3 {
                Picker("Receiver slot", selection: $control.slot) {
                    Text("All verified slots").tag(0)
                    ForEach(1...6, id: \.self) { Text(["①","②","③","④","⑤","⑥"][$0-1]).tag($0) }
                }
                .disabled(control.armed)
            }
            }
            Toggle("Follow Easy-Switch",isOn:$control.follow)
                .disabled(control.busy || (control.family<3 && control.slot != 0))
            Text(control.family<3 && control.slot != 0 ? "Choose all verified slots to follow Easy-Switch." :
                "Press a supported channel key to switch your other devices. Use matching channels on each computer.")
                .font(.callout).foregroundStyle(.secondary)
            ForEach(control.devices) { device in
                HStack {
                    if let url = Bundle.main.url(forResource:device.detail.lowercased(),withExtension:"svg",subdirectory:"marks"),
                       let mark = NSImage(contentsOf:url) {
                        Image(nsImage:mark).resizable().scaledToFit().frame(width:24,height:24).accessibilityLabel(device.detail)
                    } else { Text(device.detail) }
                    Text(device.name)
                    Spacer()
                    if device.channel > 0 {
                        Text("Channel \(device.channel)").font(.system(.body, design:.rounded, weight:.semibold))
                            .padding(.horizontal,8).padding(.vertical,4)
                            .background(.quaternary, in:RoundedRectangle(cornerRadius:6))
                            .accessibilityLabel("Easy-Switch channel \(device.channel)")
                    }
                }.help(device.slot > 0 ? "\(device.detail) · Receiver slot \(device.slot)" : device.detail)
            }
            HStack {
                if control.busy { ProgressView().controlSize(.small) }
                Text(control.status).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer()
                Button("Check Devices") { control.receiver(0) }
            }
        }.disabled(control.busy)
        .task {
            while !Task.isCancelled {
                await control.refresh()
                do { try await Task.sleep(for:.seconds(12)) } catch { break }
            }
        }
    }

    private var channels: some View {
        Section("Easy-Switch") {
            Picker("This Mac", selection: $home) {
                Text("Choose a channel").tag(0)
                ForEach(1...3, id: \.self) { Text(title($0)).tag($0) }
            }.disabled(control.busy || control.armed)
            DisclosureGroup("Rename Channels") {
                TextField("Channel 1", text:$first)
                TextField("Channel 2", text:$second)
                TextField("Channel 3", text:$third)
            }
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

        }
    }

    private func configureKeys(_ enable: Bool) {
        let model = control
        let show = open
        model.monitor.setKeys(enable) { [weak model] channel in
            guard let model, !model.busy else { return }
            if let window = model.deskWindow { window.makeKeyAndOrderFront(nil) }
            else { show(id:"desk",value:"main") }
            NSApp.activate(ignoringOtherApps:true)
            model.request=channel
        }
        keysEnabled = model.monitor.shortcuts
        model.status = keysEnabled ? "Shortcuts enabled." : enable ? "Shortcut unavailable." : "Shortcuts off."
    }

    @ViewBuilder private var preferences: some View {
        Section("Startup") {
            LoginSetting(model:control)
            Toggle("Start in the menu bar", isOn:$minimized)
            Toggle("Enable configured edges on launch", isOn:$resume)
            Text("Closing the window keeps Lunifier in the menu bar. Choose Quit Lunifier to stop it.")
                .foregroundStyle(.secondary)
        }
        Section("Mouse") {
            Picker("Thumb button",selection:$control.thumb) {
                Text("Off").tag(0)
                Text("1 ↔ 2").tag(1)
                Text("1 ↔ 3").tag(2)
                Text("2 ↔ 3").tag(3)
                Text("1 → 2 → 3 → 1").tag(4)
            }.disabled(control.busy || (control.family<3 && control.slot != 0))
            Text(control.family<3 && control.slot != 0 ? "Choose all verified slots to switch together." :
                control.thumb != 0 && Desk.nextChannel(control.thumb,home:home)==0 ? "Include this Mac’s channel in the cycle." :
                "Click the gesture button to switch your mouse and keyboard together. Choose the same cycle on each computer. Other mouse software may still run its gesture.")
                .font(.callout).foregroundStyle(.secondary)
        }
        Section("General") {
            Toggle("Confirm manual switches", isOn: $confirmManual)
            Toggle("Global shortcuts (⌃⌥1, 2, 3)", isOn: Binding(get: { control.globalKeys }, set: configureKeys))
            Picker("Appearance",selection:$theme) {
                Text("System").tag(0)
                Text("Light").tag(1)
                Text("Dark").tag(2)
            }
        }

        VStack(spacing:6) {
            // Use the bundled artwork directly. Looking up the Launch Services icon
            // while SwiftUI lays out Settings can block the main thread.
            if let url = Bundle.main.url(forResource:colorScheme == .dark ? "lunifier-dark" : "lunifier-light",
                                         withExtension:"svg", subdirectory:"marks"),
               let mark = NSImage(contentsOf:url) {
                Image(nsImage:mark).resizable().frame(width:64,height:64).accessibilityHidden(true)
            }
            Text("Lunifier 3.0 RC12").font(.headline)
            Text("Silviu Vlasceanu · MIT License").foregroundStyle(.secondary)
            Link("Lunifier website", destination:URL(string:"https://silviuk.github.io/Lunifier/")!)
        }.frame(maxWidth:.infinity).padding(.vertical,10)
    }

    @ViewBuilder private var diagnostics: some View {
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

    }

    @MainActor private func capturePages(_ folder: String) async {
        try? await Task.sleep(for: .seconds(1))
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.canBecomeMain }),
              let view = window.contentView else { exit(2) }
        let output = URL(fileURLWithPath: folder, isDirectory: true)
        let expected: NSAppearance.Name = output.lastPathComponent == "DarkAqua" ? .darkAqua : .aqua
        func sidebar(in parent: NSView) -> NSTableView? {
            if let table = parent as? NSTableView, table.numberOfRows == Pane.visible.count,
               !table.isHiddenOrHasHiddenAncestor, !table.visibleRect.isEmpty { return table }
            for child in parent.subviews {
                if let table = sidebar(in: child) { return table }
            }
            return nil
        }
        for width in [880, 600] {
            window.setContentSize(NSSize(width: CGFloat(width), height: 660))
            for (index,item) in Pane.visible.enumerated() {
                guard let list = sidebar(in: view) else { print("Missing visible sidebar"); exit(7) }
                list.selectRowIndexes(IndexSet(integer:index), byExtendingSelection:false)
                try? await Task.sleep(for: .milliseconds(500))
                view.layoutSubtreeIfNeeded()
                guard view.effectiveAppearance.bestMatch(from:[.aqua,.darkAqua]) == expected else {
                    print("Unexpected appearance", view.effectiveAppearance.name)
                    exit(6)
                }
                guard pane == item, list.selectedRow == index, view.bounds.width >= 530,
                      let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(3) }
                // Capture only our own view. A screen recording prompt would block unattended tests.
                let file = output.appendingPathComponent("\(item)-\(width).png")
                FileHandle.standardError.write(Data("Checking \(expected.rawValue) \(file.lastPathComponent)\n".utf8))
                view.effectiveAppearance.performAsCurrentDrawingAppearance {
                    view.cacheDisplay(in: view.bounds, to: bitmap)
                }
                guard let png = bitmap.representation(using: .png, properties: [:]) else { exit(4) }
                do {
                    try png.write(to: file)
                } catch { exit(5) }
            }
        }
        exit(0)
    }

    @ViewBuilder private var setup: some View {
        if let screen = control.monitor.screens.first, !control.armed,
           control.monitor.layouts.values.allSatisfy({ $0.sample }) {
            Section("Set Up Your First Edge") {
                if home == 0 { Text("Choose this Mac’s channel under Easy-Switch first.") }
                else {
                    Picker("Edge on \(screen.localizedName)", selection:$side) {
                        ForEach(0..<4, id:\.self) { Text(["Left","Right","Top","Bottom"][$0]).tag($0) }
                    }
                    Picker("Switch to",selection:$destination) {
                        ForEach(1...3,id:\.self) { Text(title($0)).tag($0).disabled($0 == home) }
                    }
                    Button("Assign Edge") {
                        var layout = Layout()
                        layout.channels[side] = destination
                        control.monitor.layouts[EdgeMonitor.id(screen)] = layout
                        displayID = EdgeMonitor.id(screen)
                        selection = .edges
                    }.disabled(destination == home || control.busy)
                }
            }.onChange(of:home,initial:true) { _, value in
                if destination == value { destination = value == 1 ? 2 : 1 }
            }
        }
    }

    private var pane: Pane { selection ?? .dashboard }

    var body: some View {
        NavigationSplitView {
            List(Pane.visible, selection: $selection) { item in
                Label(item.rawValue, systemImage: item.symbol).tag(item)
            }
            .listStyle(.sidebar)
            .navigationTitle("Lunifier")
            .navigationSplitViewColumnWidth(min: 154, ideal: 190, max: 250)
        } detail: {
            Form {
                switch pane {
                case .dashboard:
                    Section {
                        Toggle("Edge Switching", isOn:Binding(get:{control.armed},set:{ on in
                            if on { control.arm(home) } else { control.monitor.stop() }
                        })).toggleStyle(.switch).disabled(control.busy || (!control.armed && !control.canArm(home)))
                        Button("Configure Screen Edges…") { selection = .edges }
                    }
                    channels
                    setup
                    connection
                case .edges:
                    EdgeSettings(model: control, monitor: control.monitor, home: home, names: (1...3).map(title), selected: $displayID)
                case .sync: SyncSettings(link:control.sync, home:home, names:(1...3).map(title))
                case .settings: preferences
                case .diagnostics: diagnostics
                }
            }
            .formStyle(.grouped)
            .id(pane)
            .navigationTitle(pane.rawValue)
            .navigationSubtitle(control.armed ? (control.busy || asking ? "Paused" : "Edge switching active") : "Edge switching off")
            .frame(minWidth: 380, maxWidth: .infinity)
        }
        .task {
            if let folder = ProcessInfo.processInfo.environment["LUNIFIER_UI_CHECK"] {
                await capturePages(folder)
            }
        }
        .preferredColorScheme(theme == 0 ? nil : (theme == 1 ? .light : .dark))
        .confirmationDialog("Switch to "+title(pending)+"?", isPresented: $asking, titleVisibility: .visible) {
            Button("Switch to "+title(pending)) { confirm() }
            Button("Cancel", role: .cancel) {}
        } message: { Text(control.destination()) }
        .onChange(of:home) { _,_ in control.sync.stop(); control.homeChanged() }
        .onAppear { if keysEnabled && !control.monitor.shortcuts { configureKeys(true) } }
        .onChange(of: asking) { _, visible in
            if !visible && !control.busy { control.monitor.paused = false }
        }
        .onDisappear {
            control.deskWindow = nil
            asking = false
            if !control.busy { control.monitor.paused = false }
        }
        .onChange(of: control.request, initial: true) { _, i in
            if i > 0 { control.request = 0; ask(i) }
        }
        .onChange(of:control.pauseID) { _,_ in displayID = ""; asking = false }
    }
}
