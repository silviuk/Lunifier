"""Exercise the two ends of a handoff without hardware or a real clipboard."""
import json
import threading
import time
from types import SimpleNamespace
from unittest.mock import Mock

import pytest

from lunifier.app import LunifierApp
from lunifier.bt_link import BluetoothLink
from lunifier.hidpp import SwitchResult


def link(channel):
    peer = BluetoothLink(host_name="test", peer_mac="00:11:22:33:44:55")
    peer.local_channel = channel
    sock = Mock()
    sock.getpeername.return_value = (peer.peer_mac, 5)
    peer._set_active_conn(sock)
    return peer, sock


@pytest.mark.parametrize("results", [{}, {"a": SwitchResult.FAILED},
    {"a": SwitchResult.SENT, "b": SwitchResult.OFFLINE},
    {"a": SwitchResult.DENIED}, {"a": SwitchResult.TIMEOUT}])
def test_incomplete_switch(results):
    peer, sock = link(1)
    LunifierApp._finish_switch(SimpleNamespace(bt_link=peer), results, 2, "right", .5)
    sock.sendall.assert_not_called()


def test_confirmed_handoff():
    a, sa = link(1)
    b, sb = link(2)
    read = Mock(return_value="dummy")
    b.on_switch_received = Mock()
    ready = threading.Event()
    sb.sendall.side_effect = lambda data: ready.set()
    b.movement = Mock(return_value=4)
    assert a.confirm_switch(2, "right", .75, read)
    probe = json.loads(sa.sendall.call_args.args[0])
    assert "clipboard" not in probe
    b._process_message(dict(probe, channel=3), sb)
    assert b._incoming is None
    b._process_message(probe, sb)
    assert not ready.wait(.06)
    read.assert_not_called()
    b.movement.return_value = 5
    assert ready.wait(1)
    ack = json.loads(sb.sendall.call_args.args[0])
    a._process_message(dict(ack, id="f" * 32), sa)
    a._process_message(ack, Mock())
    read.assert_not_called()
    a._process_message(ack, sa)
    a._process_message(ack, sa)
    read.assert_called_once()
    transfer = json.loads(sa.sendall.call_args.args[0])
    b._process_message(transfer, sb)
    b._process_message(transfer, sb)
    b.on_switch_received.assert_called_once_with("right", .75, "dummy")


def test_stale_and_unsolicited():
    a, sock = link(1)
    read = Mock()
    a.on_switch_received = Mock()
    a.confirm_switch(2, "right", .75, read)
    token = a._pending[1]
    a._pending = (sock, token, time.monotonic() - 1, "right", .75, read)
    a._process_message({"type": "SWITCH_READY", "id": token}, sock)
    a._process_message({"type": "SWITCH_OUT", "id": token}, sock)
    a._process_message({"type": "SWITCH_OUT"}, sock)
    read.assert_not_called()
    a.on_switch_received.assert_not_called()
