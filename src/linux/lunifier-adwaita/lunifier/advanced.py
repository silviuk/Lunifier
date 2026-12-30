import json
import os
import socket
import sys
from pathlib import Path
from collections import deque
from gi.repository import Adw, GLib, Gtk, Gio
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
    def edge_map(self, group, cfg):
        grid = Gtk.Grid(column_homogeneous=True, column_spacing=6, row_spacing=6,
                        margin_top=10, margin_bottom=10, margin_start=6, margin_end=6)
        center = Gtk.Image(icon_name="video-display-symbolic", pixel_size=32)
        grid.attach(center, 2, 1, 1, 1)
        rows = []
        for side, (col, row) in zip(SIDES, [(0,1), (3,1), (1,0), (1,2)]):
            box = Gtk.ListBox(selection_mode=Gtk.SelectionMode.NONE, css_classes=["boxed-list"])
            picker = Adw.ComboRow(title=side.title(), use_subtitle=True,
                                  model=Gtk.StringList.new(["Off","1","2","3"]))
            value = cfg.get(side.title())
            picker.set_selected(value if type(value) is int and value in range(4) else 0)
            rows.append(picker)
            box.append(picker)
            grid.attach(box, col, row, 2 if row == 1 else 3, 1)
        holder = Adw.PreferencesRow(activatable=False, selectable=False)
        holder.set_child(grid)
        group.add(holder)
        return rows

    def read_displays(self):
        if self.wayland:
            from .wayland import logical_monitors
            return logical_monitors(self.get_display())
        return get_monitors()

    def display_keys(self):
        outputs = list(self.get_display().get_monitors())
        keys = []
        for m in self.monitors:
            key = f"geometry:{m.left}:{m.top}:{m.width}:{m.height}"
            for output in outputs:
                rect, scale = output.get_geometry(), output.get_scale_factor()
                if self.wayland:
                    scale = 1
                if (rect.x*scale, rect.y*scale, rect.width*scale, rect.height*scale) == (m.left,m.top,m.width,m.height):
                    if output.get_connector():
                        key = f"{output.get_connector()}:{output.get_manufacturer()}:{output.get_model()}"
                    break
            keys.append(key)
        return keys

    def restore_outputs(self):
        self.output_keys = self.display_keys()
        if self.saved_outputs:
            self.maps = {str(i): self.saved_outputs.get(key, {"enabled":False, "edges":{}})
                         for i,key in enumerate(self.output_keys)}

    def watch_displays(self):
        self.refresh_id = 0
        self.signals = []
        outputs = self.get_display().get_monitors()
        self.signals.append((outputs, outputs.connect("items-changed", self.queue_refresh)))
        for output in outputs:
            for prop in ("geometry", "scale-factor"):
                self.signals.append((output, output.connect("notify::"+prop, self.queue_refresh)))
        self.subscriptions = []
        for bus, interface, signal in [(Gio.BusType.SESSION,"org.gnome.ScreenSaver","ActiveChanged"),
                                       (Gio.BusType.SYSTEM,"org.freedesktop.login1.Manager","PrepareForSleep")]:
            try:
                connection = Gio.bus_get_sync(bus, None)
                token = connection.signal_subscribe(interface.removesuffix(".Manager"), interface, signal,
                    None, None, Gio.DBusSignalFlags.NONE, self.session_changed)
                self.subscriptions.append((connection,token))
            except GLib.Error:
                pass

    def session_changed(self, conn, sender, path, interface, signal, params, *_):
        if not self.closed:
            if self.bridge:
                self.bridge.resume_until = 0
            self.enabled.set_active(False)
            if params.unpack()[0]:
                self.link.set_active(False)
            if not params.unpack()[0]:
                self.queue_refresh()

    def queue_refresh(self, *_):
        if self.closed:
            return
        if self.bridge:
            self.bridge.resume_until = 0
        self.enabled.set_active(False)
        self.link.set_active(False)
        if self.refresh_id:
            GLib.source_remove(self.refresh_id)
        self.refresh_id = GLib.timeout_add(450, self.refresh_outputs)

    def refresh_outputs(self):
        self.refresh_id = 0
        self.unwatch_displays()
        self.loading = True
        self.monitors = self.read_displays()
        self.restore_outputs()
        self.display.set_model(Gtk.StringList.new([m.name for m in self.monitors]))
        self.display.set_selected(0)
        self.watch_displays()
        self.draw_layout()
        self.info.set_title("Review your display layout before turning edges back on.")
        return False

    def unwatch_displays(self):
        if self.refresh_id:
            GLib.source_remove(self.refresh_id)
        for obj, token in self.signals:
            obj.disconnect(token)
        for conn, token in self.subscriptions:
            conn.signal_unsubscribe(token)

    def setup_layout(self, group, combo, cfg):
        self.loading = True
        self.overlay = BorderOverlayManager(self)
        self.monitors = self.read_displays()
        self.maps = clean_maps(cfg.get("monitor_configs"))
        self.saved_outputs = {}
        raw = cfg.get("outputs")
        if isinstance(raw, dict):
            for key, value in raw.items():
                clean = clean_maps({"0": value})
                if "0" in clean:
                    self.saved_outputs[key] = clean["0"]
        self.restore_outputs()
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
        if _ and self.loading:
            return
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
        for i,key in enumerate(self.output_keys):
            if str(i) in self.maps:
                self.saved_outputs[key] = self.maps[str(i)]
        cfg["outputs"] = self.saved_outputs
        cfg.update(monitor_configs=self.maps, host_name=self.host.get_text(), knock_enabled=self.knock.get_active(),
                   sync_cursor_position=self.align.get_active(), resume=self.resume.get_active(),
                   repeat=self.repeat.get_active(), minimized=self.minimized.get_active())
        set_log_level(["normal","debug","none"][self.level.get_selected()])
        return {m.id:self.maps.get(m.id, {"enabled":False,"edges":{}}) for m in self.monitors}

    def preview_edges(self):
        edges = {k:[edge for edge,ch in v["edges"].items() if ch != self.home.get_selected()+1]
                 for k,v in self.maps.items() if v["enabled"]}
        edges = {k:v for k,v in edges.items() if v}
        if edges and self.wayland:
            if self.bridge and self.bridge.ready:
                self.bridge.send(self.capture_layout({}), preview=True)
        elif edges:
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
        self.saved_outputs.clear()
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
        group.add(Adw.ActionRow(title="Lunifier 3.0 Preview 14",subtitle="Silviu Vlasceanu · MIT"))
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
