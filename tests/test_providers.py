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
