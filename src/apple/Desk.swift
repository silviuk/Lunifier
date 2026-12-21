import Foundation
import CoreGraphics

enum Desk {
    static func address(_ input: String) -> String? {
        let octets = input.split(separator: ".", omittingEmptySubsequences: false)
        let bytes = octets.compactMap { UInt8($0) }
        guard bytes.count == 4, bytes.map({String($0)}).joined(separator: ".") == input,
              bytes[3] > 0, bytes[3] < 255,
              bytes[0] == 10 || (bytes[0] == 192 && bytes[1] == 168) ||
              (bytes[0] == 172 && (16...31).contains(bytes[1])) else { return nil }
        return input
    }
    static func command(_ channel: Int) -> Data? {
        guard (1...3).contains(channel) else { return nil }
        return Data([0xaa,0xbb,3,1,UInt8(channel),0xee])
    }
}


extension Desk {
    static func allowed(_ channel: Int, home: Int, receiver: Bool, ip: String) -> Bool {
        (1...3).contains(channel) && (receiver ? channel != home : address(ip) != nil)
    }
    static func slots(_ mask: Int32) -> [Int] {
        guard (1...63).contains(mask) else { return [] }
        return (1...6).filter { mask & (1 << ($0-1)) != 0 }
    }
}

struct Layout: Codable {
    var enabled = true
    var channels = [0,0,0,0]
    func target(_ edge: Int, home: Int) -> Int? {
        guard enabled, channels.indices.contains(edge), (1...3).contains(home),
              Desk.allowed(channels[edge],home:home,receiver:true,ip:"") else { return nil }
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
    mutating func sample(_ contact: Contact?, at point: CGPoint, now: Double) -> Int? {
        if let position=parked {
            if hypot(point.x-position.x,point.y-position.y)>50 {
                parked=nil
                until=now+cooldown
            }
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
