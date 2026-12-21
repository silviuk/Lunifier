"""Opt-in desktop providers. No network discovery or guessed feature writes."""
import ipaddress
import socket
import fcntl
import os
import select
import struct
import time
from pathlib import Path
from .hidpp import HIDPPMaster, TransportType, LOGITECH_VID, PIDS_BOLT, PIDS_UNIFYING, PIDS_LIGHTSPEED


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


def verify(fd, device):
    # HIDIOCGRAWINFO returns the bus, vendor and product on this open handle.
    _, vendor, product = struct.unpack("=IHH", fcntl.ioctl(fd, 0x80084803, bytes(8)))
    expected = {TransportType.BOLT: PIDS_BOLT, TransportType.UNIFYING: PIDS_UNIFYING,
                TransportType.LIGHTSPEED: PIDS_LIGHTSPEED}.get(device.transport, {device.pid})
    if vendor != LOGITECH_VID or product not in expected:
        return False
    query = bytes((0x11, device.device_index, 0, 0x0d, 0x18, 0x14)) + bytes(14)
    if os.write(fd, query) != len(query):
        return False
    deadline = time.monotonic() + 0.5
    while (remaining := deadline - time.monotonic()) > 0 and select.select([fd], [], [], remaining)[0]:
        reply = os.read(fd, 64)
        if not reply:
            break
        if len(reply) == 20 and reply[:4] == query[:4]:
            return reply[4] == device.change_host_feature_index
    return False


class Logitech:
    def __init__(self, engine, transport=None):
        self.all_sent = False
        self.engine, self.transport = engine, transport

    def devices(self):
        return [d for d in self.engine.scan_devices(force_rescan=True)
                if d.vid == LOGITECH_VID and d.transport != TransportType.GENERIC_HID
                and (self.transport in (None, d.transport) or self.transport=="usb" and d.is_receiver)]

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
        packet(channel)
        self.all_sent = False
        success = True
        results = []
        for d in self.devices():
            status = "Skipped (feature unverified)"
            if self.ready(d):
                buf = bytes((0x11, d.device_index, d.change_host_feature_index, 0x10, channel-1)) + bytes(15)
                try:
                    fd = os.open(d.path, os.O_RDWR | os.O_NONBLOCK | os.O_NOFOLLOW)
                    try:
                        if verify(fd, d):
                            status = "Sent" if os.write(fd, buf) == len(buf) else "Incomplete write"
                        else:
                            status = "Skipped (device changed or asleep)"
                    finally:
                        os.close(fd)
                except PermissionError:
                    status = "Permission denied"
                except OSError:
                    status = "Unavailable"
            success = success and status == "Sent"
            results.append(f"{d.name} · {status}")
        self.all_sent = bool(results) and success
        return "\n".join(results) or "No matching devices."


class Solaar(Logitech):
    def send(self, channel):
        packet(channel)
        self.all_sent = False
        devices = self.devices()
        names = [(d.solaar_name or d.name).strip().casefold() for d in devices]
        results = []
        complete = bool(devices)
        for d, name in zip(devices,names):
            unique = name and names.count(name)==1 and not name.startswith("-") and not name.isdecimal()
            sent = bool(unique and not getattr(d,"ambiguous_alias",False) and
                        getattr(d,"is_active",False) and self.engine._switch_via_solaar(d,channel,channel-1))
            complete &= sent
            results.append(f"{d.name} · " + ("Sent" if sent else "Skipped or unavailable"))
        self.all_sent = complete
        return "\n".join(results) or "No matching devices. Check Solaar and pairing."


def providers():
    engine = HIDPPMaster()
    return [Logitech(engine), Logitech(engine, TransportType.BOLT),
            Logitech(engine, TransportType.UNIFYING), Huawei(), None, None,
            Logitech(engine, TransportType.BLUETOOTH), Logitech(engine, "usb"), Solaar(engine)]
