import json
import os
import socket
import sys
from pathlib import Path
from collections import deque
from gi.repository import Adw, GLib, Gtk, Gio, Graphene
from .monitors import get_monitors
from .overlay import BorderOverlayManager
from .logger import add_log_listener, remove_log_listener, set_log_level

SIDES = ("left", "right", "top", "bottom")


class EdgeDiagram(Gtk.Widget):
    """Render in logical pixels, using the current GTK foreground and accent."""
    def __init__(self):
        super().__init__(halign=Gtk.Align.CENTER, can_target=False)
        self.set_size_request(200, 120)
        self.sides = ()
        self.aspect = 16/9
        self.percent = 50

    def geometry(self):
        w, h = min(200, 120*self.aspect), min(120, 200/self.aspect)
        x, y = (200-w)/2, (120-h)/2
        dx, dy = w*self.percent/100, h*self.percent/100
        return (x+3, y+3, w-6, h-6), {
            "left": (x, (120-dy)/2, 6, dy),
            "right": (x+w-6, (120-dy)/2, 6, dy),
            "top": ((200-dx)/2, y, dx, 6),
            "bottom": ((200-dx)/2, y+h-6, dx, 6)}

    def do_snapshot(self, snapshot):
        frame, strips = self.geometry()
        context = self.get_style_context()
        color = context.get_color()
        found, accent = context.lookup_color("accent_bg_color")
        x,y,w,h = frame
        snapshot.push_opacity(0.45)
        for line in [(x,y,w,2), (x,y+h-2,w,2), (x,y+2,2,h-4), (x+w-2,y+2,2,h-4)]:
            snapshot.append_color(color, Graphene.Rect().init(*line))
        snapshot.pop()
        for side in self.sides:
            rect = Graphene.Rect().init(*strips[side])
            snapshot.append_color(accent if found else color, rect)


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


def validate_profile(cfg):
    """Reject malformed layouts before falling back to legacy edge fields."""
    if not isinstance(cfg, dict):
        raise ValueError("Invalid profile")
    for field in ("monitor_configs", "outputs", "unmatched"):
        layouts = cfg.get(field, {})
        if not isinstance(layouts, dict):
            raise ValueError(field)
        for key, layout in layouts.items():
            if (not key or (field != "outputs" and not (key.isdecimal() and len(key)<=2))
                    or not isinstance(layout, dict) or type(layout.get("enabled", True)) is not bool
                    or not isinstance(layout.get("edges"), dict)):
                raise ValueError(field)
            for edge, channel in layout["edges"].items():
                if edge not in SIDES or (channel is not None and
                        (type(channel) is not int or channel not in (1,2,3))):
                    raise ValueError(field)
    for name in ("This computer","Other computer","Theme","Logging"):
        if name in cfg and (type(cfg[name]) is not int or cfg[name] not in range(3)):
            raise ValueError(name)
    for name in ("Left","Right","Top","Bottom"):
        if name in cfg and (type(cfg[name]) is not int or cfg[name] not in range(4)):
            raise ValueError(name)
    if cfg.get("resume") is True and "This computer" not in cfg:
        raise ValueError("Missing home channel")


def read_legacy():
    path = Path(GLib.get_user_config_dir()) / "lunifier/config.json"
    raw = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(raw,dict) or not any(k in raw for k in ("my_channel","monitor_configs","edge_channels","trigger_edge")):
        raise ValueError("Unrecognized 2.x settings")
    maps = clean_maps(raw.get("monitor_configs"))
    if "0" not in maps:
        fallback = {raw["trigger_edge"]:raw.get("target_channel",2)} if isinstance(raw.get("trigger_edge"),str) else {}
        maps.update(clean_maps({"0":{"edges":raw.get("edge_channels",fallback)}}))
    raw["monitor_configs"] = maps
    return raw


def login_path():
    folder = Path(GLib.get_user_config_dir()) / "autostart"
    current = folder / "lunifier.desktop"
    preview = folder / "lunifier3-preview.desktop"
    if preview.is_file() and not preview.is_symlink():
        try:
            if " -m lunifier.desk" in preview.read_text():
                if current.is_file():
                    preview.unlink()
                elif not current.is_symlink():
                    preview.rename(current)
        except (OSError, UnicodeError):
            return preview
    return current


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
    def edge_map(self, box, cfg, monitor):
        grid = Gtk.Grid(column_homogeneous=True, column_spacing=10, row_spacing=10,
                        halign=Gtk.Align.CENTER)
        grid.attach(monitor, 0, 1, 2, 1)
        rows = []
        for side in SIDES:
            picker = Gtk.DropDown(model=Gtk.StringList.new(["Off","1","2","3"]), halign=Gtk.Align.FILL)
            picker.update_property([Gtk.AccessibleProperty.LABEL], [side.title()])
            value = cfg.get(side.title())
            picker.set_selected(value if type(value) is int and value in range(4) else 0)
            rows.append(picker)
            field = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
            field.append(Gtk.Label(label=side.title(), css_classes=["caption","dim-label"]))
            field.append(picker)
            col, row = {"top":(1,0), "left":(0,0), "right":(1,2), "bottom":(0,2)}[side]
            grid.attach(field, col, row, 1, 1)
        box.append(grid)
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

    def keep_unmatched(self):
        for key, layout in self.maps.items():
            if int(key) >= len(self.monitors) and layout["edges"]:
                self.unmatched[key] = layout

    def apply_unmatched(self, key):
        current = str(self.display.get_selected())
        if key not in self.unmatched or self.maps.get(current, {}).get("edges"):
            return
        self.enabled.set_active(False)
        self.resume.set_active(False)
        self.maps[current] = self.unmatched.pop(key)
        self.draw_layout()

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
            self.blocked = bool(params.unpack()[0])
            self.update_listener()
            if self.blocked:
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
        self.unmatched = clean_maps(cfg.get("unmatched"))
        if not cfg.get("outputs"):
            self.keep_unmatched()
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
        self.restore_rows = {}
        for i in self.unmatched:
            self.add_restore_row(group, i)
        self.display_group = group
        self.use_display = Adw.SwitchRow(title="Use this display", active=True)
        group.add(self.use_display)
        self.host = Adw.EntryRow(title="Computer name")
        self.host.set_text(str(cfg.get("host_name",socket.gethostname()))[:48])
        self.display.set_use_subtitle(True)
        self.host.connect("changed", self.update)
        self.use_display.connect("notify::active", self.update)
        self.display.connect("notify::selected", self.draw_layout)
        self.numbers = {}

    def add_restore_row(self, group, key):
        row = action(group, f"Use imported display {int(key)+1} layout here",
                     lambda: self.apply_unmatched(key))
        self.restore_rows[key] = row

    def spin(self, group, cfg, key, label, low, high, step, default):
        row = Adw.SpinRow.new_with_range(low, high, step)
        row.set_title(label)
        value = cfg.get(key, default)
        row.set_value(value if type(value) is int and low <= value <= high else default)
        (group.add_row if isinstance(group, Adw.ExpanderRow) else group.add)(row)
        row.connect("notify::value", self.update)
        self.numbers[key] = row
        return row

    def toggle(self, group, cfg, key, title, default=False):
        row = Adw.SwitchRow(title=title, active=cfg.get(key,default) is True)
        row.connect("notify::active", self.update)
        (group.add_row if isinstance(group, Adw.ExpanderRow) else group.add)(row)
        return row

    def active_area(self, page, cfg):
        group = Adw.PreferencesGroup(title="Active area")
        page.add(group)
        self.diagram = EdgeDiagram()
        self.percent = Gtk.Label(css_classes=["title-2"], halign=Gtk.Align.CENTER,
                                 valign=Gtk.Align.CENTER)
        monitor = Gtk.Overlay(child=self.diagram, halign=Gtk.Align.CENTER)
        monitor.add_overlay(self.percent)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8, margin_top=18,
                      margin_bottom=14, margin_start=16, margin_end=16)
        self.edges = self.edge_map(box, cfg, monitor)
        self.span = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 10, 100, 5)
        self.span.set_round_digits(0)
        self.span.update_property([Gtk.AccessibleProperty.LABEL], ["Active length (%)"])
        value = cfg.get("border_active_zone_pct")
        self.span.set_value(value if type(value) is int and 10 <= value <= 100 else 50)
        self.numbers["border_active_zone_pct"] = self.span
        self.span.connect("value-changed", self.span_changed)
        self.preview_timer = 0
        box.append(self.span)
        self.area_hint = Gtk.Label(wrap=True, xalign=0, css_classes=["dim-label"])
        box.append(self.area_hint)
        row = Adw.PreferencesRow(activatable=False, selectable=False)
        row.set_child(box)
        group.add(row)
        self.preview = action(group, "Preview active edges", self.preview_edges)

    def sample_display(self):
        index = self.display.get_selected()
        if self.use_display.get_active() and index < len(self.monitors) and not any(
                row.get_selected() in (1,2,3) for row in self.edges):
            return self.monitors[index]
        return None

    def draw_area(self):
        index = self.display.get_selected()
        if index < len(self.monitors):
            m = self.monitors[index]
            self.diagram.aspect = max(0.55, min(4, m.width/max(1,m.height)))
        here = self.home.get_selected()+1
        sides = self.maps.get(str(index), {}).get("edges", {})
        pct = int(self.span.get_value())
        self.diagram.percent = pct
        self.diagram.sides = tuple(e for e,ch in sides.items() if ch != here and self.use_display.get_active())
        sample = self.sample_display() is not None
        if sample:
            self.diagram.sides = SIDES
        self.preview.set_title("Preview all four edges" if sample else "Preview active edges")
        self.diagram.queue_draw()
        self.percent.set_label(f"{pct}%")
        if not self.use_display.get_active():
            hint = "This display is disabled."
        elif here in sides.values():
            hint = "Edges pointing here are inactive. Choose another channel or Off."
        elif sample:
            hint = "Sample only. Choose a destination channel above to use an edge."
        elif pct == 100:
            hint = "The full length of each highlighted edge is active."
        else:
            hint = f"The middle {pct}% is active. Each end has a {(100-pct)/2:g}% gap."
        self.area_hint.set_label(hint)
        self.span.update_property([Gtk.AccessibleProperty.VALUE_TEXT], [f"{pct}%"])

    def span_changed(self, *_):
        if self.loading or self.closed:
            return
        self.draw_area()
        if not self.preview_timer:
            self.preview_timer = GLib.timeout_add(80, self.apply_span)

    def apply_span(self):
        self.preview_timer = 0
        if not self.closed:
            self.update(preview=self.stack.get_visible_child_name() == "edges")
        return False

    def timing(self, group, cfg):
        old = cfg.get("Edge delay")
        default = [350,150,600,1000][old] if type(old) is int and 0<=old<=3 else 350
        self.delay = self.spin(group,cfg,"hold_delay_ms","Edge delay (ms)",50,1500,25,default)
        advanced = Adw.ExpanderRow(title="Advanced timing")
        group.add(advanced)
        group = advanced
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
        cfg["unmatched"] = self.unmatched
        for key,row in self.restore_rows.items():
            row.set_visible(key in self.unmatched and not self.maps[current]["edges"])
            if key in self.unmatched:
                row.set_subtitle(" · ".join(f"{e.title()} → {ch}" for e,ch in self.unmatched[key]["edges"].items()))
        cfg.update(monitor_configs=self.maps, host_name=self.host.get_text(), knock_enabled=self.knock.get_active(),
                   sync_cursor_position=self.align.get_active(), resume=self.resume.get_active(),
                   repeat=self.repeat.get_active(), minimized=self.minimized.get_active())
        set_log_level(["normal","debug","none"][self.level.get_selected()])
        return {m.id:self.maps.get(m.id, {"enabled":False,"edges":{}}) for m in self.monitors}

    def preview_edges(self):
        edges = {k:[edge for edge,ch in v["edges"].items() if ch != self.home.get_selected()+1]
                 for k,v in self.maps.items() if v["enabled"]}
        edges = {k:v for k,v in edges.items() if v}
        sample = self.sample_display()
        if sample is not None:
            edges = {sample.id: list(SIDES)}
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
            raw = read_legacy()
        except (ValueError,OSError):
            self.info.set_title("Couldn’t load the 2.x settings.")
            return
        self.loading = True
        self.enabled.set_active(False)
        self.resume.set_active(False)
        self.link.set_active(False)
        self.disconnect_peer()
        self.saved_outputs.clear()
        self.maps = raw["monitor_configs"]
        self.unmatched.clear()
        self.keep_unmatched()
        for key in self.unmatched:
            if key not in self.restore_rows:
                self.add_restore_row(self.display_group, key)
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
        path = login_path()
        self.login = Adw.SwitchRow(title="Launch at sign-in", active=path.is_file())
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
        log_row = Adw.PreferencesRow(activatable=False, selectable=False, vexpand=True)
        log_row.set_child(Gtk.ScrolledWindow(child=self.logs, min_content_height=180, vexpand=True))
        group.add(log_row)
        action(group,"Copy logs",lambda:self.get_clipboard().set("\n".join(self.lines)))
        action(group,"Clear view",self.clear_logs)
        about = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6, halign=Gtk.Align.CENTER)
        about.append(Gtk.Image(icon_name="lunifier", pixel_size=56))
        about.append(Gtk.Label(label="Lunifier 3.0 RC10", css_classes=["title-2"]))
        about.append(Gtk.Label(label="Silviu Vlasceanu · MIT License", css_classes=["dim-label"]))
        about.append(Gtk.LinkButton(uri="https://silviuk.github.io/Lunifier/", label="Lunifier website"))
        page.add(about)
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
        if self.preview_timer:
            GLib.source_remove(self.preview_timer)
        remove_log_listener(self.append_log)
        self.overlay.close()
