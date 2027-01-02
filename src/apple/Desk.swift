import Foundation
import CoreGraphics

enum Desk {
    static func nextChannel(_ choice:Int, home:Int) -> Int {
        let cycles = [[],[1,2],[1,3],[2,3],[1,2,3]]
        guard cycles.indices.contains(choice), let index=cycles[choice].firstIndex(of:home) else { return 0 }
        return cycles[choice][(index+1)%cycles[choice].count]
    }
    static func allowed(_ channel:Int, home:Int) -> Bool {
        (1...3).contains(channel) && channel != home
    }
    static func canArm(home: Int, displays: [String], layouts: [String:Layout]) -> Bool {
        displays.contains { id in
            guard let layout = layouts[id], layout.channels.count == 4 else { return false }
            return (0..<4).contains { layout.target($0, home: home) != nil }
        }
    }

    static func channelName(_ channel: Int, label: String) -> String {
        let name = String(label.prefix(32)).trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty ? "Channel \(channel)" : "\(channel) · " + name
    }

    static func slots(_ mask: Int32) -> [Int] {
        guard (1...63).contains(mask) else { return [] }
        return (1...6).filter { mask & (1 << ($0-1)) != 0 }
    }
}

struct Layout: Codable {
    var enabled = true
    var channels = [0,0,0,0]
    var sample: Bool { enabled && channels == [0,0,0,0] }
    func highlights(home: Int) -> [Int] {
        (0..<4).filter { sample || target($0, home: home) != nil }
    }
    func target(_ edge: Int, home: Int) -> Int? {
        guard enabled, channels.indices.contains(edge), (1...3).contains(home),
              Desk.allowed(channels[edge],home:home) else { return nil }
        return channels[edge]
    }
}

struct Contact: Equatable {
    let display: String
    let edge: Int
    let channel: Int
}

struct EdgeGate {
    var dwell = 0.35, cooldown = 0.5, interval = 1.0
    var twice = false
    private var held: Contact?, first: Contact?
    private var since = 0.0, knocked = 0.0, until = 0.0
    private var leave = false
    private var parked: CGPoint?

    static func edge(_ point: CGPoint, in frame: CGRect, percent: Double) -> Int? {
        guard frame.contains(point), (10...100).contains(percent) else { return nil }
        if abs(point.y-frame.midY) <= frame.height*percent/200 {
            if point.x-frame.minX < 1 { return 0 }
            if frame.maxX-point.x <= 1 { return 1 }
        }
        if abs(point.x-frame.midX) <= frame.width*percent/200 {
            if frame.maxY-point.y <= 1 { return 2 }
            if point.y-frame.minY < 1 { return 3 }
        }
        return nil
    }
    mutating func suppress(until time: Double) {
        until = time
        parked = nil
        held = nil
        first = nil
        leave = false
    }
    mutating func sample(_ contact: Contact?, at point: CGPoint, now: Double, allowed: Bool = true) -> Int? {
        if let position=parked {
            if hypot(point.x-position.x,point.y-position.y)>50 {
                parked=nil
                until=now+cooldown
            }
            return nil
        }
        if !allowed {
            first=nil
            held=nil
            leave=contact != nil
            return nil
        }
        if now < until { return nil }
        guard let contact else { leave=false; held=nil; return nil }
        if leave { return nil }
        if held != contact { held=contact; since=now; return nil }
        guard now-since >= (twice ? min(dwell,0.1) : dwell) else { return nil }
        held=nil
        if twice && (first != contact || now-knocked>interval) {
            first=contact; knocked=now; leave=true
            return nil
        }
        first=nil
        parked=point
        return contact.channel
    }
}
