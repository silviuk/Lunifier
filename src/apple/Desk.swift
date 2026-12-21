import Foundation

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

