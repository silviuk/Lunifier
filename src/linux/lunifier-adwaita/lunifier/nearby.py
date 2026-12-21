"""Short-lived address exchange. A beacon never grants access."""
import asyncio
import threading
from .paired import valid_peer
from .bt_link import parse_lunifier_beacon


def beacon(mac, port, name):
    if not valid_peer(mac) or not 1 <= port <= 30:
        raise ValueError("Invalid address or port")
    return (b"LUNI" + bytes([1, port]) + bytes.fromhex(mac.replace(":", "")) +
            bytes(4) + name.encode()[:8].decode(errors="ignore").encode())


def read_beacon(data):
    if not 16 <= len(data) <= 31:
        return None
    item = parse_lunifier_beacon(data)
    if (item and item["version"] == 1 and valid_peer(item["mac"])
            and 1 <= item["port"] <= 30):
        name = "".join(c for c in item["name"] if c.isalnum() or c in " -_.")
        return item["mac"], item["port"], name


AD = "org.bluez.LEAdvertisement1"
MANAGER = "org.bluez.LEAdvertisingManager1"
XML = f"""<node><interface name="{AD}">
  <method name="Release"/>
  <property name="Type" type="s" access="read"/>
  <property name="ManufacturerData" type="a{{qv}}" access="read"/>
</interface></node>"""


class ShareAddress:
    def __init__(self, port, name, finished):
        from gi.repository import Gio, GLib
        self.finished = finished
        self.bus = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
        objects = self.bus.call_sync("org.bluez", "/", "org.freedesktop.DBus.ObjectManager",
                                     "GetManagedObjects", None, None, 0, 1500, None).unpack()[0]
        self.adapter, address = next((path, obj["org.bluez.Adapter1"]["Address"])
                                     for path, obj in objects.items() if MANAGER in obj
                                     and obj["org.bluez.Adapter1"]["Powered"])
        payload = beacon(address, port, name)
        props = {"Type": GLib.Variant("s", "broadcast"),
                 "ManufacturerData": GLib.Variant("a{qv}", {65535: GLib.Variant("ay", list(payload))})}
        self.path = f"/io/github/silviuk/Lunifier/adv{id(self)}"
        self.info = Gio.DBusNodeInfo.new_for_xml(XML)
        self.handle = self.bus.register_object(self.path, self.info.interfaces[0], self.release,
                                               lambda *args: props.get(args[-1]), None)
        self.timer = GLib.timeout_add_seconds(60, self.stop)
        try:
            self.bus.call("org.bluez", self.adapter, MANAGER, "RegisterAdvertisement",
                          GLib.Variant("(oa{sv})", (self.path, {})), None, 0, 5000, None, self.ready)
        except Exception:
            self.stop(True)
            raise

    def ready(self, bus, result, *_):
        try:
            bus.call_finish(result)
        except Exception:
            self.stop(True)

    def release(self, *args):
        args[-1].return_value(None)
        self.stop(False, True)

    def stop(self, failed=False, released=False):
        from gi.repository import GLib
        if self.handle:
            handle, self.handle = self.handle, 0
            GLib.source_remove(self.timer)
            self.bus.unregister_object(handle)
            if not released:
                self.bus.call("org.bluez", self.adapter, MANAGER, "UnregisterAdvertisement",
                              GLib.Variant("(o)", (self.path,)), None, 0, 5000, None, None)
            self.finished(failed)
        return False


def add_discovery(desk, group):
    from gi.repository import GLib, Adw
    start = "Share address for 60 seconds"
    warning = "Broadcasts your Bluetooth address, port and computer name."
    advertise = Adw.ActionRow(title=start, subtitle=warning, activatable=True)
    scan = Adw.ActionRow(title="Find nearby computers", activatable=True)
    group.add(advertise)
    group.add(scan)
    rows = []
    desk.broadcast = None

    def finished(failed):
        desk.broadcast = None
        if not desk.closed:
            advertise.set_title(start)
            advertise.set_subtitle("Check Bluetooth or enter the address manually." if failed else warning)

    def toggle(*_):
        if desk.broadcast:
            desk.broadcast.stop()
            return
        try:
            desk.broadcast = ShareAddress(int(desk.port.get_value()), desk.host.get_text(), finished)
            advertise.set_title("Stop sharing address")
            advertise.set_subtitle(warning)
        except Exception:
            finished(True)

    def clear():
        while rows:
            group.remove(rows.pop())

    def pick(_, mac, port):
        if not desk.link.get_active():
            desk.address.set_text(mac)
            desk.port.set_value(port)
            clear()

    def display(items, message):
        if desk.closed:
            return
        scan.set_sensitive(True)
        scan.set_subtitle(message)
        for mac, port, name in items:
            row = Adw.ActionRow(title=f"{name} · {mac} · port {port}", use_markup=False, activatable=True)
            row.connect("activated", pick, mac, port)
            group.add(row)
            rows.append(row)

    def search():
        try:
            from bleak import BleakScanner
            found = set()

            def receive(_, adv):
                item = read_beacon(adv.manufacturer_data.get(65535, b""))
                if item and len(found) < 20:
                    found.add(item)

            async def collect():
                async with BleakScanner(receive):
                    await asyncio.sleep(6)
            asyncio.run(collect())
            GLib.idle_add(display, sorted(found), "Check the selected address before connecting." if found
                          else "No computers found. Share the address on the other computer first.")
        except Exception:
            GLib.idle_add(display, [], "Check Bluetooth and python3-bleak, or enter the address manually.")

    def find(*_):
        clear()
        scan.set_sensitive(False)
        scan.set_subtitle("Looking for Lunifier…")
        threading.Thread(target=search, daemon=True).start()

    advertise.connect("activated", toggle)
    scan.connect("activated", find)
