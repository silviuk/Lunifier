"""Opt-in desktop providers. No network discovery or guessed feature writes."""
from copy import copy
import fcntl
import os
import select
import struct
import time
import threading
from pathlib import Path
from .hidpp import HIDPPMaster, TransportType, LOGITECH_VID, PIDS_BOLT, PIDS_UNIFYING, PIDS_LIGHTSPEED


def validate_channel(channel):
    if type(channel) is not int or channel not in (1, 2, 3):
        raise ValueError("Choose channel 1, 2 or 3.")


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


def matches_receiver(fd, device):
    # HIDIOCGRAWINFO returns the bus, vendor and product on this open handle.
    _, vendor, product = struct.unpack("=IHH", fcntl.ioctl(fd, 0x80084803, bytes(8)))
    expected = {TransportType.BOLT: PIDS_BOLT, TransportType.UNIFYING: PIDS_UNIFYING,
                TransportType.LIGHTSPEED: PIDS_LIGHTSPEED}.get(device.transport, {device.pid})
    return vendor == LOGITECH_VID and product in expected


def verify(fd, device):
    if not matches_receiver(fd, device):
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


def current_channel(device):
    """Read CHANGE_HOST.getHostInfo only during discovery, never in the switch path."""
    if not Logitech.ready(device):
        return None
    fd = os.open(device.path, os.O_RDWR | os.O_NONBLOCK | os.O_NOFOLLOW)
    try:
        if not verify(fd, device):
            raise OSError("Device changed or asleep")
        query = bytes((17, device.device_index, device.change_host_feature_index, 12)) + bytes(16)
        if os.write(fd, query) != len(query):
            return None
        deadline = time.monotonic() + 0.14
        while (left := deadline - time.monotonic()) > 0 and select.select([fd], [], [], left)[0]:
            reply = os.read(fd, 64)
            if not reply:
                break
            if len(reply) == 20 and reply[:4] == query[:4] and reply[5] < reply[4] <= 3:
                return reply[5] + 1
    finally:
        os.close(fd)
    return None


def awake_slots(receiver, known):
    """Probe only absent slots, with one shared deadline and no channel writes."""
    missing = set(range(1, 7)) - known
    if not missing:
        return []
    found = []
    fd = os.open(receiver.path, os.O_RDWR | os.O_NONBLOCK | os.O_NOFOLLOW)
    try:
        if not matches_receiver(fd, receiver):
            raise OSError("Receiver changed")
        for slot in sorted(missing):
            query = bytes((0x11, slot, 0, 0x0e, 0x18, 0x14)) + bytes(14)
            if os.write(fd, query) != 20:
                raise OSError("Incomplete slot query")
        deadline = time.monotonic() + 0.12
        while missing and (left := deadline-time.monotonic()) > 0 and select.select([fd], [], [], left)[0]:
            reply = os.read(fd, 64)
            if not reply:
                raise OSError("Receiver disconnected")
            if (len(reply) != 20 or reply[0] != 17 or reply[1] not in missing
                    or reply[2:4] != bytes((0, 14)) or not 0 < reply[4] < 255):
                continue
            slot = reply[1]
            missing.remove(slot)
            dev = copy(receiver)
            dev.name, dev.device_index = "Logitech device", slot
            dev.change_host_feature_index = reply[4]
            dev.is_active = dev._change_host_feature_resolved = True
            found.append(dev)
        return found
    finally:
        os.close(fd)


class Logitech:
    def __init__(self, engine, transport=None):
        self.all_sent = False
        self.engine, self.transport = engine, transport
        self._lock = threading.Lock()
        self._seen = {}
        self._prepared = None

    @staticmethod
    def topology():
        # hidraw numbers can be reused after a reconnect.
        return tuple(sorted((p.name, p.stat().st_ino) for p in Path("/dev").glob("hidraw*")))

    def prepare(self):
        # Discovery only. A speculative request must never change channels.
        with self._lock:
            if self._prepared:
                started, future = self._prepared
                if not future.done() or (time.monotonic()-started < 30 and not future.exception()):
                    return
            self._prepared = time.monotonic(), self.engine._executor.submit(self._scan)

    def _scan(self):
        topology = self.topology()
        devices = self.devices()
        self._remember(devices)
        return topology, devices

    def _remember(self, devices):
        now = time.monotonic()
        with self._lock:
            self._seen = {k:t for k,t in self._seen.items() if now-t < 30}
            for d in devices:
                if d.is_receiver and self.ready(d):
                    self._seen[d.path, d.pid, d.device_index] = now
            return set(self._seen)

    def _targets(self):
        with self._lock:
            pending, self._prepared = self._prepared, None
        if pending:
            started, future = pending
            try:
                paths, devices = future.result()
                if (time.monotonic()-started < 30 and devices and paths == self.topology()
                        and any(self.ready(d) for d in devices)):
                    return devices
            except Exception:
                pass  # Fall back to the normal fresh scan.
        return self.devices()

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

    @staticmethod
    def describe(d, status):
        slot = f"slot {d.device_index} · " if d.is_receiver else ""
        return f"{d.name} · {d.transport.value} · {slot}{status}"

    def discover(self):
        devices = self.devices()
        self._remember(devices)
        def status(d):
            if not self.ready(d):
                return "Feature unverified"
            try:
                channel = current_channel(d)
            except PermissionError:
                return "Permission denied"
            except OSError:
                return "No response"
            return f"Channel {channel} · Ready" if channel else "Ready"
        return "\n".join(self.describe(d, status(d))
                         for d in devices) or "No devices found. Check pairing or reconnect your receiver."

    def send(self, channel, source=None):
        validate_channel(channel)
        self.all_sent = False
        devices = [d for d in self._targets() if (d.path, d.device_index) != source]
        # Keep receiver slots serial while allowing independent endpoints to overlap.
        groups = {}
        for i, d in enumerate(devices):
            groups.setdefault(d.path, []).append((i,d))
        expected = self._remember(devices)
        statuses = [None] * len(devices)
        extra = {}
        def dispatch(group):
            for i, d in group:
                statuses[i] = self._send_one(d, channel)
            receiver = group[0][1]
            if not receiver.is_receiver or not any(self.ready(d) for _,d in group):
                return
            known = {d.device_index for _,d in group}
            if source and source[0] == receiver.path:
                known.add(source[1])
            results = []
            try:
                for d in awake_slots(receiver, known):
                    known.add(d.device_index)
                    results.append((d, self._send_one(d, channel)))
            except OSError:
                results.append((receiver, "Could not check remaining slots"))
            for path,pid,slot in expected:
                if (path,pid) == (receiver.path,receiver.pid) and slot not in known:
                    absent = copy(receiver)
                    absent.name, absent.device_index = "Logitech device", slot
                    results.append((absent, "No response"))
            extra[receiver.path] = results
        if len(groups) > 1:
            list(self.engine._executor.map(dispatch, groups.values()))
        elif groups:
            dispatch(next(iter(groups.values())))
        for path in groups:
            for d, status in extra.get(path, []):
                devices.append(d)
                statuses.append(status)
        self._remember([d for d,s in zip(devices,statuses) if s == "Sent"])
        self.all_sent = bool(devices) and all(s == "Sent" for s in statuses)
        return "\n".join(self.describe(d,s) for d,s in zip(devices,statuses)) or "No matching devices."

    def _send_one(self, d, channel):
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
        return status


class Solaar(Logitech):
    def send(self, channel):
        validate_channel(channel)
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
            results.append(self.describe(d, "Sent" if sent else "Skipped or unavailable"))
        self.all_sent = complete
        return "\n".join(results) or "No matching devices. Check Solaar and pairing."


def providers():
    engine = HIDPPMaster()
    return [Logitech(engine), Logitech(engine, TransportType.BOLT),
            Logitech(engine, TransportType.UNIFYING),
            Logitech(engine, TransportType.BLUETOOTH), Logitech(engine, "usb"), Solaar(engine)]
