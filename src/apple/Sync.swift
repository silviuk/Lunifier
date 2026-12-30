import SwiftUI
import AppKit

@MainActor final class SyncLink: ObservableObject {
    @Published var connected = false
    @Published var active = false
    @Published var share = false
    @Published var status = "Off"
    @Published var align = UserDefaults.standard.object(forKey: "align") as? Bool ?? true {
        didSet { UserDefaults.standard.set(align, forKey:"align") }
    }
    private let radio = Radio()
    private var handoff = Handoff()
    private var reconnect = Reconnect()
    private var retry: Task<Void,Never>?
    private var motion: Task<Void,Never>?
    private var home = 0, remote = 0
    private var now: Double { ProcessInfo.processInfo.systemUptime }
    var generation = UUID()
    var suppressEdges: (() -> Void)?

    func local() -> String {
        Handoff.address(radio.localAddress()) ?? "Check Bluetooth in System Settings."
    }

    func start(_ address:String, _ here:Int, _ other:Int, _ port:Int) {
        guard let mac = Handoff.address(address), (1...3).contains(here),
              (1...3).contains(other), here != other, (1...30).contains(port), !active else { return }
        home = here
        remote = other
        active = true
        status = "Connecting…"
        radio.state = { [weak self] ok, reason in
            guard let self else { return }
            if ok {
                self.reconnect.connected()
                self.connected = true
                self.status = reason
            } else if let delay = self.reconnect.nextDelay() {
                self.clearSession()
                self.status = "Disconnected. Retrying in \(delay) seconds…"
                self.retry = Task { [weak self] in
                    try? await Task.sleep(for:.seconds(delay))
                    guard !Task.isCancelled, let self, self.active else { return }
                    self.radio.connect(mac, port:Int32(port))
                }
            } else {
                self.stop()
                self.status = reason
            }
        }
        radio.received = { [weak self] data in self?.receive(data) }
        radio.connect(mac, port:Int32(port))
    }

    private func clearSession() {
        generation = UUID()
        motion?.cancel()
        retry?.cancel()
        retry = nil
        handoff = Handoff()
        share = false
        connected = false
    }

    func stop() {
        clearSession()
        reconnect = Reconnect()
        radio.received = nil
        radio.state = nil
        radio.disconnect()
        active = false
        status = "Off"
    }

    private func send(_ packet: Packet) {
        guard connected, var data = try? JSONEncoder().encode(packet) else { return }
        data.append(10)
        radio.send(data)
    }

    func switched(_ target:Int, edge:String, ratio:Double, sharing:Bool) {
        guard connected, target == remote, (sharing && share) || (align && edge != "manual") else { return }
        let packet = handoff.begin(channel:target, edge:align ? edge : "manual",
                                   ratio:align ? ratio : 0.5, share:sharing && share, now:now)
        send(packet)
    }

    private func receive(_ data:Data) {
        guard connected, let p = Handoff.decode(data) else { return }
        let stamp = now
        if handoff.probe(p, home:home, now:stamp) {
            motion?.cancel()
            let origin = NSEvent.mouseLocation
            motion = Task { [weak self] in
                for _ in 0..<95 {
                    try? await Task.sleep(for:.milliseconds(20))
                    guard !Task.isCancelled, let self else { return }
                    if NSEvent.mouseLocation != origin {
                        let time = self.now
                        if let reply = self.handoff.motion(p.id, now:time) { self.send(reply) }
                        return
                    }
                }
            }
        } else if p.type == "SWITCH_READY" {
            let allowed = share
            let reply = handoff.ready(p, now:stamp) {
                guard allowed else { return nil }
                let board = NSPasteboard.general
                guard board.availableType(from: [.init("org.nspasteboard.ConcealedType"),
                    .init("org.nspasteboard.TransientType")]) == nil else { return nil }
                return board.string(forType:.string)
            }
            if let reply { send(reply) }
        } else if handoff.accept(p, now:stamp) {
            if align, let side = p.exit_edge, side != "manual", let ratio = p.ratio,
               let display = NSScreen.screens.first(where: { $0.frame.contains(NSEvent.mouseLocation) }),
               let id = display.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber {
                let frame = CGDisplayBounds(id.uint32Value).insetBy(dx:12,dy:12)
                var point = CGPoint(x:frame.minX + ratio*frame.width, y:frame.minY + ratio*frame.height)
                switch side {
                case "left": point.x = frame.maxX
                case "right": point.x = frame.minX
                case "top": point.y = frame.maxY
                default: point.y = frame.minY
                }
                suppressEdges?()
                CGWarpMouseCursorPosition(point)
            }
            if share, let text = Handoff.text(p.clipboard) {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(text, forType:.string)
            }
        }
    }
}

struct SyncSettings: View {
    @ObservedObject var link: SyncLink
    let home:Int
    let names:[String]
    @AppStorage("peer") private var address = ""
    @AppStorage("other") private var remote = 1
    @AppStorage("rfcomm") private var port = 5
    @State private var local = ""
    var body: some View {
        Section("Paired computer") {
            Text("Pair both computers in Bluetooth settings. On Windows or Linux, choose Listen for a Mac and turn on sync first.")
                .foregroundStyle(.secondary)
            TextField("Bluetooth address", text:$address, prompt:Text("10:23:45:67:89:AB"))
            Picker("Other computer", selection:$remote) {
                ForEach(1...3,id:\.self) { i in Text(names[i-1]).tag(i) }
            }
            Stepper("Bluetooth port \(port)", value:$port, in:1...30)
            HStack {
                Button("Show This Mac’s Address") { local = link.local() }
                Text(local).textSelection(.enabled)
            }
        }.disabled(link.active)
        Section("Sharing") {
            if home == 0 || home == remote {
                Text("Choose two different channels. Set this Mac’s channel on the dashboard.")
            }
            Toggle("Connect over Bluetooth", isOn:Binding(get:{link.active},set:{ on in
                if on { link.start(address,home,remote,port) } else { link.stop() }
            })).disabled(!link.active && (Handoff.address(address) == nil || home == 0 || home == remote))
            Text(link.status).foregroundStyle(.secondary)
            Toggle("Move pointer on arrival",isOn:$link.align)
            Toggle("Share plain text after switching",isOn:$link.share).disabled(!link.connected)
            Text("Only share with a trusted computer. Text can include passwords. Sharing turns off when you disconnect.")
                .foregroundStyle(.secondary)
        }
    }
}
