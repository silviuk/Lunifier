"""Lunifier 3 preview. Start with python3 -m lunifier.desk."""
import json
import os
from pathlib import Path
import threading
import gi
gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
from gi.repository import Adw, Gtk, GLib
from .providers import providers, Tesmart, private_ip
from .edge_detector import ScreenEdgeDetector

PATH = Path(GLib.get_user_config_dir()) / "lunifier3" / "desk.json"
EDGES = ("Left", "Right", "Top", "Bottom")


class Desk(Adw.ApplicationWindow):
    def __init__(self, app):
        super().__init__(application=app, title="Lunifier 3", default_width=690, default_height=760)
        self.backends = providers()
        self.detector = None
        self.busy = False
        self.closed = False
        self.connect("close-request", self.close_desk)
        toolbar = Adw.ToolbarView()
        toolbar.add_top_bar(Adw.HeaderBar())
        page = Adw.PreferencesPage()
        toolbar.set_content(page)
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
                                    "Unifying", "Huawei WYN · discovery only", "TESmart 8×1"])
        self.ip = Adw.EntryRow(title="KVM address · unencrypted TCP 5000")
        self.ip.set_text(str(cfg.get("ip", "")))
        hardware.add(self.ip)
        scan = Gtk.Button(label="Check devices", valign=Gtk.Align.CENTER)
        scan.connect("clicked", lambda *_: self.run(self.backend().discover))
        hardware.set_header_suffix(scan)
        edges = Adw.PreferencesGroup(title="Screen edges")
        page.add(edges)
        channels = ["Channel 1", "Channel 2", "Channel 3"]
        self.home = combo(edges, "This computer", channels)
        self.edges = [combo(edges, name, ["Off"] + channels) for name in EDGES]
        self.delay = combo(edges, "Edge delay", ["350 ms", "150 ms", "600 ms", "1 second"])
        self.enabled = Adw.SwitchRow(title="Switch once at the screen edge")
        edges.add(self.enabled)
        appearance = Adw.PreferencesGroup(title="Appearance")
        page.add(appearance)
        self.theme = combo(appearance, "Theme", ["System", "Light", "Dark"])
        self.settings = [self.provider, self.home, *self.edges, self.theme, self.delay]
        for c in self.settings:
            c.connect("notify::selected", self.update)
        self.ip.connect("changed", self.update)
        self.enabled.connect("notify::active", self.update)
        self.update()

    def backend(self):
        i = self.provider.get_selected()
        return Tesmart(self.ip.get_text()) if i == 4 else self.backends[i]

    def close_desk(self, *_):
        self.closed = True
        if self.detector:
            self.detector.stop()

    def update(self, *_):
        if self.closed:
            return
        if self.detector:
            self.detector.stop()
            self.detector = None
        mode = self.provider.get_selected()
        here = self.home.get_selected() + 1
        self.ip.set_visible(mode == 4)
        for n, row in enumerate(self.rows, 1):
            row.set_subtitle("This computer" if n == here else "Switch")
            row.set_sensitive(n != here and mode != 3 and not self.busy and
                              (mode != 4 or private_ip(self.ip.get_text())))
        Adw.StyleManager.get_default().set_color_scheme(
            [Adw.ColorScheme.DEFAULT, Adw.ColorScheme.FORCE_LIGHT,
             Adw.ColorScheme.FORCE_DARK][self.theme.get_selected()])
        cfg = {c.get_title(): c.get_selected() for c in self.settings}
        cfg["ip"] = self.ip.get_text()
        try:
            PATH.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
            PATH.write_text(json.dumps(cfg))
        except OSError:
            self.info.set_title("Couldn’t save your layout.")
        mapping = {e.get_title().lower(): e.get_selected() for e in self.edges if e.get_selected()}
        x11 = not os.getenv("WAYLAND_DISPLAY") and bool(os.getenv("DISPLAY"))
        allowed = bool(mapping) and mode < 3 and here not in mapping.values() and x11
        self.enabled.set_sensitive(allowed)
        self.enabled.set_subtitle("Use the middle of a primary screen edge. Turn this back on after each switch." if x11
                                  else "Global edges require X11. Use the channel buttons on Wayland.")
        if not allowed:
            self.enabled.set_active(False)
        elif self.enabled.get_active() and not self.busy:
            detector = ScreenEdgeDetector(active_edges=list(mapping),
                hold_delay_ms=[350,150,600,1000][self.delay.get_selected()],
                monitor_configs={"0": {"enabled": True, "edges": mapping}},
                on_trigger_callback=lambda edge, *_: GLib.idle_add(self.trigger, detector, mapping.get(edge)))
            self.detector = detector
            detector.start()

    def trigger(self, detector, channel):
        if detector is self.detector and channel and self.rows[channel-1].get_sensitive():
            self.run(lambda backend=self.backend(): backend.send(channel))
        return False

    def ask(self, row, channel):
        self.enabled.set_active(False)
        dialog = Adw.AlertDialog(heading=f"Switch to channel {channel}?",
                                 body="Use the physical channel button to return if needed.")
        dialog.add_response("cancel", "Cancel")
        dialog.add_response("send", "Switch")
        dialog.set_close_response("cancel")
        dialog.set_response_appearance("send", Adw.ResponseAppearance.SUGGESTED)
        backend = self.backend()
        dialog.connect("response", lambda _, r: self.run(lambda: backend.send(channel)) if r == "send" else None)
        dialog.present(self)

    def run(self, action):
        if self.busy or self.closed:
            return
        self.enabled.set_active(False)
        self.busy = True
        self.update()
        self.info.set_title("Working…")
        def worker():
            try:
                result = action()
            except Exception as exc:
                result = f"Couldn’t complete the request. {exc}"
            GLib.idle_add(self.finish, result)
        threading.Thread(target=worker, daemon=True).start()

    def finish(self, message):
        self.busy = False
        if not self.closed:
            self.info.set_title(message)
            self.update()
        return False


def main():
    app = Adw.Application(application_id="io.github.silviuk.Lunifier.Preview")
    app.connect("activate", lambda a: (a.get_active_window() or Desk(a)).present())
    return app.run(None)


if __name__ == "__main__":
    raise SystemExit(main())
