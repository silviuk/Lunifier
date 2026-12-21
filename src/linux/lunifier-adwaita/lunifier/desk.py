"""Lunifier 3 preview. Start with python3 -m lunifier.desk."""
import json
import sys
import os
from pathlib import Path
import threading
import gi
gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
from gi.repository import Adw, Gtk, GLib
from .providers import providers, Tesmart, private_ip
from .edge_detector import ScreenEdgeDetector
from .display_input import DisplayInput
from .bt_link import get_local_bluetooth_mac
from .paired import PairedLink, entry, valid_peer, safe_text
from .clipboard import ClipboardManager, CursorManager
from .monitors import get_monitors, get_virtual_desktop_bounds
from .tray import LunifierTray
from .shortcuts import Shortcuts

PATH = Path(GLib.get_user_config_dir()) / "lunifier3" / "desk.json"
EDGES = ("Left", "Right", "Top", "Bottom")


from .advanced import Advanced


class Desk(Adw.ApplicationWindow, Advanced):
    def __init__(self, app):
        super().__init__(application=app, title="Lunifier 3", default_width=690, default_height=760)
        self.loading = True
        self.backends = providers()
        self.detector = None
        self.busy = False
        self.closed = False
        self.connect("close-request", self.close_desk)
        toolbar = Adw.ToolbarView()
        stack = Adw.ViewStack()
        toolbar.add_top_bar(Adw.HeaderBar(title_widget=Adw.ViewSwitcher(stack=stack)))
        toolbar.set_content(stack)

        def tab(key, title, icon):
            content = Adw.PreferencesPage()
            stack.add_titled_with_icon(content, key, title, icon)
            return content

        page = tab("desk", "Desk", "computer-symbolic")
        self.set_content(toolbar)
        group = Adw.PreferencesGroup(title="Your desk",
            description="Pair each computer to its own channel. Use the physical button to return.")
        page.add(group)
        self.rows = []
        for n in range(1, 4):
            row = Adw.ActionRow(title=f"Channel {n}", activatable=True)
            row.add_prefix(Gtk.Image(icon_name="video-display-symbolic"))
            row.add_suffix(Gtk.Image(icon_name="go-next-symbolic"))
            row.connect("activated", self.ask, n)
            self.rows.append(row)
            group.add(row)
        self.stack = stack
        self.info = Adw.ActionRow(title="Choose a connection and find your devices.", use_markup=False)
        group.add(self.info)
        try:
            cfg = json.loads(PATH.read_text())
            if not isinstance(cfg, dict):
                cfg = {}
        except (OSError, ValueError):
            cfg = {}

        def combo(group, key, values):
            row = Adw.ComboRow(title=key, model=Gtk.StringList.new(values))
            val = cfg.get(key)
            row.set_selected(val if type(val) is int and 0 <= val < len(values) else 0)
            group.add(row)
            return row

        hardware = Adw.PreferencesGroup(title="Devices")
        page.add(hardware)
        self.provider = combo(hardware, "Connection", ["Logitech · all supported devices", "Logi Bolt",
                                    "Unifying", "Huawei WYN · discovery only", "TESmart 8×1", "Monitor input · ddcutil display 1", "Bluetooth only", "USB receivers only", "Solaar"])
        self.ip = Adw.EntryRow(title="KVM address · unencrypted TCP 5000")
        self.ip.set_text(str(cfg.get("ip", "")))
        hardware.add(self.ip)
        scan = Gtk.Button(label="Check devices", valign=Gtk.Align.CENTER)
        scan.connect("clicked", lambda *_: self.run(self.backend().discover))
        hardware.set_header_suffix(scan)
        edges = Adw.PreferencesGroup(title="Screen edges")
        tab("edges", "Edges", "video-display-symbolic").add(edges)
        channels = ["Channel 1", "Channel 2", "Channel 3"]
        self.home = combo(edges, "This computer", channels)
        self.setup_layout(edges,combo,cfg)
        self.edges = [combo(edges, name, ["Off"] + channels) for name in EDGES]
        self.timing(edges,cfg)
        self.enabled = Adw.SwitchRow(title="Switch at the screen edge")
        edges.add(self.enabled)
        self.parked = None
        self.repeat = Adw.SwitchRow(title="Rearm after the pointer returns")
        edges.add(self.repeat)
        self.repeat.set_active(cfg.get("repeat") is True)
        self.repeat.connect("notify::active",self.update)
        self.repeat.connect("notify::active", lambda row, *_: None if row.get_active() else self.enabled.set_active(False))
        self.peer = self.tracker = self.shortcuts = None
        self.prompt = self.share = False
        self.tray = LunifierTray(self.present, self.close)
        handoff = Adw.PreferencesGroup(title="Bluetooth handoff",
            description="Pair in Bluetooth settings first. Enter the other computer’s address and channel on both computers. Keep moving the mouse after switching.")
        self.no_sync = "--no-btsync" in sys.argv or os.getenv("LUNIFIER_NO_BTSYNC")=="1" or (Path(__file__).parent / "no-btsync").exists()
        if not self.no_sync:
            tab("link", "Bluetooth", "bluetooth-symbolic").add(handoff)
        self.address = Adw.EntryRow(title="Other computer’s Bluetooth address")
        self.address.set_text(str(cfg.get("peer", "")))
        local = Adw.ActionRow(title="Show this computer’s Bluetooth address", activatable=True)
        def show_address(*_):
            def lookup():
                value = get_local_bluetooth_mac()
                GLib.idle_add(local.set_subtitle, value or "Check Bluetooth settings.")
            threading.Thread(target=lookup, daemon=True).start()
        local.connect("activated", show_address)
        handoff.add(local)
        if not self.no_sync:
            from .nearby import add_discovery
            add_discovery(self, handoff)
        handoff.add(self.address)
        self.remote = combo(handoff, "Other computer", channels)
        if "Other computer" not in cfg:
            self.remote.set_selected(1)
        self.port = self.spin(handoff,cfg,"bt_rfcomm_port","Bluetooth port",1,30,1,5)
        self.link = Adw.SwitchRow(title="Connect over Bluetooth")
        self.copy = Adw.SwitchRow(title="Share plain text after switching",
            subtitle="This can include passwords. Use only with a trusted computer. Resets on exit.")
        handoff.add(self.link)
        self.align=self.toggle(handoff,cfg,"sync_cursor_position","Move pointer on arrival",True)
        handoff.add(self.copy)
        self.link.connect("notify::active", self.update)
        self.address.connect("changed", self.update)
        self.copy.connect("notify::active", lambda row, *_: setattr(self, "share", row.get_active()))
        appearance = Adw.PreferencesGroup(title="Appearance")
        page = tab("settings", "Settings", "preferences-system-symbolic")
        page.add(appearance)
        self.theme = combo(appearance, "Theme", ["System", "Light", "Dark"])
        self.keys = Adw.SwitchRow(title="Global shortcuts · Ctrl + Alt + 1, 2, 3")
        self.keys.connect("notify::active", self.toggle_keys)
        appearance.add(self.keys)
        hide = Adw.ActionRow(title="Hide in system tray", activatable=True)
        hide.connect("activated", self.hide_tray)
        appearance.add(hide)
        self.diagnostics(page,combo,cfg)
        self.settings = [self.remote, self.provider, self.home, *self.edges, self.theme, self.level]
        for c in self.settings:
            c.connect("notify::selected", self.update)
        self.ip.connect("changed", self.update)
        self.enabled.connect("notify::active", self.update)
        if self.maps:
            self.draw_layout()
        else:
            self.loading = False
            self.update()
        if self.resume.get_active() and self.enabled.get_sensitive():
            self.enabled.set_active(True)

    def hide_tray(self, *_):
        if self.tray.registered:
            self.set_visible(False)
        else:
            self.info.set_title("Your desktop needs a StatusNotifier or AppIndicator extension.")

    def toggle_keys(self, row, *_):
        if self.shortcuts:
            self.shortcuts.close()
            self.shortcuts = None
        if row.get_active():
            try:
                self.shortcuts = Shortcuts(self.shortcut)
            except Exception:
                self.info.set_title("Check python3-xlib and whether another app uses these shortcuts.")
                row.set_active(False)

    def shortcut(self, channel):
        if self.closed or self.prompt or not self.rows[channel-1].get_sensitive():
            return
        self.present()
        self.ask(self.rows[channel-1], channel)

    def disconnect_peer(self):
        old, self.peer = self.peer, None
        self.copy.set_active(False)
        if old:
            old.stop()
        if self.tracker:
            self.tracker.stop()
            self.tracker = None

    def refresh_link(self, x11, mode, here):
        mac = self.address.get_text()
        other = self.remote.get_selected() + 1
        valid = not self.no_sync and x11 and mode in (0,1,2,6,7,8) and valid_peer(mac) and here != other
        self.link.set_sensitive(valid)
        if not valid:
            self.link.set_active(False)
        active = valid and self.link.get_active()
        for row in (self.address, self.remote, self.home, self.port, self.host):
            row.set_sensitive(not active)
        self.copy.set_sensitive(active)
        if not active:
            self.disconnect_peer()
            self.link.set_subtitle("Ready to connect" if valid else
                "Requires X11, Logitech, two different channels and a paired address.")
            return
        if self.peer:
            return
        tracker = ScreenEdgeDetector(monitor_configs={"0": {"enabled": False, "edges": {}}})
        tracker.start()
        self.tracker = tracker
        peer = PairedLink(self.host.get_text(), mac, int(self.port.get_value()))
        self.peer = peer
        peer.movement = lambda: tracker.last_movement
        peer.on_switch_received = lambda *a: GLib.idle_add(self.receive, peer, *a)
        def connected(ok):
            if self.peer is peer:
                self.link.set_subtitle("Connected" if ok else "Waiting for the other computer…")
            return False
        peer.on_peer_status_changed = lambda ok: GLib.idle_add(connected, ok)
        connected(False)
        peer.begin(here, other)

    def receive(self, peer, edge, ratio, text):
        if self.peer is not peer or self.closed:
            return False
        side = entry(edge, ratio)
        if not side:
            return False
        if side != "manual":
            self.parked = None
            if self.detector:
                self.detector.notify_switched_in(side)
            if self.align.get_active():
                CursorManager().position_cursor_at_entry(side, ratio, get_virtual_desktop_bounds(get_monitors()))
        if self.share and safe_text(text):
            self.get_clipboard().set(text)
        return False

    def switch(self, backend, channel, edge="manual", ratio=0.5):
        peer = self.peer
        other = self.remote.get_selected() + 1
        sharing = self.share
        def read():
            if sharing and self.share and self.peer is peer:
                return safe_text(ClipboardManager.get_text())
        def send():
            result = backend.send(channel)
            if (peer and self.peer is peer and peer.is_connected and channel == other
                    and getattr(backend, "all_sent", False)):
                peer.confirm_switch(channel, edge, ratio, read)
            return result
        self.run(send, backend if edge != "manual" and self.repeat.get_active() else None)

    def backend(self):
        i = self.provider.get_selected()
        if i == 5:
            return DisplayInput()
        return Tesmart(self.ip.get_text()) if i == 4 else self.backends[i]

    def close_desk(self, *_):
        self.closed = True
        if getattr(self,"broadcast",None):
            self.broadcast.stop()
        self.tray.close()
        self.shutdown_advanced()
        self.disconnect_peer()
        if self.shortcuts:
            self.shortcuts.close()
        if self.detector:
            self.detector.stop()

    def update(self, *_):
        if self.closed or self.loading:
            return
        if self.detector:
            self.detector.stop()
            self.detector = None
        mode = self.provider.get_selected()
        here = self.home.get_selected() + 1
        self.provider.set_sensitive(not self.busy)
        self.ip.set_sensitive(not self.busy)
        self.ip.set_visible(mode == 4)
        for n, row in enumerate(self.rows, 1):
            row.set_title(DisplayInput.names[n-1] if mode == 5 else f"Channel {n}")
            row.set_subtitle("This computer" if n == here and mode not in (4,5) else "Switch")
            row.set_sensitive((n != here or mode in (4,5)) and mode != 3 and not self.busy and
                              (mode != 4 or private_ip(self.ip.get_text())))
        Adw.StyleManager.get_default().set_color_scheme(
            [Adw.ColorScheme.DEFAULT, Adw.ColorScheme.FORCE_LIGHT,
             Adw.ColorScheme.FORCE_DARK][self.theme.get_selected()])
        cfg = {c.get_title(): c.get_selected() for c in self.settings}
        layouts = self.capture_layout(cfg)
        cfg["peer"] = self.address.get_text()
        cfg["ip"] = self.ip.get_text()
        try:
            PATH.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
            PATH.write_text(json.dumps(cfg))
        except OSError:
            self.info.set_title("Couldn’t save your layout.")
        targets = [ch for m in layouts.values() if m["enabled"] for ch in m["edges"].values()]
        x11 = not os.getenv("WAYLAND_DISPLAY") and bool(os.getenv("DISPLAY"))
        self.refresh_link(x11, mode, here)
        self.keys.set_sensitive(x11)
        self.keys.set_subtitle("" if x11 else "Global shortcuts require X11.")
        self.preview.set_sensitive(x11)
        allowed = bool(targets) and mode in (0,1,2,6,7,8) and here not in targets and x11
        self.enabled.set_sensitive(allowed)
        self.repeat.set_sensitive(allowed and not self.busy)
        if not self.enabled.get_active():
            self.parked = None
        self.enabled.set_subtitle("Choose an edge on each display. With rearming off, this works once." if x11
                                  else "Global edges require X11. Use the channel buttons on Wayland.")
        if not allowed:
            self.enabled.set_active(False)
        elif self.enabled.get_active() and not self.busy:
            detector = ScreenEdgeDetector(active_edges=[], trigger_edge="",
                hold_delay_ms=int(self.delay.get_value()), cooldown_ms=int(self.cooldown.get_value()),
                active_zone_pct=int(self.span.get_value()), knock_enabled=self.knock.get_active(),
                knock_timeout_ms=int(self.timeout.get_value()), monitor_configs=layouts,
                on_trigger_callback=lambda edge, x, y, ratio, mid, *_: GLib.idle_add(self.trigger, detector, layouts.get(str(mid), {}).get("edges", {}).get(edge), edge, ratio, x, y))
            if self.parked:
                detector.notify_switched_out(*self.parked)
            self.detector = detector
            detector.start()

    def trigger(self, detector, channel, edge="manual", ratio=0.5, x=0, y=0):
        if detector is self.detector and channel and self.rows[channel-1].get_sensitive():
            if self.repeat.get_active():
                self.parked = (edge, x, y)
            self.switch(self.backend(), channel, edge, ratio)
        return False

    def ask(self, row, channel):
        if self.prompt or not row.get_sensitive() or self.closed:
            return
        self.prompt = True
        self.enabled.set_active(False)
        dialog = Adw.AlertDialog(heading=f"Switch to channel {channel}?",
                                 body="Use the physical channel button to return if needed.")
        if self.provider.get_selected() == 5:
            dialog.set_heading(f"Switch display 1 to {DisplayInput.names[channel-1]}?")
            dialog.set_body("This can blank the screen. Use the monitor buttons to return. USB devices may stay on this computer.")
        dialog.add_response("cancel", "Cancel")
        dialog.add_response("send", "Switch")
        dialog.set_close_response("cancel")
        dialog.set_response_appearance("send", Adw.ResponseAppearance.SUGGESTED)
        backend = self.backend()
        def answer(_, response):
            self.prompt = False
            if response == "send" and row.get_sensitive():
                self.switch(backend, channel)
        dialog.connect("response", answer)
        dialog.present(self)

    def run(self, action, repeat_backend=None):
        if self.busy or self.closed:
            return
        if not repeat_backend:
            self.enabled.set_active(False)
        self.busy = True
        self.update()
        self.info.set_title("Working…")
        def worker():
            sent = False
            try:
                result = action()
                sent = bool(repeat_backend and repeat_backend.all_sent)
            except Exception as exc:
                result = f"Couldn’t complete the request. {exc}"
            GLib.idle_add(self.finish, result, sent)
        threading.Thread(target=worker, daemon=True).start()

    def finish(self, message, sent=False):
        self.busy = False
        if not self.closed:
            if not sent:
                self.enabled.set_active(False)
            self.info.set_title(message)
            self.update()
        return False


def main():
    app = Adw.Application(application_id="io.github.silviuk.Lunifier.Preview")
    def activate(a):
        win = a.get_active_window()
        if win:
            win.present()
            return
        win = Desk(a)
        win.present()
        args = set(sys.argv[1:])
        if not (args & {"--gui","--show"}) and (win.minimized.get_active() or args & {"--minimized","--daemon","-d"}):
            GLib.timeout_add(900,win.hide_tray)
    app.connect("activate",activate)
    return app.run([sys.argv[0]])


if __name__ == "__main__":
    raise SystemExit(main())
