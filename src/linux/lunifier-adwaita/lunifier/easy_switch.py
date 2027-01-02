"""Opt-in local Easy-Switch notifications. Only the opt-in physical thumb button uses temporary diversion."""
import os
import select
import threading
import time

from .providers import matches_receiver


def next_channel(choice, home):
    cycles = ((), (1, 2), (1, 3), (2, 3), (1, 2, 3))
    if type(choice) is int and 0 < choice < len(cycles) and home in cycles[choice]:
        cycle = cycles[choice]
        return cycle[(cycle.index(home)+1) % len(cycle)]
    return 0


def host_event(packet, host, keys, mask):
    if len(packet) != 20 or packet[0] != 17 or packet[2] in (0, 255):
        return
    if packet[2] == host and not packet[3] and packet[4] < 3 and packet[5] < 3 and packet[4] != packet[5]:
        return packet[5]+1
    if packet[2] == keys and packet[3] == 32:
        for i in range(4, 17, 3):
            high, control, down = packet[i:i+3]
            if not high and 209 <= control <= 211 and down == 1 and mask & (1 << (control-209)):
                return control-208


class Endpoint:
    def __init__(self, d, listener):
        self.listener = listener
        self.source = d.path, d.device_index
        self.host = self.keys = self.mask = 0
        self.owned = set()
        self.down = False
        self.fd = os.open(d.path, os.O_RDWR | os.O_NONBLOCK | os.O_NOFOLLOW)
        try:
            if not matches_receiver(self.fd, d):
                raise OSError("Device changed")
        except Exception:
            os.close(self.fd)
            raise

    def read(self):
        packet = os.read(self.fd, 64)
        if not packet:
            raise OSError("Disconnected")
        if len(packet) == 20 and packet[1] == self.source[1]:
            target = host_event(packet, self.host, self.keys, self.mask) if self.listener.follow else None
            if (self.listener.thumb and self.mask & 8 and packet[0] == 17 and packet[2] == self.keys and packet[3] == 0):
                down = any(packet[i:i+2] == b"\x00\xd0" for i in range(4, 12, 2))
                if self.down and not down:
                    target = -1  # Include the mouse in the switch.
                self.down = down
            if target and not self.listener.stop.is_set():
                self.listener.callback(self.listener, self.source, target, time.monotonic())
        return packet

    def request(self, feature, fn, a=0, b=0, flags=0):
        return bytes((17, self.source[1], feature, fn*16+11, a, b, flags if b == 208 else 0, 0, 0, 0 if b == 208 else flags)) + bytes(10)

    def ask(self, *args):
        if self.listener.stop.is_set():
            return
        q = self.request(*args)
        if os.write(self.fd, q) != 20:
            raise OSError("Incomplete request")
        end = time.monotonic()+0.22
        while (wait := end-time.monotonic()) > 0 and not self.listener.stop.is_set():
            if not select.select([self.fd], [], [], wait)[0]:
                return
            packet = self.read()
            if len(packet) != 20 or packet[:2] != q[:2]:
                continue
            if packet[2:4] == q[2:4]:
                return packet
            if packet[2] == 255 and packet[3:5] == q[2:4]:
                return

    def subscribe(self):
        host = self.ask(0, 0, 24, 20)
        if not host or host[4] in (0, 255):
            return
        self.host = host[4]
        controls = self.ask(0, 0, 27, 4)
        if not controls or controls[4] in (0, 255):
            return
        keys = controls[4]
        if keys != self.keys:
            count = self.ask(keys, 0)
            if not count or count[4] > 96:
                return
            mask = 0
            for i in range(count[4]):
                key = self.ask(keys, 1, i)
                if not key:
                    return
                if key[4] == 0 and 209 <= key[5] <= 211 and key[12] & 4:
                    mask |= 1 << (key[5]-209)
                if key[4:6] == bytes((0, 208)) and key[8] & 0xa0 == 0x20:
                    mask |= 8
            self.keys, self.mask = keys, mask
            self.owned.clear()
            self.down = False
        if self.mask & 8 and self.listener.thumb:
            state = self.ask(keys, 2, 0, 208)
            if state and state[4:6] == bytes((0, 208)) and not state[6] & 0x55 and not state[7] and state[8] in (0, 208) and not state[9]:
                self.down = False
                self.owned.add(208)
                self.ask(keys, 3, 0, 208, 3)
        if not self.listener.follow:
            return
        for control in range(209, 212):
            if self.mask & (1 << (control-209)):
                state = self.ask(keys, 2, 0, control)
                if (state and state[4:6] == bytes((0, control))
                        and not state[6] & 5 and not state[9] & 1):
                    self.owned.add(control)
                    self.ask(keys, 3, 0, control, 3)

    def close(self):
        try:
            for control in self.owned:
                os.write(self.fd, self.request(self.keys, 3, 0, control, 2))
        except OSError:
            pass  # The device may already be on another computer.
        finally:
            os.close(self.fd)


class Listener(threading.Thread):
    def __init__(self, backend, callback, previous=None, follow=True, thumb=0):
        super().__init__(daemon=True)
        self.backend, self.callback, self.previous = backend, callback, previous
        self.follow, self.thumb = follow, thumb
        self.stop = threading.Event()

    def run(self):
        if self.previous:
            self.previous.join()
            self.previous = None
        endpoints = {}
        refresh = 0
        try:
            while not self.stop.is_set():
                if time.monotonic() >= refresh:
                    try:
                        devices = self.backend.devices()
                        if self.stop.is_set():
                            break
                    except OSError:
                        devices = []
                    for d in devices:
                        if not self.backend.ready(d) or self.stop.is_set():
                            continue
                        address = d.path, d.device_index
                        try:
                            if address not in endpoints:
                                endpoints[address] = Endpoint(d, self)
                            endpoints[address].subscribe()
                        except OSError:
                            if address in endpoints:
                                endpoints.pop(address).close()
                    refresh = time.monotonic() + (15 if endpoints else 4)
                ports = {ep.fd: ep for ep in endpoints.values()}
                for fd in select.select(list(ports), [], [], 0.2)[0]:
                    try:
                        ports[fd].read()
                    except OSError:
                        endpoints.pop(ports[fd].source).close()
                        refresh = 0
        finally:
            for ep in endpoints.values():
                ep.close()
