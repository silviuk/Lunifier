import os
import struct
import threading
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import Mock, patch
import pytest
from lunifier.hidpp import LogitechDevice, TransportType
from lunifier.providers import Huawei, Logitech, verify, validate_channel


@pytest.mark.parametrize("channel", [1,2,3])
def test_packets(channel):
    dev = LogitechDevice("Keys", b"/dev/hidraw3", TransportType.BOLT, 2)
    dev.is_active = True
    engine = Mock()
    engine.scan_devices.return_value = [dev]
    provider = Logitech(engine, TransportType.BOLT)
    with patch.object(os, "open", return_value=99) as opened, patch.object(os, "close"), patch.object(os, "write", return_value=20) as write:
        provider.send(channel)
        opened.assert_not_called()
        dev._change_host_feature_resolved = True
        dev.change_host_feature_index = 8
        with patch("lunifier.providers.verify",return_value=True), patch("lunifier.providers.awake_slots",return_value=[]):
            provider.send(channel)
        write.assert_called_once_with(99, bytes([17,2,8,16,channel-1]) + bytes(15))
        dev.vid = 0x12d1
        provider.send(channel)
        assert write.call_count == 1


def test_read_only_and_invalid():
    for value in (0,4,True,None,-1):
        with pytest.raises(ValueError):
            validate_channel(value)
    with pytest.raises(ValueError):
        Huawei().send(2)


def ready_device(name, path, slot):
    dev = LogitechDevice(name, path, TransportType.BOLT, slot, pid=0xc548)
    dev.is_active = dev._change_host_feature_resolved = True
    dev.change_host_feature_index = 8
    return dev


def test_prepare_joins_inflight_scan_and_verifies_before_switch():
    dev = ready_device("Mouse", b"/dev/hidraw3", 1)
    engine = Mock()
    entered, release = threading.Event(), threading.Event()
    def scan(**kwargs):
        entered.set()
        assert release.wait(2)
        return [dev]
    engine.scan_devices.side_effect = scan
    with ThreadPoolExecutor(2) as pool, patch.object(Logitech,"topology",return_value=()), \
            patch("lunifier.providers.awake_slots",return_value=[]), patch("lunifier.providers.verify",return_value=False) as verify_live, \
            patch.object(os,"open",return_value=99), patch.object(os,"close"), patch.object(os,"write") as write:
        engine._executor = pool
        provider = Logitech(engine)
        provider.prepare()
        assert entered.wait(1)
        provider.prepare()
        assert not verify_live.called and not write.called
        release.set()
        assert "Skipped" in provider.send(2)
        verify_live.assert_called_once_with(99,dev)
        assert not provider.all_sent and not write.called and engine.scan_devices.call_count == 1
        provider.send(2)
        assert engine.scan_devices.call_count == 2


@pytest.mark.parametrize("reason",["removed","expired","empty","failed"])
def test_prepared_scan_fallback(reason):
    engine = Mock()
    dev = ready_device("Mouse", b"/dev/hidraw3", 1)
    first = {"empty":[],"failed":OSError()}.get(reason,[dev])
    engine.scan_devices.side_effect = [first,[]]
    with ThreadPoolExecutor(2) as pool, patch.object(Logitech,"topology",side_effect=[(1,), (2,) if reason=="removed" else (1,)]):
        engine._executor = pool
        provider = Logitech(engine)
        provider.prepare()
        if reason=="expired":
            started, future = provider._prepared
            provider._prepared = started-31, future
        assert provider.send(2) == "No matching devices."
        assert engine.scan_devices.call_count == 2 and not provider.all_sent


def test_independent_paths_overlap_but_shared_slots_stay_serial():
    engine = Mock()
    engine.scan_devices.return_value = [ready_device("A",b"/dev/hidraw1",1),
        ready_device("B",b"/dev/hidraw1",2),ready_device("C",b"/dev/hidraw2",1)]
    parallel = threading.Barrier(2)
    completed = []
    def send(d, channel):
        if d.name in ("A","C"):
            parallel.wait(timeout=2)
        else:
            assert "A" in completed
        completed.append(d.name)
        return "Unavailable" if d.name=="B" else "Sent"
    with ThreadPoolExecutor(2) as pool, patch("lunifier.providers.awake_slots",return_value=[]):
        engine._executor = pool
        provider = Logitech(engine)
        provider._send_one = send
        assert provider.send(2).splitlines() == ["A · Bolt · slot 1 · Sent","B · Bolt · slot 2 · Unavailable","C · Bolt · slot 1 · Sent"]
        assert not provider.all_sent


def test_verify_identity_and_live_feature():
    dev = LogitechDevice("Keys", b"/dev/hidraw3", TransportType.BOLT, 2)
    dev.change_host_feature_index = 8
    with patch("fcntl.ioctl") as identity, patch("os.write", return_value=20) as write, \
            patch("os.read") as read, patch("select.select", return_value=([99], [], [])):
        identity.return_value = struct.pack("=IHH", 3, 0x12d1, 0x10c4)
        assert not verify(99, dev)
        write.assert_not_called()
        identity.return_value = struct.pack("=IHH", 3, 0x046d, 0xc548)
        read.side_effect = [bytes([17, 1, 0, 13, 8]) + bytes(15), b""]
        assert not verify(99, dev)
        read.side_effect = [bytes([17, 2, 0, 13, 9]) + bytes(15)]
        assert not verify(99, dev)
        read.side_effect = [bytes([17, 2, 0, 13, 8]) + bytes(15)]
        assert verify(99, dev)


def test_wake_after_preparation_and_missing_slot():
    engine = Mock()
    first = ready_device("Mouse", b"/dev/hidraw7", 1)
    second = ready_device("Keyboard", first.path, 2)
    engine.scan_devices.return_value = [first]
    backend = Logitech(engine)
    backend._send_one = Mock(return_value="Sent")
    with ThreadPoolExecutor(2) as pool, patch.object(Logitech,"topology",return_value=()), \
            patch("lunifier.providers.awake_slots",side_effect=[[second],[],OSError(),[second]]):
        engine._executor = pool
        backend.prepare()
        assert "Keyboard" in backend.send(2)
        assert backend.all_sent
        assert [x.args[0].device_index for x in backend._send_one.call_args_list] == [1,2]
        assert "No response" in backend.send(3) and not backend.all_sent
        assert "Could not check" in backend.send(2) and not backend.all_sent
        backend._send_one.side_effect = ["No response","Sent"]
        assert "Keyboard" in backend.send(2) and not backend.all_sent


def test_only_verified_new_slots_are_added():
    from lunifier.providers import awake_slots
    first = ready_device("Mouse",b"/dev/hidraw7",1)
    def reply(slot, feature, code=14):
        return bytes([17,slot,0,code,feature])+bytes(15)
    with patch.object(os,"open",return_value=99), patch.object(os,"close"), \
            patch("lunifier.providers.matches_receiver",return_value=True), \
            patch.object(os,"write",return_value=20) as write, \
            patch("select.select",return_value=([99],[],[])), \
            patch.object(os,"read",side_effect=[reply(1,8),reply(2,255),reply(2,9,13),reply(2,7)]):
        result = awake_slots(first,{1,3,4,5,6})
        assert [(d.device_index,d.change_host_feature_index) for d in result]==[(2,7)]
        write.assert_called_once_with(99,bytes([17,2,0,14,24,20])+bytes(14))
        assert first.device_index==1 and first.change_host_feature_index==8


def test_channel_query_uses_active_host_not_receiver_slot():
    from lunifier.providers import current_channel
    dev = ready_device("M720", b"/dev/hidraw7", 3)
    def reply(slot, feature, code, count, index):
        return bytes((17,slot,feature,code,count,index)) + bytes(14)
    with patch.object(os,"open",return_value=99), patch.object(os,"close"), \
            patch("lunifier.providers.verify",return_value=True), patch.object(os,"write",return_value=20) as write, \
            patch("lunifier.providers.select.select",return_value=([99],[],[])), patch.object(os,"read") as read:
        feature = dev.change_host_feature_index
        read.side_effect = [reply(1,feature,12,3,2), reply(3,feature,0,3,2),
                            reply(3,feature,12,3,3), reply(3,feature,12,3,0)]
        assert current_channel(dev) == 1
        write.assert_called_once_with(99,bytes((17,3,feature,12))+bytes(16))
        read.side_effect = [reply(3,feature,12,0,0),b""]
        assert current_channel(dev) is None


def test_follow_excludes_the_source_from_fallback():
    keyboard, mouse = [ready_device("Logitech", b"/dev/hidraw3", i) for i in (1, 3)]
    backend = Logitech(Mock())
    backend.engine.scan_devices.return_value = [keyboard, mouse]
    with patch.object(backend, "_send_one", return_value="Sent") as send, \
            patch("lunifier.providers.awake_slots", return_value=[]) as probe:
        backend.send(2, (keyboard.path, 1))
        send.assert_called_once_with(mouse, 2)
        probe.assert_called_once_with(mouse, {1, 3})


def test_opt_in_and_release():
    from lunifier.easy_switch import Endpoint, host_event
    endpoint = Endpoint.__new__(Endpoint)
    endpoint.host = endpoint.keys = endpoint.mask = 0
    endpoint.listener = Mock(thumb=0, follow=True)
    endpoint.owned, endpoint.source, endpoint.fd = set(), (b"/dev/hidraw1", 1), 93
    def reply(feature, fn, a=0, b=0, flags=0):
        packet = bytearray(endpoint.request(feature, fn, a, b, flags))
        if not feature:
            packet[4] = 9 if a == 24 else 10
        elif not fn:
            packet[4] = 3
        elif fn == 1:
            packet[4], packet[5], packet[12] = 0, 209+a, 4
        elif fn == 2:
            packet[9], packet[6] = int(b == 209), int(b == 211)
        else:
            assert fn == 3 and b == 210 and flags == 3
        return packet
    endpoint.ask = reply
    endpoint.subscribe()
    assert endpoint.owned == {210}
    with patch("os.write") as write, patch("os.close"):
        endpoint.close()
        write.assert_called_once_with(93, bytes([17,1,10,59,0,210,0,0,0,2])+bytes(10))
    for control in range(209,212):
        msg = bytes([17,1,10,32,0,control,1])+bytes(13)
        assert host_event(msg,9,10,7) == control-208
        assert not host_event(msg,9,10,0)
        assert not host_event(msg[:6]+bytes(14),9,10,7)
        assert not host_event(msg[:-1],9,10,7)
    assert host_event(bytes([17,1,9,0,2,0])+bytes(14),9,10,0) == 1
    assert not host_event(bytes([17,1,9,0,2,3])+bytes(14),9,10,0)


def test_drag_and_modifiers():
    from lunifier.edge_detector import allows_input
    for modifier, valid in enumerate((0,4,1,8,64)):
        assert allows_input(modifier, valid | 2 | 16)
        assert not allows_input(modifier, None)
        for button in range(8,13):
            assert not allows_input(modifier, valid | (1 << button))
        if modifier:
            assert not allows_input(modifier, 0)
            assert not allows_input(modifier, valid | 5)


def test_thumb_cycles():
    from lunifier.easy_switch import next_channel
    assert [[next_channel(choice, home) for home in (1, 2, 3)] for choice in range(5)] == [
        [0, 0, 0], [2, 1, 0], [3, 0, 1], [0, 3, 2], [2, 3, 1]]
    for invalid in (-1, 5, None, True, '1'):
        assert not next_channel(invalid, 1)


@pytest.mark.parametrize("enabled,flags,expected", [(True,0,1),(True,17,1),(False,0,0)])
def test_thumb_release_and_restore(enabled, flags, expected):
    from lunifier.easy_switch import Endpoint
    listener = Mock(thumb=2 if enabled else 0, follow=False)
    listener.stop.is_set.return_value = False
    dev = ready_device("M720", b"/dev/hidraw7", 3)
    with patch("os.open", return_value=99), patch("lunifier.easy_switch.matches_receiver",return_value=True):
        endpoint = Endpoint(dev, listener)
    changes = []
    def reply(feature, fn, a=0, b=0, bits=0):
        packet = bytearray(endpoint.request(feature, fn, a, b, bits))
        if not feature:
            packet[4] = 9 if a == 24 else 11
        elif not fn:
            packet[4] = 1
        elif fn == 1:
            packet[5], packet[8] = 208, 0x71
        elif fn == 2:
            packet[6], packet[8] = flags, 208
        else:
            changes.append(packet)
        return packet
    endpoint.ask = reply
    endpoint.subscribe()
    press = bytes([17,3,11,0,0,208])+bytes(14)
    up = bytes([17,3,11,0])+bytes(16)
    with patch("os.read", side_effect=[up, press, press, up, up, bytes([17,3,9,0,0,2])+bytes(14)]):
        for i in range(6):
            endpoint.read()
    assert listener.callback.call_count == expected
    if expected:
        assert listener.callback.call_args.args[:3] == (listener,(dev.path,3),-1)
    with patch("os.close"), patch("os.write") as write:
        endpoint.close()
        if enabled and not flags:
            assert changes == [bytes([17,3,11,59,0,208,3])+bytes(13)]
            write.assert_called_once_with(99,bytes([17,3,11,59,0,208,2])+bytes(13))
        else:
            assert not changes
            write.assert_not_called()
