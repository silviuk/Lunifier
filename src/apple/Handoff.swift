import Foundation

struct Packet: Codable {
    let type: String
    let id: String
    var channel: Int?
    var exit_edge: String?
    var ratio: Double?
    var clipboard: String?
}

struct Handoff {
    private var outgoing: (packet: Packet, deadline: Double, share: Bool)?
    private var incoming: (id: String, deadline: Double, ready: Bool)?
    private var nextProbe = 0.0

    static func address(_ raw: String) -> String? {
        let mac = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            .uppercased().replacingOccurrences(of: "-", with: ":")
        guard mac.utf8.count == 17, mac.range(of: "^(?:[0-9A-F]{2}:){5}[0-9A-F]{2}$", options: .regularExpression) != nil,
              mac != "00:00:00:00:00:00", mac != "FF:FF:FF:FF:FF:FF" else { return nil }
        return mac
    }
    static func text(_ value: String?) -> String? {
        guard let value, (1...4096).contains(value.utf16.count), !value.utf8.contains(0) else { return nil }
        return value
    }
    static func decode(_ data: Data) -> Packet? {
        guard data.count <= 65536, let p = try? JSONDecoder().decode(Packet.self, from: data),
              p.id.utf8.count == 32, p.id.allSatisfy({ $0.isHexDigit && $0.isASCII }) else { return nil }
        return p
    }
    mutating func begin(channel: Int, edge: String, ratio: Double, share: Bool, now: Double) -> Packet {
        let id = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        outgoing = (Packet(type:"SWITCH_OUT", id:id, exit_edge:edge, ratio:ratio), now+2, share)
        return Packet(type:"SWITCH_PROBE", id:id, channel:channel)
    }
    mutating func probe(_ packet: Packet, home: Int, now: Double) -> Bool {
        guard packet.type == "SWITCH_PROBE", packet.channel == home, now >= nextProbe else { return false }
        nextProbe = now + 0.25
        incoming = (packet.id, now+2, false)
        return true
    }
    mutating func motion(_ id: String, now: Double) -> Packet? {
        guard let r = incoming, r.id == id, !r.ready, now < r.deadline else { return nil }
        incoming?.ready = true
        return Packet(type:"SWITCH_READY", id:id)
    }
    mutating func ready(_ packet: Packet, now: Double, read: () -> String?) -> Packet? {
        guard packet.type == "SWITCH_READY", let r = outgoing, packet.id == r.packet.id,
              now < r.deadline else { return nil }
        outgoing = nil
        var result = r.packet
        if r.share { result.clipboard = Self.text(read()) }
        return result
    }
    mutating func accept(_ packet: Packet, now: Double) -> Bool {
        guard packet.type == "SWITCH_OUT", let r = incoming, r.ready, r.id == packet.id,
              now < r.deadline, let ratio = packet.ratio, (0...1).contains(ratio),
              ["left","right","top","bottom","manual"].contains(packet.exit_edge ?? "") else { return false }
        incoming = nil
        return true
    }
}

// Retry a dropped connection briefly. Never keep trying an unpaired address at launch.
struct Reconnect {
    private var remaining = 0
    mutating func connected() { remaining = 3 }
    mutating func nextDelay() -> Int? {
        guard remaining > 0 else { return nil }
        remaining -= 1
        return [12, 6, 3][remaining]
    }
}
