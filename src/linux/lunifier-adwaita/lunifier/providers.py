"""Opt-in desktop providers. No network discovery or guessed feature writes."""
import ipaddress
import socket
from pathlib import Path
from .hidpp import HIDPPMaster, TransportType, LOGITECH_VID


def private_ip(value):
    try:
        addr = ipaddress.IPv4Address(value)
    except ValueError:
        return False
    return (str(addr) == value and addr.packed[-1] not in (0, 255)
            and any(addr in ipaddress.ip_network(net) for net in
                    ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")))


def packet(channel):
    if type(channel) is not int or channel not in (1, 2, 3):
        raise ValueError("Choose channel 1, 2 or 3.")
    return bytes((0xaa, 0xbb, 3, 1, channel, 0xee))


class Tesmart:
    def __init__(self, address):
        self.address = address

    def discover(self):
        return ("Address valid. Requests use TCP 5000." if private_ip(self.address)
                else "Enter a private IPv4 address.")

    def send(self, channel):
        data = packet(channel)
        if not private_ip(self.address):
            raise ValueError("Enter a private IPv4 address.")
        with socket.create_connection((self.address, 5000), timeout=3) as sock:
            sock.sendall(data)
        return f"Sent request for channel {channel}."


class Huawei:
    def discover(self):
        matches = 0
        for path in Path('/sys/class/hidraw').glob('hidraw*/device/uevent'):
            try:
                matches += any(line.startswith('HID_ID=') and line.endswith(':000012D1:000010C4')
                               for line in path.read_text().upper().splitlines())
            except OSError:
                continue
        return f"{matches} Huawei WYN interfaces. Discovery only."

    def send(self, channel):
        raise ValueError("Huawei control is disabled.")


class Logitech:
    def __init__(self, engine, transport=None):
        self.engine, self.transport = engine, transport

    def devices(self):
        return [d for d in self.engine.scan_devices(force_rescan=True)
                if d.vid == LOGITECH_VID and d.transport != TransportType.GENERIC_HID
                and self.transport in (None, d.transport)]

    @staticmethod
    def ready(d):
        return (d._change_host_feature_resolved and 0 < d.change_host_feature_index < 255
                and getattr(d, "is_active", False)
                and d.path.startswith(b"/dev/hidraw") and d.path[11:].isdigit()
                and (1 <= d.device_index <= 6 if d.is_receiver else d.device_index == 255))

    def discover(self):
        return "\n".join(f"{d.name} · {d.transport.value} · " +
                         ("Ready" if self.ready(d) else "Feature unverified")
                         for d in self.devices()) or "No devices found. Check pairing or reconnect your receiver."

    def send(self, channel):
        import os
        packet(channel)
        results = []
        for d in self.devices():
            status = "Skipped (feature unverified)"
            if self.ready(d):
                buf = bytes((0x11, d.device_index, d.change_host_feature_index, 0x10, channel-1)) + bytes(15)
                try:
                    fd = os.open(d.path, os.O_WRONLY | os.O_NONBLOCK | os.O_NOFOLLOW)
                    try:
                        status = "Sent" if os.write(fd, buf) == len(buf) else "Incomplete write"
                    finally:
                        os.close(fd)
                except PermissionError:
                    status = "Permission denied"
                except OSError:
                    status = "Unavailable"
            results.append(f"{d.name} · {status}")
        return "\n".join(results) or "No matching devices."


def providers():
    engine = HIDPPMaster()
    return [Logitech(engine), Logitech(engine, TransportType.BOLT),
            Logitech(engine, TransportType.UNIFYING), Huawei()]
