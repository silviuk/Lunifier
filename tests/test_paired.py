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
    socket.recv.side_effect = [b'{"type":"CLIPBOARD_SYNC"}\n{"type":"SWITCH_', b'READY"}\n', b"x"*65537, b""]
    peer._read(socket)
    peer._process_message.assert_called_once_with({"type":"SWITCH_READY"},socket)
    assert not peer.is_connected
