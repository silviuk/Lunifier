"""Explicit, paired RFCOMM transport. No in-app advertising or pairing."""
import json
import math
import re
import socket
import threading
import time
from .bt_link import BluetoothLink


def normalize_peer(address):
    return address.strip().replace("-", ":").upper()


def valid_peer(address):
    return bool(isinstance(address, str) and re.fullmatch(r"(?:[a-fA-F0-9]{2}:){5}[a-fA-F0-9]{2}", address)
                and address.upper() not in ("00:00:00:00:00:00", "FF:FF:FF:FF:FF:FF"))


def safe_text(value):
    if not isinstance(value, str) or not 0 < len(value) <= 4096 or "\x00" in value:
        return None
    try:
        return value if len(value.encode("utf-16-le")) <= 8192 else None
    except UnicodeError:
        return None


def entry(edge, ratio):
    if type(ratio) not in (int,float) or not math.isfinite(ratio) or not 0 <= ratio <= 1:
        return None
    if not isinstance(edge, str):
        return None
    return {"left":"right", "right":"left", "top":"bottom", "bottom":"top", "manual":"manual"}.get(edge)


class PairedLink(BluetoothLink):
    def _await_motion(self, request, baseline):
        if getattr(self, "observe", None):
            self.observe()
        super()._await_motion(request, baseline)

    def begin(self, home, remote):
        if not valid_peer(self.peer_mac) or home not in (1,2,3) or remote not in (1,2,3) or home == remote:
            raise ValueError("Choose two different channels and a Bluetooth address.")
        self.local_channel = home
        self.done = threading.Event()
        self._running = True
        threading.Thread(target=self._serve, args=(getattr(self, "listen_only", False) or home < remote,), daemon=True).start()

    def stop(self):
        self.done.set()
        super().stop()

    def _serve(self, listen):
        while not self.done.is_set():
            try:
                with socket.socket(socket.AF_BLUETOOTH, socket.SOCK_STREAM, socket.BTPROTO_RFCOMM) as port:
                    # SOL_BLUETOOTH, BT_SECURITY, BT_SECURITY_MEDIUM (encrypted link).
                    port.setsockopt(274, 4, bytes([2, 0]))
                    port.settimeout(4)
                    self._server_sock = port
                    if listen:
                        port.bind(("00:00:00:00:00:00", self.rfcomm_port))
                        port.listen(1)
                        while not self.done.is_set():
                            try:
                                conn, _ = port.accept()
                            except socket.timeout:
                                continue
                            with conn:
                                self._read(conn)
                    else:
                        port.connect((self.peer_mac, self.rfcomm_port))
                        self._read(port)
            except (OSError, ValueError, RecursionError, TypeError, OverflowError, AttributeError):
                if self.on_peer_status_changed:
                    self.on_peer_status_changed(False)
            finally:
                self._close_conn()
            self.done.wait(3)

    def _read(self, conn):
        if not self._configured(conn) or self.done.is_set():
            return
        conn.settimeout(1)
        self._set_active_conn(conn)
        try:
            last_probe = -10.0
            buf = b""
            while not self.done.is_set():
                try:
                    data = conn.recv(4096)
                except socket.timeout:
                    continue
                if not data:
                    return
                buf += data
                while b"\n" in buf:
                    line, buf = buf.split(b"\n", 1)
                    if len(line) > 65536:
                        return
                    msg = json.loads(line.decode("utf-8"))
                    if isinstance(msg, dict) and msg.get("type") in ("SWITCH_OUT", "SWITCH_READY", "SWITCH_PROBE"):
                        if not isinstance(msg.get("id"), str) or not re.fullmatch("[0-9a-fA-F]{32}", msg["id"]):
                            continue
                        if msg["type"] == "SWITCH_OUT" and not entry(msg.get("exit_edge"), msg.get("ratio")):
                            continue
                        if msg["type"] == "SWITCH_PROBE":
                            if type(msg.get("channel")) is not int or time.monotonic() - last_probe < 0.25:
                                continue
                            last_probe = time.monotonic()
                        self._process_message(msg, conn)
                if len(buf) > 65536:
                    return
        finally:
            self._close_conn(conn)
