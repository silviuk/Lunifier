from unittest.mock import Mock
import threading
import pytest
from lunifier.paired import PairedLink, entry, valid_peer, safe_text

MAC = "10:23:45:67:89:AB"


def test_invalid_pairs():
    assert valid_peer(MAC)
    for mac in ["", MAC+" ", "00:00:00:00:00:00", "FF:FF:FF:FF:FF:FF", "localhost"]:
        assert not valid_peer(mac)
    with pytest.raises(ValueError):
        PairedLink("test", MAC).begin(1, 1)
    assert entry("left", 0.4) == "right"
    for value in (float("nan"), -1, True, 2):
        assert entry("left", value) is None
    for value in (None, {}, "", "a"*4097, "abc\0"):
        assert not safe_text(value)


def test_paired_frames():
    peer = PairedLink("test", MAC)
    peer.done = threading.Event()
    peer._process_message = Mock()
    socket = Mock()
    socket.getpeername.return_value = ("10:23:45:67:89:AC", 5)
    peer._read(socket)
    socket.recv.assert_not_called()
    socket.getpeername.return_value = (MAC, 5)
    socket.recv.side_effect = [b'{"type":"CLIPBOARD_SYNC"}\n{"type":"SWITCH_', b'READY"}\n{"type":"SWITCH_READY","id":"not-hex"}\n{"type":"SWITCH_READY","id":"0123456789abcdef0123456789abcdef"}\n', b"x"*65537, b""]
    peer._read(socket)
    peer._process_message.assert_called_once_with({"type":"SWITCH_READY","id":"0123456789abcdef"*2},socket)
    assert not peer.is_connected

def test_end_to_end_motion_gates_text():
    import json
    a, b = PairedLink("A", MAC), PairedLink("B", MAC)
    a.local_channel, b.local_channel = 1, 2
    left, right = Mock(), Mock()
    left.getpeername.return_value = right.getpeername.return_value = (MAC, 5)
    a._set_active_conn(left)
    b._set_active_conn(right)
    moved = threading.Event()
    ready = threading.Event()
    b.movement = lambda: int(moved.is_set())
    right.sendall.side_effect = lambda _: ready.set()
    read, receive = Mock(return_value="test text"), Mock()
    b.on_switch_received = receive
    assert a.confirm_switch(2, "left", 0.25, read)
    b._process_message(json.loads(left.sendall.call_args.args[0]),right)
    read.assert_not_called()
    moved.set()
    assert ready.wait(1)
    response = json.loads(right.sendall.call_args.args[0])
    a._process_message(response, left)
    a._process_message(response, left)
    read.assert_called_once()
    payload = json.loads(left.sendall.call_args.args[0])
    b._process_message(payload, right)
    b._process_message(payload, right)
    receive.assert_called_once_with("left", 0.25, "test text")

def test_cross_desktop_formats():
    from lunifier.paired import normalize_peer
    assert normalize_peer(" 10-23-45-67-89-ab ") == MAC
    assert safe_text("🎧"*2048)
    assert safe_text("🎧"*2049) is None
    assert safe_text("\ud800") is None

def test_adjacent_arrival():
    from lunifier.monitors import MonitorInfo, get_monitor_for_point, get_virtual_desktop_bounds
    from lunifier.clipboard import CursorManager
    left = MonitorInfo(id="0", left=-1920, top=0, right=0, bottom=1080)
    right = MonitorInfo(id="1", left=0, top=-300, right=2560, bottom=1140)
    assert get_monitor_for_point([left,right], 0, 100) == right
    assert get_monitor_for_point([left,right], -1, 100) == left
    cursor = Mock()
    CursorManager.position_cursor_at_entry(cursor, "bottom", 1, get_virtual_desktop_bounds([left]))
    cursor.set_cursor_pos.assert_called_once_with(-13,1020)

def test_slow_clipboard_cannot_outlive_handoff(monkeypatch):
    from lunifier import bt_link
    link = PairedLink("A", MAC)
    conn = Mock()
    conn.getpeername.return_value = (MAC, 5)
    link._set_active_conn(conn)
    now = [0.]
    monkeypatch.setattr(bt_link.time, "monotonic", lambda: now[0])
    def slow_read():
        now[0] = 2.01
        return "too late"
    assert link.confirm_switch(2, "manual", 0.5, slow_read)
    now[0] = 1.8
    link._process_message({"type":"SWITCH_READY", "id":link._pending[1]}, conn)
    assert conn.sendall.call_count == 1
