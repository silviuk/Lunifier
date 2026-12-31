from uuid import UUID
from lunifier.discovery import Search, beacon, match


def test_mac_beacon_and_unpaired_filter():
    mac = "10:23:45:67:89:AB"
    pairs = {mac:"Office"}
    packet = bytes.fromhex("4c554e338205010203043f336fa5adc3")
    assert match(packet, pairs) == (mac, "Office", 2, 5, True)
    assert not match(packet, {})
    assert not match(packet, {"10:23:45:67:89:AA":"Other"})
    for i in range(len(packet)):
        altered = bytearray(packet)
        altered[i] ^= 1
        assert not match(altered, pairs)
    for channel, port in [(0,1),(4,1),(1,0),(2,31),(128,1),(255,2)]:
        assert not match(beacon(mac,channel,port),pairs)


def test_discovery_multiple_adapters_and_duplicate_events():
    found = []
    scan = Search(lambda *peer:found.append(peer), lambda *_:None)
    a, b = "10:23:45:67:89:AB", "11:11:22:22:33:33"
    scan.pairs = {a:"Desk", b:"Laptop"}
    x, y = beacon(a,2,7), beacon(b,3,5)
    scan.inspect({"ManufacturerData":{65535:x}})
    scan.inspect({"UUIDs":["invalid",str(UUID(bytes=x)),str(UUID(bytes=y))]})
    assert found == [(a,"Desk",2,7,False),(b,"Laptop",3,5,False)]

