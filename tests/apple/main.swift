import Foundation

for ip in ["10.0.0.1", "172.16.0.1", "172.31.9.9", "192.168.10.254"] {
    precondition(Desk.address(ip) == ip)
}
for ip in ["", "8.8.8.8", "localhost", "::1", "127.0.0.1", "10.0.0.255", "10.0.0.0", "10.00.0.1", "172.32.0.1", "10.0.0.1:5000"] {
    precondition(Desk.address(ip) == nil)
}
for channel in 1...3 {
    precondition(Desk.command(channel) == Data([170,187,3,1,UInt8(channel),238]))
}
precondition(Desk.command(0) == nil && Desk.command(4) == nil)
print("Apple packet and address checks passed")
