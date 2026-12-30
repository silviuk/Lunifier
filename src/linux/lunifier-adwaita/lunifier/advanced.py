import json
import os
import socket
import sys
from pathlib import Path
from collections import deque
from gi.repository import Adw, GLib, Gtk
from .monitors import get_monitors
from .overlay import BorderOverlayManager
from .logger import add_log_listener, remove_log_listener, set_log_level

SIDES = ("left", "right", "top", "bottom")


def clean_maps(raw):
    result = {}
    if isinstance(raw, dict):
        for key, value in raw.items():
            if not isinstance(key, str) or not key.isdecimal() or len(key)>2 or not isinstance(value, dict):
                continue
            edges = value.get("edges", {})
            if isinstance(edges, dict):
                result[key] = {"enabled": value.get("enabled", True) is True,
                    "edges": {k:v for k,v in edges.items() if k in SIDES and type(v) is int and 1 <= v <= 3}}
    return result


def launch_entry():
    def quote(arg):
        if any(c in arg for c in "\n\r"):
            raise ValueError("Invalid launcher path")
        return '"' + ''.join(('\\'+c if c in '\\"$\x60' else c) for c in arg).replace('%','%%').replace('\\','\\\\') + '"'
    root = Path(__file__).resolve().parent.parent
    return ("[Desktop Entry]\nType=Application\nName=Lunifier 3\nExec=" + quote(sys.executable)
            + " -m lunifier.desk\nPath=" + str(root).replace('\\','\\\\') + "\nTerminal=false\n")


def action(group, name, fn):
    row = Adw.ActionRow(title=name, activatable=True)
    row.add_suffix(Gtk.Image(icon_name="go-next-symbolic"))
    row.connect("activated", lambda *_: fn())
    group.add(row)
    return row


class Advanced:
    def setup_layout(self, group, combo, cfg):
        self.loading = True
        self.overlay = BorderOverlayManager(self)
        self.monitors = get_monitors()
        self.maps = clean_maps(cfg.get("monitor_configs"))
        self.display = combo(group, "Display", [m.name for m in self.monitors])
        self.display.set_selected(0)
        self.use_display = Adw.SwitchRow(title="Use this display", active=True)
        group.add(self.use_display)
        self.host = Adw.EntryRow(title="Computer name")
        self.host.set_text(str(cfg.get("host_name",socket.gethostname()))[:48])
        self.display.set_use_subtitle(True)
        self.host.connect("changed", self.update)
        self.use_display.connect("notify::active", self.update)
        self.display.connect("notify::selected", self.draw_layout)
        self.numbers = {}

    def spin(self, group, cfg, key, label, low, high, step, default):
        row = Adw.SpinRow.new_with_range(low, high, step)
        row.set_title(label)
        value = cfg.get(key, default)
        row.set_value(value if type(value) is int and low <= value <= high else default)
        group.add(row)
        row.connect("notify::value", self.update)
        self.numbers[key] = row
        return row

    def toggle(self, group, cfg, key, title, default=False):
        row = Adw.SwitchRow(title=title, active=cfg.get(key,default) is True)
        row.connect("notify::active", self.update)
        group.add(row)
        return row

    def timing(self, group, cfg):
        old = cfg.get("Edge delay")
        default = [350,150,600,1000][old] if type(old) is int and 0<=old<=3 else 350
        self.delay = self.spin(group,cfg,"hold_delay_ms","Edge delay (ms)",50,1500,25,default)
        self.span = self.spin(group,cfg,"border_active_zone_pct","Active center (%)",10,100,5,50)
        self.cooldown = self.spin(group,cfg,"cooldown_ms","Cooldown (ms)",200,5000,100,500)
        self.knock = self.toggle(group,cfg,"knock_enabled","Require two separate touches")
        self.timeout = self.spin(group,cfg,"knock_timeout_ms","Second touch within (ms)",200,5000,100,1000)

    def draw_layout(self, *_):
        self.loading = True
        data = self.maps.get(str(self.display.get_selected()), {})
        self.use_display.set_active(data.get("enabled", True))
        for edge, row in zip(SIDES,self.edges):
            row.set_selected(data.get("edges", {}).get(edge,0))
        self.loading = False
        self.update()

    def capture_layout(self, cfg):
        current = str(self.display.get_selected())
        self.maps[current] = {"enabled":self.use_display.get_active(),
            "edges":{e:r.get_selected() for e,r in zip(SIDES,self.edges) if r.get_selected() in (1,2,3)}}
        for row in self.edges:
            row.set_sensitive(self.use_display.get_active())
        self.timeout.set_sensitive(self.knock.get_active())
        cfg.update({k:int(row.get_value()) for k,row in self.numbers.items()})
        cfg.update(monitor_configs=self.maps, host_name=self.host.get_text(), knock_enabled=self.knock.get_active(),
                   sync_cursor_position=self.align.get_active(), resume=self.resume.get_active(),
                   repeat=self.repeat.get_active(), minimized=self.minimized.get_active())
        set_log_level(["normal","debug","none"][self.level.get_selected()])
        return {m.id:self.maps.get(m.id, {"enabled":False,"edges":{}}) for m in self.monitors}

    def preview_edges(self):
        edges = {k:[edge for edge,ch in v["edges"].items() if ch != self.home.get_selected()+1]
                 for k,v in self.maps.items() if v["enabled"]}
        edges = {k:v for k,v in edges.items() if v}
        if edges:
            self.overlay.show(int(self.span.get_value()), edges)
        else:
            self.stack.set_visible_child_name("desk")
            self.info.set_title("Choose an edge and another channel first.")

    def import_layout(self):
        if self.busy:
            return
        self.stack.set_visible_child_name("desk")
        try:
            path = Path(GLib.get_user_config_dir()) / "lunifier/config.json"
            raw = json.loads(path.read_text())
            if not isinstance(raw, dict):
                raise ValueError
        except (ValueError,OSError):
            self.info.set_title("Couldn’t load the 2.x settings.")
            return
        self.loading = True
        self.enabled.set_active(False)
        self.resume.set_active(False)
        self.link.set_active(False)
        self.disconnect_peer()
        self.maps = clean_maps(raw.get("monitor_configs"))
        if "0" not in self.maps:
            self.maps.update(clean_maps({"0":{"edges":raw.get("edge_channels",{})}}))
        self.host.set_text(str(raw.get("host_name",socket.gethostname()))[:48])
        if type(raw.get("my_channel")) is int and raw["my_channel"] in (1,2,3):
            self.home.set_selected(raw["my_channel"]-1)
        for key,row in self.numbers.items():
            if type(raw.get(key)) is int:
                row.set_value(max(row.get_adjustment().get_lower(),min(row.get_adjustment().get_upper(),raw[key])))
        self.knock.set_active(raw.get("knock_enabled") is True)
        self.align.set_active(raw.get("sync_cursor_position",True) is True)
        self.draw_layout()
        self.info.set_title("Imported 2.x layout and timing. Review each display before enabling edges.")

    def diagnostics(self, page, diagnostics, combo, cfg):
        group = Adw.PreferencesGroup(title="Startup")
        page.add(group)
        path = Path(GLib.get_user_config_dir()) / "autostart/lunifier3-preview.desktop"
        self.login = Adw.SwitchRow(title="Launch at sign-in", active=path.is_file())
        group.add(self.host)
        group.add(self.login)
        def change(row, *_):
            try:
                if row.get_active():
                    path.parent.mkdir(parents=True,exist_ok=True)
                    path.write_text(launch_entry())
                else:
                    path.unlink(missing_ok=True)
            except (OSError,ValueError):
                self.info.set_title("Couldn’t update the login entry.")
        self.login.connect("notify::active", change)
        self.minimized = self.toggle(group,cfg,"minimized","Start in the tray")
        self.resume = self.toggle(group,cfg,"resume","Enable configured edges on launch")
        action(group,"Import 2.x layout and timing",self.import_layout)
        group = Adw.PreferencesGroup(title="Activity log")
        diagnostics.add(group)
        self.level = combo(group,"Logging",["Normal","Debug","Off"])
        self.lines = deque(maxlen=150)
        self.logs = Gtk.TextView(editable=False,monospace=True,wrap_mode=Gtk.WrapMode.WORD_CHAR)
        self.logs.set_left_margin(12)
        self.logs.set_right_margin(12)
        self.logs.set_top_margin(10)
        self.logs.set_bottom_margin(10)
        log_row = Adw.PreferencesRow(activatable=False, selectable=False)
        log_row.set_child(Gtk.ScrolledWindow(child=self.logs, min_content_height=180))
        group.add(log_row)
        action(group,"Copy logs",lambda:self.get_clipboard().set("\n".join(self.lines)))
        action(group,"Clear view",self.clear_logs)
        group = Adw.PreferencesGroup(title="About")
        diagnostics.add(group)
        group.add(Adw.ActionRow(title="Lunifier 3.0 Preview 8",subtitle="Silviu Vlasceanu · MIT"))
        group.add(Gtk.LinkButton(uri="https://github.com/silviuk/Lunifier", label="GitHub and support"))
        add_log_listener(self.append_log)

    def clear_logs(self):
        self.lines.clear()
        self.logs.get_buffer().set_text("")

    def append_log(self, line):
        def display():
            if not self.closed:
                self.lines.appendleft(line[:1000])
                self.logs.get_buffer().set_text("\n".join(self.lines))
            return False
        GLib.idle_add(display)

    def shutdown_advanced(self):
        remove_log_listener(self.append_log)
        self.overlay.close()
