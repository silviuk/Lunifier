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

def settle():
    loop = GLib.MainLoop()
    GLib.timeout_add(180, loop.quit)
    loop.run()

def check_layout():
    import subprocess
    from pathlib import Path
    from gi.repository import Gtk, GdkX11
    Gtk.Settings.get_default().set_property("gtk-enable-animations", False)
    out = Path("screenshots")
    out.mkdir(exist_ok=True)
    for width in (940, 734, 360):
        w.set_default_size(width, 760)
        settle()
        assert w.split.get_collapsed() == (width < 660), (width, w.get_width())
        for mode, theme in [(1,"light"), (2,"dark")]:
            w.theme.set_selected(mode)
            for name, row in w.pages.items():
                if w.split.get_collapsed():
                    w.split.set_show_sidebar(True)
                    settle()
                row.activate()
                settle()
                assert w.stack.get_visible_child_name() == name
                assert w.split.get_show_sidebar() != w.split.get_collapsed()
                assert w.get_width() <= width and w.stack.get_width() >= 280
                if name == "edges":
                    ok, slider = w.span.compute_bounds(w)
                    assert ok
                    for picker in w.edges:
                        ok, bounds = picker.compute_bounds(w)
                        assert ok and bounds.get_y()+bounds.get_height() <= slider.get_y()
                        assert bounds.get_x() >= 0 and bounds.get_x()+bounds.get_width() <= w.get_width()
                if name == "desk":
                    for widget in [w.connections, w.home, *w.rows]:
                        ok, bounds = widget.compute_bounds(w)
                        assert ok and bounds.get_x() >= 0 and bounds.get_x()+bounds.get_width() <= w.get_width()
                if width == 734 or name == "desk":
                    xid = GdkX11.X11Surface.get_xid(w.get_surface())
                    subprocess.run(["import", "-window", str(xid), str(out / f"{name}-{width}-{theme}.png")], check=True)
    w.set_default_size(940,760)
    settle()

def check_thumb():
    from unittest.mock import patch
    from time import monotonic
    assert w.thumb.get_selected()==0 and w.listener is None
    backend=w.backend()
    with patch.object(app, "get_application_id", return_value="io.github.silviuk.Lunifier.Virtual"), \
         patch("lunifier.desk.Listener") as factory, patch.object(backend,"send",return_value="Sent") as send:
        listener=factory.return_value
        listener.backend,listener.thumb,listener.follow=backend,2,False
        w.thumb.set_selected(3)  # 2 and 3 exclude this computer on channel 1.
        assert w.listener is None
        w.thumb.set_selected(1)
        assert w.listener is listener and factory.call_args.args[-1]==2
        w.physical(listener,(b"/dev/hidraw7",3),-1,monotonic())
        settle()
        send.assert_called_once_with(2,source=None)
        w.thumb.set_selected(0)
        listener.stop.set.assert_called_once()
        assert w.listener is None
        w.physical(listener,(b"/dev/hidraw7",3),-1,monotonic()+2)
        assert send.call_count==1
    w.quiet_until=0
    w.keep_result=False

check_thumb()
if os.getenv("LUNIFIER_CAPTURE"):
    check_layout()
w.pages["edges"].activate()
w.span.set_value(40)
settle()
assert len(w.diagram.sides)==4 and w.preview.get_sensitive()
assert not w.enabled.get_sensitive() and not w.maps["0"]["edges"]
assert len(w.overlay._x11_windows)==4
w.overlay.hide()
stack = w.stack
for name in ("edges", "link", "settings", "diagnostics", "desk"):
    w.pages[name].activate()
    assert w.sidebar.get_selected_row() == w.pages[name]
    assert stack.get_visible_child_name() == name
assert not w.enabled.get_active()
assert w.repeat.get_active() and w.confirm.get_active()
w.names[1].set_text("Office & desk")
assert w.rows[1].get_title() == "2 · Office & desk"
w.show_devices(["Test mouse · Bluetooth · Ready", "Test keyboard · Bolt · Ready"])
assert len(w.device_rows) == 2
w.show_devices(["Test mouse · Bolt · slot 2 · Ready", "Sleeping · Unifying · slot 3 · No response"])
assert len(w.device_rows) == 1
assert w.tray.state[0][1] == "2 · Office & desk"
w.show_devices(["Mouse · Unifying · slot 3 · Channel 1 · Ready"])
assert w.device_rows[0].get_subtitle() == "Channel 1"
w.show_devices([])
w.repeat.set_active(False)
for theme in [1,2,0]:
    w.theme.set_selected(theme)
    for i in range(20):
        GLib.MainContext.default().iteration(False)
    if theme:
        assert Adw.StyleManager.get_default().get_dark() == (theme==2)
for i in range(3):
    w.home.set_selected(i)
    assert w.rows[i].has_css_class("accent")
    assert [row.get_activatable() for row in w.rows] == [j != i for j in range(3)]
from unittest.mock import patch
with patch("lunifier.desk.ScreenEdgeDetector") as detector:
    assert w.setup.get_visible()
    w.first_side.set_selected(0)
    w.first_target.set_selected(1)
    w.assign_first()
    assert w.edges[0].get_selected()==2 and not w.enabled.get_active() and not w.setup.get_visible()
    w.pages["desk"].activate()
    assert w.enabled.get_sensitive()
    w.enabled.set_active(True)
    detector.return_value.start.assert_called_once()
    assert w.tray.state[2] and w.heading.get_subtitle()=="Active"
    with patch.object(w.backend(), "discover", return_value="Awake · Bluetooth · Ready") as refresh:
        w.refresh_devices()
        while w.refreshing:
            GLib.MainContext.default().iteration(True)
        assert w.device_rows[0].get_title()=="Awake" and w.enabled.get_active()
        refresh.assert_called_once()
        w.stack.set_visible_child_name("settings")
        w.refresh_devices()
        refresh.assert_called_once()
        w.stack.set_visible_child_name("desk")
    w.ask(w.rows[1], 2)
    assert w.prompt and w.enabled.get_active()
    settle()
    w.get_visible_dialog().close()
    settle()
    settle()
    assert not w.prompt and w.enabled.get_active(), (w.prompt,w.enabled.get_active())
    w.run(lambda: "Mouse · Bluetooth · Ready")
    while w.busy:
        GLib.MainContext.default().iteration(True)
    assert w.enabled.get_active() and len(w.device_rows) == 1
    with patch.object(w.backend(), "send", return_value="Sent") as send:
        w.trigger(detector.return_value, 2)
        assert not w.enabled.get_active()
        w.trigger(detector.return_value, 2)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        send.assert_called_once_with(2)
    w.confirm.set_active(False)
    w.repeat.set_active(True)
    w.enabled.set_active(True)
    with patch.object(w.backend(), "send", return_value="Sent") as send:
        w.backend().all_sent = True
        w.shortcut(2)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        send.assert_called_once_with(2)
        assert not w.prompt and w.enabled.get_active()
    w.queue_refresh()
    assert not w.enabled.get_active()
    for _ in range(4):
        settle()
    assert w.edges[0].get_selected() == 2
    w.edges[0].set_selected(3)
    assert not w.enabled.get_sensitive()
w.keys.set_active(True)
assert w.shortcuts
import json
from lunifier.desk import PATH
assert json.loads(PATH.read_text())["keys"]
w.keys.set_active(False)
assert not w.shortcuts
with patch("lunifier.discovery.Search.start"):
    w.find_peers()
    w.search.found("10:23:45:67:89:AB", "Desk & laptop", 1, 5, True)
    w.results[0].emit("activated")
    assert w.address.get_text() == "10:23:45:67:89:AB" and w.remote.get_selected() == 0
    assert w.listen.get_active() and not w.link.get_active() and not w.copy.get_active()
    w.listen.set_active(False)
w.remote.set_selected(0)
with patch("lunifier.desk.PairedLink") as factory, patch("lunifier.desk.ScreenEdgeDetector"):
    w.link.set_active(True)
    link = factory.return_value
    link.begin.assert_called_once_with(3, 1)
    assert not w.copy.get_sensitive()
    link.on_peer_status_changed(True)
    settle()
    assert w.copy.get_sensitive()
    w.copy.set_active(True)
    assert w.share
    with patch.object(w.backend(), "send", return_value="Sent"):
        w.backend().all_sent = False
        w.switch(w.backend(), 1)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        link.confirm_switch.assert_not_called()
        import threading
        launched = threading.Event()
        release = threading.Event()
        link.confirm_switch.side_effect = lambda *_: (launched.set(), release.wait(5))
        w.backend().all_sent = True
        w.switch(w.backend(), 1, "left", 0.3)
        while w.busy:
            GLib.MainContext.default().iteration(True)
        assert launched.wait(1) and not w.busy
        release.set()
        link.confirm_switch.assert_called_once()
    link.is_connected = False
    link.on_peer_status_changed(False)
    settle()
    assert not w.copy.get_sensitive() and not w.share
    w.link.set_active(False)
    assert not w.share and w.peer is None
    link.stop.assert_called_once()
assert w.provider.get_model().get_n_items() == 6
for mode in (3,4,5):
    w.provider.set_selected(mode)
    assert w.rows[0].get_activatable() and not w.rows[2].get_activatable()
    assert w.peer is None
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
    with patch.object(w.backend(), "send", return_value="Mouse · Sent\nKeyboard · No response") as partial:
        for _ in range(2):
            w.trigger(w.detector, 1, "left", 0.5, 0, 100)
            while w.busy:
                GLib.MainContext.default().iteration(True)
            assert w.enabled.get_active() and w.parked == ("left", 0, 100)
        assert partial.call_count == 2
        with patch.object(w.backend(), "discover", return_value="Mouse · Bolt · Ready"):
            w.pages["desk"].activate()
            w.refresh_devices()
            while w.refreshing:
                GLib.MainContext.default().iteration(True)
            assert "Some devices" in w.info.get_title()
        w.edges[2].set_selected(3)
        assert w.clear_conflicts.get_visible() and w.enabled.get_sensitive()
        assert "top" not in detector.call_args.kwargs["monitor_configs"]["0"]["edges"]
        w.clear_local_edges()
        assert w.edges[2].get_selected()==0 and w.edges[0].get_selected()==1
    w.enabled.set_active(False)
import json
from pathlib import Path
legacy = Path(config.name) / "lunifier/config.json"
legacy.parent.mkdir(exist_ok=True)
legacy.write_text(json.dumps({"my_channel":2, "hold_delay_ms":225, "cooldown_ms":700,
    "monitor_configs":{"0":{"enabled":True,"edges":{"right":3}}, "1":{"enabled":False,"edges":{"left":1}}},
    "knock_enabled":True,"border_active_zone_pct":80,"bt_rfcomm_port":8,"sync_clipboard":True}))
original = legacy.read_bytes()
w.import_layout()
assert legacy.read_bytes() == original and not w.resume.get_active() and not w.link.get_active()
assert w.maps["1"]["enabled"] is False
assert w.delay.get_value()==225 and w.cooldown.get_value()==700 and w.span.get_value()==80
assert w.knock.get_active() and w.port.get_value()==8 and not w.share
assert w.edges[1].get_selected()==3 and not w.enabled.get_active()
w.pages["edges"].activate()
assert w.diagram.sides == ("right",)
w.edges[2].set_selected(3)
for pct in (10, 100, 55):
    w.span.set_value(pct)
    frame, bars = w.diagram.geometry()
    assert w.percent.get_label() == f"{pct}%"
    assert bars["right"][3] == (frame[3]+6)*pct/100
    assert bars["top"][2] == (frame[2]+6)*pct/100
    assert bars["right"][1]*2 + bars["right"][3] == 120
    assert bars["top"][0]*2 + bars["top"][2] == 200
settle()
assert len(w.overlay._x11_windows) == 2 and "22.5%" in w.area_hint.get_label()
w.edges[2].set_selected(0)
w.span.set_value(80)
settle()
w.preview_edges()
w.use_display.set_active(False)
assert not w.diagram.sides and not w.preview.get_sensitive()
assert not w.enabled.get_sensitive()
from lunifier.advanced import login_path, launch_entry
legacy = Path(config.name)/"autostart/lunifier3-preview.desktop"
legacy.parent.mkdir(parents=True,exist_ok=True)
legacy.write_text(launch_entry())
current = login_path()
assert current.is_file() and not legacy.exists()
current.write_text("Exec=lunifier --minimized")
legacy.write_text(launch_entry())
assert login_path().read_text()=="Exec=lunifier --minimized" and not legacy.exists()
current.unlink()
w.login.set_active(True)
startup = Path(config.name)/"autostart/lunifier.desktop"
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
    w.detector.notify_switched_in.assert_not_called()
    assert w.parked == ("left", 0, 100)
w.tray.registered = True
w.close()
assert not w.get_visible() and not w.closed and w.tray.sni_reg_id
w.tray.on_show()
assert w.get_visible()
w.tray.on_quit()
assert w.closed
os.environ["LUNIFIER_NO_BTSYNC"] = "1"
assert not w.tray.sni_reg_id and not w.tray.menu_reg_id
isolated = Desk(app)
assert isolated.tray.sni_reg_id and isolated.tray.menu_reg_id
assert isolated.stack.get_child_by_name("link") is None
assert not isolated.link.get_sensitive()
assert isolated.names[1].get_text()=="Office & desk"
assert not isolated.confirm.get_active()
isolated.close_desk()
isolated.destroy()
print("GNOME theme, state and provider checks passed")

# Exercise the asynchronous startup handshake with no Shell or hardware access.
from lunifier.wayland import ShellBridge
send_config = ShellBridge.send
from lunifier.desk import PATH
cfg = json.loads(PATH.read_text())
cfg.update(resume=True, monitor_configs={"0":{"enabled":True,"edges":{"right":3}}},
           outputs={}, keys=False)
PATH.write_text(json.dumps(cfg))
with patch.dict(os.environ, {"WAYLAND_DISPLAY":"test","LUNIFIER_NO_BTSYNC":"0"}), \
        patch("lunifier.wayland.Gio.bus_watch_name_on_connection", return_value=1), \
        patch("lunifier.wayland.Gio.bus_unwatch_name"), patch.object(ShellBridge, "send"):
    desk = Desk(app)
    bus = Mock()
    bus.call_finish.return_value.unpack.return_value = (True,)
    bridge = desk.bridge
    assert not desk.enabled.get_active()
    bridge.reply(bus, None, bridge.serial+1)
    assert not desk.enabled.get_active()
    bridge.reply(bus, None, bridge.serial)
    assert desk.enabled.get_active()
    with patch.object(bridge, "bus", bus):
        desk.pages["edges"].activate()
        desk.span.set_value(55)
        with patch.object(bridge, "send", wraps=send_config.__get__(bridge)):
            settle()
        payload = json.loads(bus.call.call_args.args[4].unpack()[0])
        assert len(payload["accent"])==7 and payload["accent"].startswith("#")
        assert payload["span"] == 55 and payload["preview"][0]["sides"] == ["right"]
        desk.edges[1].set_selected(0)
        send_config(bridge, desk.capture_layout({}), preview=True)
        sample = json.loads(bus.call.call_args.args[4].unpack()[0])
        assert not sample["outputs"] and len(sample["preview"][0]["sides"])==4
        desk.edges[1].set_selected(3)
    # A pending approval must not carry over to another connection.
    with patch.object(bridge, "bus", bus), patch.object(bridge, "write_text") as write:
        desk.peer = Mock(is_connected=True)
        desk.copy.set_active(True)
        approve = bus.call.call_args.args[-1]
        assert not desk.share
        desk.copy.set_active(False)
        approve(bus, None)
        assert not desk.share
        desk.copy.set_active(True)
        bus.call.call_args.args[-1](bus, None)
        assert desk.share
        desk.receive(desk.peer, "manual", .5, "old", bridge.permission-1)
        desk.receive(desk.peer, "manual", .5, "a"*4097, bridge.permission)
        write.assert_not_called()
        desk.receive(desk.peer, "manual", .5, "new", bridge.permission)
        write.assert_called_once_with("new")
        desk.disconnect_peer()
        assert not desk.share
    bridge.vanished()
    bridge.reply(bus, None, bridge.serial)
    assert not desk.enabled.get_active()
    desk.close_desk()
    desk.destroy()
    desk = Desk(app)
    bridge = desk.bridge
    desk.session_changed(None,None,None,None,None,GLib.Variant("(b)", (True,)))
    bridge.reply(bus,None,bridge.serial)
    assert not desk.enabled.get_active()
    desk.close_desk()
    desk.destroy()
print("Wayland startup, stale reply and session guard passed")

# First launch after upgrading, then restart with a changed 2.x file.
with tempfile.TemporaryDirectory() as folder, patch("lunifier.desk.PATH",Path(folder)/"desk.json"):
    current = Path(folder)/"desk.json"
    old = Path(config.name)/"lunifier/config.json"
    for disabled in ("0","1"):
        os.environ["LUNIFIER_NO_BTSYNC"] = disabled
        old.write_text(json.dumps({"my_channel":2,"target_channel":3,"host_name":"Office",
            "connection_support":"unifying","bt_peer_address":"10-23-45-67-89-ab","bt_rfcomm_port":8,
            "monitor_configs":{"1":{"enabled":False,"edges":{"right":3}}},
            "edge_channels":{"left":3,"right":None},"theme":"dark","log_level":"debug",
            "hold_delay_ms":225,"border_active_zone_pct":80,"start_minimized":True,
            "bt_p2p_enabled":True,"sync_clipboard":True,"resume":True,"listen":True}))
        original = old.read_bytes()
        first = Desk(app)
        assert first.home.get_selected()==1 and first.remote.get_selected()==2
        assert first.provider.get_selected()==4 and first.theme.get_selected()==2
        assert first.delay.get_value()==225 and first.span.get_value()==80
        assert first.edges[0].get_selected()==3 and not first.maps["1"]["enabled"]
        assert first.minimized.get_active() and first.level.get_selected()==1
        assert first.address.get_text()=="10:23:45:67:89:AB" and first.port.get_value()==8
        assert not any(row.get_active() for row in (first.enabled,first.resume,first.copy,first.link,first.listen))
        assert not first.share and not first.peer
        assert "1" in first.unmatched
        first.home.set_selected(0)
        first.close_desk()
        first.destroy()
        assert original==old.read_bytes() and json.loads(current.read_text())["Connection"]==7
        old.write_text('{"my_channel":3}')
        again = Desk(app)
        assert again.home.get_selected()==0 and again.edges[0].get_selected()==3
        assert again.unmatched["1"]["edges"] == {"right":3}
        from lunifier.monitors import MonitorInfo
        with patch.object(again, "read_displays",return_value=[again.monitors[0],MonitorInfo("1",left=1920,right=3840)]):
            again.refresh_outputs()
            again.display.set_selected(1)
            assert not again.maps["1"]["enabled"] and not again.maps["1"]["edges"]
            again.apply_unmatched("1")
            assert again.maps["1"]["edges"] == {"right":3} and not again.enabled.get_active()
            assert not again.unmatched
        again.close_desk()
        again.destroy()
        current.unlink()
    old.write_text('{"my_channel":3,"trigger_edge":"bottom","target_channel":1,"connection_support":"bluetooth"}')
    single = Desk(app)
    assert single.provider.get_selected()==3 and single.edges[3].get_selected()==1
    single.close_desk()
    single.destroy()
    for field in ("monitor_configs", "outputs", "unmatched"):
        invalid = json.dumps({"This computer": 2, field:"bad", "resume":True, "Right":2})
        current.write_text(invalid)
        broken = Desk(app)
        assert broken.protect_settings and not broken.enabled.get_active()
        broken.close_desk()
        broken.destroy()
        assert current.read_text()==invalid
    current.write_text("{bad")
    damaged = Desk(app)
    damaged.home.set_selected(1)
    damaged.close_desk()
    damaged.destroy()
    assert current.read_text()=="{bad"
    current.unlink()
    old.write_text("{bad")
    fallback = Desk(app)
    assert fallback.home.get_selected()==0 and not fallback.enabled.get_active()
    fallback.close_desk()
    fallback.destroy()
    assert old.read_text()=="{bad"
print("First launch, profile precedence, disabled sync and damaged profiles passed")
