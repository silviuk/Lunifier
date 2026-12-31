"""Temporary Bluetooth LE discovery. Never authorize a connection from a beacon."""
import hashlib
import secrets
from uuid import UUID
from gi.repository import Gio, GLib
from .paired import valid_peer

BLUEZ = "org.bluez"
ADAPTER = BLUEZ + ".Adapter1"
DEVICE = BLUEZ + ".Device1"
ADV = BLUEZ + ".LEAdvertisement1"
PATH = "/io/github/silviuk/Lunifier/Discovery"


def tag(prefix, mac):
    return hashlib.sha256(prefix + bytes.fromhex(mac.replace(":", ""))).digest()[:6]


def beacon(mac, channel, port):
    prefix = b"LUN3" + bytes([channel, port]) + secrets.token_bytes(4)
    return prefix + tag(prefix, mac)


def match(data, pairs):
    if (len(data) != 16 or data[:4] != b"LUN3" or not 1 <= (data[4] & 127) <= 3
            or not 1 <= data[5] <= 30):
        return
    for mac, name in pairs.items():
        if valid_peer(mac) and tag(data[:10], mac) == data[10:]:
            return mac, name, data[4] & 127, data[5], bool(data[4] & 128)


class Search:
    """A private BlueZ client so closing it releases only our discovery and advertisement."""
    def __init__(self, found, finished):
        self.found, self.finished = found, finished
        self.bus = None
        self.timer = 0
        self.seen = set()
        self.advertising = False
        self.scanning = False

    def start(self, channel, port):
        try:
            flags = Gio.DBusConnectionFlags
            self.bus = Gio.DBusConnection.new_for_address_sync(
                Gio.dbus_address_get_for_bus_sync(Gio.BusType.SYSTEM, None),
                flags.AUTHENTICATION_CLIENT | flags.MESSAGE_BUS_CONNECTION, None, None)
            self.bus.set_exit_on_close(False)
            self.timer = GLib.timeout_add_seconds(30, self.stop)
            def setup(bus, result):
                if not self.bus:
                    return
                try:
                    objects = bus.call_finish(result).unpack()[0]
                    path = next(p for p, obj in objects.items() if obj.get(ADAPTER, {}).get("Powered"))
                    mac = objects[path][ADAPTER]["Address"]
                    self.pairs = {d["Address"]: d.get("Alias", d["Address"]) for p, obj in objects.items()
                                  if p.startswith(path + "/") and (d := obj.get(DEVICE)) and d.get("Paired")}
                    self.register(path, str(UUID(bytes=beacon(mac, channel, port))))
                except (GLib.Error, KeyError, ValueError, StopIteration):
                    self.stop()
            self.bus.call(BLUEZ, "/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects",
                          None, None, 0, 4000, None, setup)
        except GLib.Error:
            self.stop()

    def register(self, path, uuid):
        xml = f"""<node><interface name="{ADV}">
            <method name="Release"/>
            <property name="Type" type="s" access="read"/>
            <property name="ServiceUUIDs" type="as" access="read"/>
            </interface></node>"""
        props = {"Type": GLib.Variant("s", "broadcast"), "ServiceUUIDs": GLib.Variant("as", [uuid])}
        self.bus.register_object(PATH, Gio.DBusNodeInfo.new_for_xml(xml).interfaces[0],
                                 lambda *args: args[-1].return_value(None),
                                 lambda *args: props.get(args[-1]), None)
        def changed(bus, sender, obj, interface, signal, args):
            if not self.bus:
                return
            values = args.unpack()
            if signal == "InterfacesAdded":
                if values[0].startswith(path + "/"):
                    self.inspect(values[1].get(DEVICE, {}))
            elif obj.startswith(path + "/") and values[0] == DEVICE:
                self.inspect(values[1])
        for signal in ("PropertiesChanged", "InterfacesAdded"):
            self.bus.signal_subscribe(BLUEZ, None, signal, None, None, 0, changed)
        def complete(bus, result, operation):
            if not self.bus:
                return
            try:
                bus.call_finish(result)
                if operation == "RegisterAdvertisement":
                    self.advertising = True
                else:
                    self.scanning = True
            except GLib.Error:
                pass
        self.bus.call(BLUEZ, path, BLUEZ + ".LEAdvertisingManager1", "RegisterAdvertisement",
                      GLib.Variant("(oa{sv})", (PATH, {})), None, 0, 5000, None, complete, "RegisterAdvertisement")
        self.bus.call(BLUEZ, path, ADAPTER, "StartDiscovery", None, None, 0, 5000, None, complete, "StartDiscovery")

    def inspect(self, props):
        candidates = [bytes(props.get("ManufacturerData", {}).get(65535, []))]
        for value in props.get("UUIDs", []):
            try:
                candidates.append(UUID(value).bytes)
            except ValueError:
                continue
        for data in candidates:
            peer = match(data, self.pairs)
            if peer and peer[0] not in self.seen:
                self.seen.add(peer[0])
                self.found(*peer)

    def stop(self):
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        if self.bus:
            bus, self.bus = self.bus, None
            bus.close(None, None)
        self.finished(bool(self.seen), self.scanning and self.advertising)
        return False
