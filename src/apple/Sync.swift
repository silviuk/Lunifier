import SwiftUI
import AppKit
import CoreBluetooth
import CryptoKit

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

// The beacon selects an already paired computer. Only Radio opens the encrypted link.
final class Nearby: NSObject, ObservableObject, CBCentralManagerDelegate, CBPeripheralManagerDelegate {
    struct Peer: Identifiable {
        let id:String, name:String
        let channel:Int, port:Int
    }
    @Published var computers = [Peer]()
    @Published var searching = false
    @Published var message = ""
    private var pairs = [String:String]()
    private var central:CBCentralManager?
    private var peripheral:CBPeripheralManager?
    private var expiry:Timer?
    private var uuid:CBUUID?

    private func tag(_ data:Data, _ mac:String) -> Data {
        let bytes = mac.split(separator:":").compactMap { UInt8($0,radix:16) }
        return Data(SHA256.hash(data:data + Data(bytes)).prefix(6))
    }
    func start(_ address:String, _ home:Int, _ port:Int) {
        guard let mac = Handoff.address(address), (1...3).contains(home), (1...30).contains(port) else {
            message = "Check Bluetooth and choose this Mac’s channel first."
            return
        }
        pairs = Radio().pairedNames()
        computers = []
        var data = Data([76,85,78,51,UInt8(home+128),UInt8(port)])
        for _ in 0..<4 { data.append(UInt8.random(in:0...255)) }
        let suffix = tag(data,mac)
        data.append(suffix)
        uuid = CBUUID(data:data)
        searching = true
        message = "Looking for paired computers for 30 seconds…"
        central = CBCentralManager(delegate:self,queue:nil)
        peripheral = CBPeripheralManager(delegate:self,queue:nil)
        expiry = Timer.scheduledTimer(withTimeInterval:30,repeats:false) { [weak self] _ in self?.stop() }
    }
    func stop() {
        guard searching else { return }
        expiry?.invalidate()
        central?.stopScan()
        peripheral?.stopAdvertising()
        central = nil
        peripheral = nil
        searching = false
        message = computers.isEmpty ? "No matches. Check pairing or try manual setup." : "Choose a computer."
    }
    func centralManagerDidUpdateState(_ manager:CBCentralManager) {
        guard manager === central, searching else { return }
        if manager.state == .poweredOn { manager.scanForPeripherals(withServices:nil) }
        else { message = "Check Bluetooth permissions or use manual setup." }
    }
    func peripheralManagerDidUpdateState(_ manager:CBPeripheralManager) {
        if searching, manager === peripheral, manager.state == .poweredOn, let uuid {
            manager.startAdvertising([CBAdvertisementDataServiceUUIDsKey:[uuid]])
        }
    }
    func centralManager(_ manager:CBCentralManager, didDiscover device:CBPeripheral,
                        advertisementData values:[String:Any], rssi RSSI:NSNumber) {
        guard searching, manager === central else { return }
        var packets = (values[CBAdvertisementDataServiceUUIDsKey] as? [CBUUID] ?? []).map { $0.data }
        if let m = values[CBAdvertisementDataManufacturerDataKey] as? Data, m.starts(with:[255,255]) {
            packets.append(Data(m.dropFirst(2)))
        }
        for data in packets where data.count == 16 && data.starts(with:[76,85,78,51]) {
            guard (1...3).contains(data[4]), (1...30).contains(data[5]) else { continue }
            for (mac,name) in pairs where !computers.contains(where:{$0.id == mac}) {
                if tag(data.prefix(10),mac) == data.suffix(6) {
                    computers.append(Peer(id:mac,name:name,channel:Int(data[4]),port:Int(data[5])))
                }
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
    @StateObject private var nearby = Nearby()
    var body: some View {
        Section("Paired computer") {
            Text("Pair in Bluetooth settings, then choose Find Computers on both machines. Turn on sync on Windows or Linux first.")
                .foregroundStyle(.secondary)
            Button(nearby.searching ? "Stop Search" : "Find Computers") {
                if nearby.searching { nearby.stop() } else { nearby.start(local,home,port) }
            }
            if !nearby.message.isEmpty { Text(nearby.message).foregroundStyle(.secondary) }
            ForEach(nearby.computers) { peer in
                Button("\(peer.name) · \(peer.id.suffix(5)) · Channel \(peer.channel)") {
                    nearby.stop()
                    address = peer.id
                    remote = peer.channel
                    port = peer.port
                    nearby.computers = []
                    nearby.message = peer.name + " · " + peer.id
                }
            }
            Picker("Other computer", selection:$remote) {
                ForEach(1...3,id:\.self) { i in Text(names[i-1]).tag(i) }
            }
            LabeledContent("This Mac",value:local).textSelection(.enabled)
            DisclosureGroup("Manual Setup") {
                TextField("Bluetooth address", text:$address, prompt:Text("10:23:45:67:89:AB"))
                Stepper("Bluetooth port \(port)", value:$port, in:1...30)
                Text("Choose Other computer is a Mac on Windows or Linux.").foregroundStyle(.secondary)
            }
        }.disabled(link.active).onAppear { local = link.local() }.onDisappear { nearby.stop() }
        Section("Sharing") {
            if home == 0 || home == remote {
                Text("Choose two different channels. Set this Mac’s channel on the dashboard.")
            }
            Toggle("Connect over Bluetooth", isOn:Binding(get:{link.active},set:{ on in
                if on { nearby.stop(); link.start(address,home,remote,port) } else { link.stop() }
            })).disabled(!link.active && (Handoff.address(address) == nil || home == 0 || home == remote))
            Text(link.status).foregroundStyle(.secondary)
            Toggle("Move pointer on arrival",isOn:$link.align)
            Toggle("Share plain text after switching",isOn:$link.share).disabled(!link.connected)
            Text("Only share with a trusted computer. Text can include passwords. Sharing turns off when you disconnect.")
                .foregroundStyle(.secondary)
        }
    }
}
