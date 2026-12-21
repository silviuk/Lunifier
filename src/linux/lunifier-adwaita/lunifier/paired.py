"""Explicit, paired RFCOMM transport. No in-app advertising or pairing."""
import json
import math
import re
import socket
import threading
from .bt_link import BluetoothLink


def valid_peer(address):
    return bool(isinstance(address, str) and re.fullmatch(r"(?:[a-fA-F0-9]{2}:){5}[a-fA-F0-9]{2}", address)
                and address.upper() not in ("00:00:00:00:00:00", "FF:FF:FF:FF:FF:FF"))


def safe_text(value):
    return value if isinstance(value, str) and 0 < len(value) <= 4096 and "\x00" not in value else None


def entry(edge, ratio):
    if type(ratio) not in (int,float) or not math.isfinite(ratio) or not 0 <= ratio <= 1:
        return None
    return {"left":"right", "right":"left", "top":"bottom", "bottom":"top", "manual":"manual"}.get(edge)


class PairedLink(BluetoothLink):
    def begin(self, home, remote):
        if not valid_peer(self.peer_mac) or home not in (1,2,3) or remote not in (1,2,3) or home == remote:
            raise ValueError("Choose two different channels and a Bluetooth address.")
        self.local_channel = home
        self.done = threading.Event()
        self._running = True
        threading.Thread(target=self._serve, args=(home < remote,), daemon=True).start()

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
                        self._process_message(msg, conn)
                if len(buf) > 65536:
                    return
        finally:
            self._close_conn(conn)
