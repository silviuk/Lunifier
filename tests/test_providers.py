import os
import struct
from unittest.mock import Mock, patch
import pytest
from lunifier.hidpp import LogitechDevice, TransportType
from lunifier.providers import Huawei, Logitech, Tesmart, verify, packet


@pytest.mark.parametrize("value", ["", "8.8.8.8", "localhost", "::1", "127.0.0.1",
                                   "169.254.169.254", "10.1.1.255", "10.1.1.0", "172.32.0.1"])
def test_no_external_targets(value):
    with patch('socket.create_connection') as connect, pytest.raises(ValueError):
        Tesmart(value).send(1)
    connect.assert_not_called()


@pytest.mark.parametrize("channel", [1,2,3])
def test_packets(channel):
    with patch("socket.create_connection") as connect:
        Tesmart("192.168.1.10").send(channel)
        connect.return_value.__enter__.return_value.sendall.assert_called_once_with(bytes([170,187,3,1,channel,238]))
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
        with patch("lunifier.providers.verify",return_value=True):
            provider.send(channel)
        write.assert_called_once_with(99, bytes([17,2,8,16,channel-1]) + bytes(15))
        dev.vid = 0x12d1
        provider.send(channel)
        assert write.call_count == 1


def test_read_only_and_invalid():
    for value in (0,4,True,None,-1):
        with pytest.raises(ValueError):
            packet(value)
    with pytest.raises(ValueError):
        Huawei().send(2)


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


def test_monitor_requests_only_advertised_input():
    from lunifier.display_input import DisplayInput
    display = DisplayInput()
    with patch.object(display, "invoke", return_value="(vcp(10 60(0f 11) 62))") as invoke:
        assert display.discover() == "DisplayPort 1 · HDMI 1"
        assert "does not advertise" in display.send(3)
        assert invoke.call_count == 2
        display.send(2)
        invoke.assert_called_with("setvcp", "60", "17")
        with pytest.raises(ValueError):
            display.send(4)
