import os
from unittest.mock import Mock, patch
import pytest
from lunifier.hidpp import LogitechDevice, TransportType
from lunifier.providers import Huawei, Logitech, Tesmart, private_ip, packet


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
