"""Run via dbus-run-session. Simulate BlueZ without turning on the system Bluetooth radio."""
import os
from gi.repository import Gio, GLib
from lunifier.discovery import ADAPTER, ADV, BLUEZ, DEVICE, Search, beacon, match
from uuid import UUID

os.environ["DBUS_SYSTEM_BUS_ADDRESS"] = os.environ["DBUS_SESSION_BUS_ADDRESS"]
bus = Gio.bus_get_sync(Gio.BusType.SESSION)
adapter = "/org/bluez/hci0"
mac = "10:23:45:67:89:AB"
peer = "AB:12:34:56:78:90"
properties = {"Address": GLib.Variant("s",peer), "Paired": GLib.Variant("b",True),
              "Alias": GLib.Variant("s","Office")}
objects = {adapter:{ADAPTER:{"Powered":GLib.Variant("b",True), "Address":GLib.Variant("s",mac)}},
           adapter+"/dev_a":{DEVICE:properties}}
loop = GLib.MainLoop()
result = []
scan = Search(lambda *item:result.append(item), lambda *args:loop.quit())


def handle(conn, sender, path, interface, method, params, invocation):
    if method == "GetManagedObjects":
        invocation.return_value(GLib.Variant("(a{oa{sa{sv}}})",(objects,)))
    elif method == "StartDiscovery":
        invocation.return_value(None)
    elif method == "RegisterAdvertisement":
        def check(bus, task):
            props = bus.call_finish(task).unpack()[0]
            assert props["Type"] == "broadcast"
            assert match(UUID(props["ServiceUUIDs"][0]).bytes, {mac:"Local"}) == (mac,"Local",1,5,False)
            invocation.return_value(None)
            event = {"ManufacturerData":GLib.Variant("a{qv}",{65535:GLib.Variant("ay",beacon(peer,2,7))})}
            bus.emit_signal(None,adapter+"/dev_a","org.freedesktop.DBus.Properties","PropertiesChanged",
                            GLib.Variant("(sa{sv}as)",(DEVICE,event,[])))
            GLib.timeout_add(200,scan.stop)
        bus.call(sender,params.unpack()[0],"org.freedesktop.DBus.Properties","GetAll",
                 GLib.Variant("(s)",(ADV,)),None,0,2000,None,check)


for path, xml in [
    ("/", '<interface name="org.freedesktop.DBus.ObjectManager"><method name="GetManagedObjects"><arg type="a{oa{sa{sv}}}" direction="out"/></method></interface>'),
    (adapter, f'<interface name="{ADAPTER}"><method name="StartDiscovery"/></interface>'),
    (adapter, '<interface name="org.bluez.LEAdvertisingManager1"><method name="RegisterAdvertisement"><arg type="o"/><arg type="a{sv}"/></method></interface>')]:
    bus.register_object(path, Gio.DBusNodeInfo.new_for_xml("<node>"+xml+"</node>").interfaces[0], handle, None, None)
Gio.bus_own_name_on_connection(bus, BLUEZ, 0, lambda *_:scan.start(1,5), None)
GLib.timeout_add_seconds(5,loop.quit)
loop.run()
assert result == [(peer,"Office",2,7,False)] and scan.bus is None and scan.advertising and scan.scanning, result
print("BlueZ discovery, advertisement and teardown passed")
