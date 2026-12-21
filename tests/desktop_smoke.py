import os
import tempfile
config = tempfile.TemporaryDirectory()
os.environ["XDG_CONFIG_HOME"] = config.name
from gi.repository import GLib
from lunifier.desk import Adw, Desk
app = Adw.Application(application_id="io.github.silviuk.Lunifier.Test")
app.register(None)
w = Desk(app)
w.present()
from lunifier.nearby import XML
from gi.repository import Gio
assert Gio.DBusNodeInfo.new_for_xml(XML).interfaces[0].name == "org.bluez.LEAdvertisement1"
stack = w.get_content().get_content()
for name in ("edges", "link", "settings", "desk"):
    stack.set_visible_child_name(name)
    assert stack.get_visible_child_name() == name
assert not w.enabled.get_active()
for theme in [1,2,0]:
    w.theme.set_selected(theme)
    for i in range(20):
        GLib.MainContext.default().iteration(False)
    if theme:
        assert Adw.StyleManager.get_default().get_dark() == (theme==2)
for i in range(3):
    w.home.set_selected(i)
    assert [row.get_sensitive() for row in w.rows] == [j != i for j in range(3)]
from unittest.mock import patch
with patch("lunifier.desk.ScreenEdgeDetector") as detector:
    w.edges[0].set_selected(2)
    assert w.enabled.get_sensitive()
    w.enabled.set_active(True)
    detector.return_value.start.assert_called_once()
    with patch.object(w.backend(), "send", return_value="Sent") as send:
        w.trigger(detector.return_value, 2)
        assert not w.enabled.get_active()
        w.trigger(detector.return_value, 2)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        send.assert_called_once_with(2)
    w.edges[0].set_selected(3)
    assert not w.enabled.get_sensitive()
w.keys.set_active(True)
assert w.shortcuts
w.keys.set_active(False)
assert not w.shortcuts
w.address.set_text("10:23:45:67:89:AB")
w.remote.set_selected(0)
with patch("lunifier.desk.PairedLink") as factory, patch("lunifier.desk.ScreenEdgeDetector"):
    w.link.set_active(True)
    link = factory.return_value
    link.begin.assert_called_once_with(3, 1)
    w.copy.set_active(True)
    assert w.share
    with patch.object(w.backend(), "send", return_value="Sent"):
        w.backend().all_sent = False
        w.switch(w.backend(), 1)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        link.confirm_switch.assert_not_called()
        w.backend().all_sent = True
        w.switch(w.backend(), 1, "left", 0.3)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        link.confirm_switch.assert_called_once()
    w.link.set_active(False)
    assert not w.share and w.peer is None
    link.stop.assert_called_once()
w.provider.set_selected(3)
assert not any(row.get_sensitive() for row in w.rows)
w.provider.set_selected(4)
w.ip.set_text("8.8.8.8")
assert not any(row.get_sensitive() for row in w.rows)
w.ip.set_text("10.0.1.1")
assert w.rows[0].get_sensitive()
w.provider.set_selected(5)
assert w.rows[1].get_title()=="HDMI 1" and all(row.get_sensitive() for row in w.rows)
assert not w.enabled.get_sensitive()
w.provider.set_selected(1)
w.edges[0].set_selected(1)
with patch("lunifier.desk.ScreenEdgeDetector") as detector, patch.object(w.backend(), "send", return_value="Sent"):
    w.repeat.set_active(True)
    w.enabled.set_active(True)
    w.backend().all_sent=True
    w.trigger(w.detector, 1, "left", 0.5, 0, 100)
    while w.busy:
        GLib.MainContext.default().iteration(True)
    assert w.enabled.get_active()
    detector.return_value.notify_switched_out.assert_called_with("left", 0, 100)
    w.backend().all_sent=False
    w.trigger(w.detector, 1, "left", 0.5, 0, 100)
    while w.busy:
        GLib.MainContext.default().iteration(True)
    assert not w.enabled.get_active()
import json
from pathlib import Path
legacy = Path(config.name) / "lunifier/config.json"
legacy.parent.mkdir(exist_ok=True)
legacy.write_text(json.dumps({"my_channel":2, "hold_delay_ms":225, "cooldown_ms":700,
    "monitor_configs":{"0":{"enabled":True,"edges":{"right":3}}, "1":{"enabled":False,"edges":{"left":1}}},
    "knock_enabled":True,"border_active_zone_pct":80,"bt_rfcomm_port":8,"sync_clipboard":True}))
w.import_layout()
assert w.maps["1"]["enabled"] is False
assert w.delay.get_value()==225 and w.cooldown.get_value()==700 and w.span.get_value()==80
assert w.knock.get_active() and w.port.get_value()==8 and not w.share
assert w.edges[1].get_selected()==3 and not w.enabled.get_active()
w.preview_edges()
w.use_display.set_active(False)
assert not w.enabled.get_sensitive()
w.login.set_active(True)
startup = Path(config.name)/"autostart/lunifier3-preview.desktop"
assert "lunifier.desk" in startup.read_text()
w.login.set_active(False)
assert not startup.exists()
from unittest.mock import Mock
w.align.set_active(False)
w.peer = Mock()
w.detector = Mock()
w.parked = ("left", 0, 100)
with patch("lunifier.desk.CursorManager") as cursor:
    w.receive(w.peer, "left", .5, None)
    cursor.assert_not_called()
    w.detector.notify_switched_in.assert_called_once_with("right")
    assert w.parked is None
w.close()
os.environ["LUNIFIER_NO_BTSYNC"] = "1"
assert not w.tray.sni_reg_id and not w.tray.menu_reg_id
isolated = Desk(app)
assert isolated.tray.sni_reg_id and isolated.tray.menu_reg_id
assert isolated.stack.get_child_by_name("link") is None
assert not isolated.link.get_sensitive()
isolated.close()
print("GNOME theme, state and provider checks passed")
