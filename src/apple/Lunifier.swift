import SwiftUI
import Network
#if os(iOS)
import AppIntents
#endif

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
    func destination(receiver:Bool, ip:String) -> String {
        if !receiver { return "Send a command to "+ip+"?" }
        #if os(macOS)
        return (slot==0 ? "All verified slots" : "Slot \(slot)")+" · Use the physical buttons to return."
        #else
        return "Review this request on your Mac before switching."
        #endif
    }
    #if os(macOS)
    let monitor=EdgeMonitor()
    @Published var request=0
    @Published var globalKeys=false
    @Published var family=UserDefaults.standard.integer(forKey:"family") {
        didSet { UserDefaults.standard.set(family,forKey:"family"); status="Check your receiver." }
    }
    @Published var slot=UserDefaults.standard.integer(forKey:"slot") {
        didSet { UserDefaults.standard.set(slot,forKey:"slot"); status="Check your receiver." }
    }
    init() { monitor.$armed.assign(to:&$armed); monitor.$shortcuts.assign(to:&$globalKeys) }
    #endif
    @Published var busy = false
    private var active: NWConnection?
    private var timeout: Task<Void, Never>?

    #if os(macOS)
    func receiver(_ channel: Int) {
        guard !busy, (0...3).contains(channel) else { return }
        busy = true
        status = "Checking receiver…"
        Task {
            let filter=Int32(family), selected=Int32(slot)
            let count = await Task.detached { lunifier_receiver(Int32(channel),filter,selected) }.value
            if count<=0 { monitor.stop() }
            switch count {
            case -3: status = "USB write failed. Check each device before retrying."
            case -2: status = "Connect only one receiver."
            case -1: status = "Connect a Bolt or Unifying receiver and check Input Monitoring access."
            case 0: status = "No verified devices. Wake them and try again."
            default: status = (channel==0 ? "Verified slots · " : "Channel \(channel) sent to slots · ")+Desk.slots(count).map(String.init).joined(separator:", ")
            }
            busy = false
        }
    }
    #endif

    func send(_ channel: Int, address: String) {
        guard !busy, let ip = Desk.address(address), let bytes = Desk.command(channel) else { return }
        busy = true
        status = "Connecting…"
        let connection = NWConnection(host: NWEndpoint.Host(ip), port: 5000, using: .tcp)
        active = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            guard let connection else { return }
            switch state {
            case .ready:
                connection.send(content: bytes, completion: .contentProcessed { error in
                    Task { @MainActor in
                        self?.finish(connection, error == nil ? "Sent request for channel \(channel)." : "Couldn’t send. Check your KVM.")
                    }
                })
            case .failed:
                Task { @MainActor in self?.finish(connection, "Couldn’t connect. Check the address and local network access.") }
            default: break
            }
        }
        timeout = Task { [weak self] in
            try? await Task.sleep(for: .seconds(4))
            if !Task.isCancelled { self?.finish(connection, "No response. Check Wi-Fi and local network access.") }
        }
        connection.start(queue: .main)
    }
    private func finish(_ connection: NWConnection, _ message: String) {
        guard active === connection else { return }
        timeout?.cancel()
        connection.cancel()
        active = nil
        busy = false
        status = message
    }
}

@main struct LunifierApp: App {
    @StateObject private var control=Switcher()
    var body: some Scene {
        #if os(macOS)
        Window("Lunifier",id:"desk") {
            DeskView(control:control).frame(minWidth:440,minHeight:540)
        }
        MenuBarExtra("Lunifier", systemImage:"display.2") { Tray(control:control, monitor:control.monitor) }
        #else
        WindowGroup { DeskView(control:control) }
        #endif
    }
}

#if os(macOS)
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
#endif

struct DeskView: View {
    @AppStorage("kvm") private var ip = ""
    @AppStorage("appearance") private var theme = 0
    @AppStorage("receiver") private var receiver=false
    @AppStorage("home") private var home=0
    @AppStorage("label1") private var first=""
    @AppStorage("label2") private var second=""
    @AppStorage("label3") private var third=""
    @Environment(\.openWindow) private var open
    @ObservedObject var control: Switcher
    @State private var pending = 0
    @State private var asking = false
    @State private var offered: Int?
    @State private var expiry: Task<Void,Never>?
    private let activity = "io.github.silviuk.Lunifier.switch"
    private func title(_ i:Int) -> String {
        guard (1...3).contains(i) else { return "channel" }
        let name=String([first,second,third][i-1].prefix(32)).trimmingCharacters(in:.whitespacesAndNewlines)
        return name.isEmpty ? "Channel \(i)" : "\(i) · "+name
    }
    private func allowed(_ i:Int) -> Bool {
        !control.busy && Desk.allowed(i,home:home,receiver:receiver,ip:ip)
    }
    private func ask(_ i:Int) {
        guard !asking, allowed(i) else { return }
        #if os(macOS)
        control.monitor.stop()
        #endif
        pending=i
        asking=true
    }
    private func confirm() {
        guard allowed(pending) else { return }
        if !receiver { control.send(pending,address:ip); return }
        #if os(macOS)
        control.receiver(pending)
        #else
        expiry?.cancel()
        offered=pending
        control.status="Continue on your Mac for channel \(pending)."
        expiry=Task {
            try? await Task.sleep(for:.seconds(60))
            if !Task.isCancelled { offered=nil; control.status="Request expired." }
        }
        #endif
    }
    private var connection: some View {
        Section {
            Picker("Connection",selection:$receiver) {
                Text("TESmart").tag(false)
                #if os(macOS)
                Text("Logitech USB").tag(true)
                #else
                Text("Handoff to Mac").tag(true)
                #endif
            }.pickerStyle(.segmented).onChange(of:receiver) { _,_ in
                expiry?.cancel(); offered=nil
                control.status="Choose a channel."
                #if os(macOS)
                control.monitor.stop()
                #endif
            }
            if receiver {
                #if os(macOS)
                Picker("Receiver",selection:$control.family) {
                    Text("Any receiver").tag(0)
                    Text("Bolt").tag(1)
                    Text("Unifying").tag(2)
                }
                Picker("Receiver slot",selection:$control.slot) {
                    Text("All verified slots").tag(0)
                    ForEach(1...6,id:\.self) { Text("Slot \($0)").tag($0) }
                }
                Picker("This Mac",selection:$home) {
                    Text("Unset").tag(0)
                    ForEach(1...3,id:\.self) { Text(title($0)).tag($0) }
                }
                Button("Check devices") { control.receiver(0) }
                #else
                Text("Choose a channel, open Lunifier from Handoff on your Mac and confirm there within a minute.").font(.callout)
                if offered != nil {
                    Button("Stop sharing request") { expiry?.cancel(); offered=nil; control.status="Request withdrawn." }
                }
                #endif
            } else {
                TextField("KVM address",text:$ip,prompt:Text("192.168.1.10"))
                    #if os(iOS)
                    .keyboardType(.numbersAndPunctuation)
                    .submitLabel(.done)
                    #endif
                    .onChange(of:ip) { _,_ in control.status="Choose a channel." }
                if !ip.isEmpty && Desk.address(ip)==nil { Text("Use a private IPv4 address.").foregroundStyle(.secondary) }
            }
        } header: { Text("Connection") } footer: {
            if !receiver { Text("TESmart 8×1 · TCP 5000 · Unencrypted. Use a trusted network.") }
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
                        if receiver && i==home { Text("This Mac") }
                        else { Image(systemName:"arrow.right").accessibilityHidden(true) }
                    }.padding(.vertical,9).contentShape(Rectangle())
                }.disabled(!allowed(i)).keyboardShortcut(KeyEquivalent(Character(String(i))),modifiers:[.control,.option])
            }
            if control.busy { ProgressView() }
            Label(!receiver && Desk.address(ip)==nil ? "Enter your KVM address above." : control.status,systemImage:"info.circle")
                .foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
        }
    }
    private var preferences: some View {
        Section {
            #if os(macOS)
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
            #endif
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
                    #if os(macOS)
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text,forType:.string)
                    #else
                    UIPasteboard.general.string=text
                    #endif
                }.disabled(control.history.isEmpty)
                Button("Clear") { control.history=[] }
                ForEach(Array(control.history.enumerated()),id:\.offset) { line in Text(line.element).font(.caption.monospaced()) }
            }
            Link("Lunifier 3 · Preview 4 · GitHub and support",destination:URL(string:"https://github.com/silviuk/Lunifier")!)
        }
    }
    var body: some View {
        NavigationStack {
            Form {
                connection
                channels
                #if os(macOS)
                if receiver { EdgeSettings(model:control,monitor:control.monitor,home:home) }
                #endif
                preferences
            }.formStyle(.grouped).navigationTitle("Lunifier")
            .confirmationDialog("Switch to "+title(pending)+"?",isPresented:$asking,titleVisibility:.visible) {
                Button("Switch to "+title(pending)) { confirm() }
                Button("Cancel",role:.cancel) {}
            } message: { Text(control.destination(receiver:receiver,ip:ip)) }
            #if os(macOS)
            .onDisappear { control.monitor.stop() }
            .onChange(of:control.request,initial:true) { _,i in
                if i>0 { control.request=0; ask(i) }
            }
            .onContinueUserActivity(activity) { request in
                guard !control.busy, !asking, let channel=request.userInfo?["channel"] as? Int,
                      let date=request.userInfo?["created"] as? Date, (0...60).contains(-date.timeIntervalSinceNow),
                      (1...3).contains(channel), channel != home else { return }
                control.monitor.stop()
                receiver=true
                pending=channel
                asking=true
            }
            #else
            .scrollDismissesKeyboard(.interactively)
            .onReceive(Routes.shared.$channel) { value in
                guard let value else { return }
                Routes.shared.channel=nil
                ask(value)
            }
            .userActivity(activity,element:offered) { channel,activity in
                activity.title="Switch Logitech receiver"
                activity.userInfo=["channel":channel,"created":Date()]
                activity.expirationDate=Date().addingTimeInterval(60)
                activity.isEligibleForHandoff=true
                activity.isEligibleForSearch=false
            }
            #endif
        }.preferredColorScheme(theme==0 ? nil : (theme==1 ? .light : .dark))
    }
}

#if os(iOS)
@MainActor final class Routes: ObservableObject {
    static let shared=Routes()
    @Published var channel:Int?
}
struct ReviewChannel: AppIntent {
    static var title:LocalizedStringResource = "Review Lunifier channel"
    static var openAppWhenRun:Bool = true
    @Parameter(title:"Channel",inclusiveRange:(1,3)) var channel:Int
    @MainActor func perform() async throws -> some IntentResult {
        if (1...3).contains(channel) { Routes.shared.channel=channel }
        return .result()
    }
}
#endif
