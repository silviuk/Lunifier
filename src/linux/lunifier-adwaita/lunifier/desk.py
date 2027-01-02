"""Lunifier 3.0 RC12. Start with python3 -m lunifier.desk."""
import json
import sys
import os
from pathlib import Path
import threading
import time
from .easy_switch import Listener, next_channel
import tempfile
import gi
gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
from gi.repository import Adw, Gtk, GLib, GObject, Gio
from .providers import Logitech, providers
from .edge_detector import ScreenEdgeDetector
from .bt_link import get_local_bluetooth_mac
from .paired import PairedLink, entry, valid_peer, safe_text, normalize_peer
from .clipboard import ClipboardManager, CursorManager
from .monitors import get_monitor_for_point, get_virtual_desktop_bounds
from .tray import LunifierTray
from .logger import log
from .shortcuts import Shortcuts

PATH = Path(GLib.get_user_config_dir()) / "lunifier3" / "desk.json"
WAYLAND_SHARING = "Allow in GNOME for this connection only. Text can include passwords."
EDGES = ("Left", "Right", "Top", "Bottom")


from .advanced import Advanced, action, read_legacy, validate_profile


def migrate_settings(raw):
    # Only carry over compatible fields. Sharing and edge activation need fresh consent.
    def number(key, low, high, default):
        value = raw.get(key)
        return min(high,max(low,value)) if type(value) is int else default

    mode = {"bluetooth":6,"unifying":7}.get(str(raw.get("connection_support")).lower(),0)
    if not mode and raw.get("switch_backend") == "solaar":
        mode = 8
    peer = normalize_peer(raw["bt_peer_address"]) if isinstance(raw.get("bt_peer_address"),str) else ""
    cfg = {
        "This computer":number("my_channel",1,3,1)-1,
        "Other computer":number("target_channel",1,3,2)-1,
        "Connection":mode, "peer":peer if valid_peer(peer) else "",
        "Theme":{"light":1,"dark":2}.get(str(raw.get("theme")).lower(),0),
        "Logging":{"debug":1,"none":2}.get(str(raw.get("log_level")).lower(),0),
        "minimized":raw.get("start_minimized") is True,
        "monitor_configs":raw["monitor_configs"],
        "hold_delay_ms":number("hold_delay_ms",50,1500,250),
        "cooldown_ms":number("cooldown_ms",200,5000,500),
        "border_active_zone_pct":number("border_active_zone_pct",10,100,50),
        "knock_enabled":raw.get("knock_enabled") is True,
        "knock_timeout_ms":number("knock_timeout_ms",200,5000,1000),
        "bt_rfcomm_port":number("bt_rfcomm_port",1,30,5),
        "sync_cursor_position":raw.get("sync_cursor_position",True) is True,
    }
    if isinstance(raw.get("host_name"),str):
        cfg["host_name"] = raw["host_name"][:48]
    return cfg


def save_settings(cfg):
    PATH.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    with tempfile.NamedTemporaryFile(dir=PATH.parent,mode="w",delete=False) as tmp:
        try:
            json.dump(cfg,tmp)
            tmp.close()
            os.replace(tmp.name,PATH)
        finally:
            Path(tmp.name).unlink(missing_ok=True)


class Page(Gtk.ScrolledWindow):
    def __init__(self):
        self.groups = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=22,
                              margin_top=18, margin_bottom=24, margin_start=18, margin_end=18)
        super().__init__(child=self.groups, hscrollbar_policy=Gtk.PolicyType.NEVER, hexpand=True)

    def add(self, group):
        self.groups.append(group)


class Desk(Adw.ApplicationWindow, Advanced):
    def __init__(self, app):
        super().__init__(application=app, title="Lunifier 3.0 RC12", default_width=940, default_height=760)
        self.loading = True
        self.wayland = bool(os.getenv("WAYLAND_DISPLAY"))
        self.bridge = None
        self.backends = providers()
        self.detector = None
        self.busy = False
        self.closed = False
        self.listener = self.retiring = None
        self.blocked = False
        self.quiet_until = 0
        self.quitting = False
        self.connect("close-request", self.request_close)
        self.set_size_request(320, 320)
        self.stack = Adw.ViewStack()
        self.sidebar = Gtk.ListBox(css_classes=["navigation-sidebar"])
        self.pages = {}
        self.split = Adw.OverlaySplitView(min_sidebar_width=196, max_sidebar_width=236,
                                          sidebar_width_fraction=0.25)
        menu = Adw.ToolbarView()
        menu.add_top_bar(Adw.HeaderBar(title_widget=Adw.WindowTitle(title="Lunifier")))
        menu.set_content(Gtk.ScrolledWindow(child=self.sidebar, hscrollbar_policy=Gtk.PolicyType.NEVER))
        self.split.set_sidebar(menu)
        self.heading = Adw.WindowTitle()
        header = Adw.HeaderBar(title_widget=self.heading)
        toggle = Gtk.ToggleButton(icon_name="sidebar-show-symbolic", tooltip_text="Show sidebar")
        header.pack_start(toggle)
        self.split.bind_property("show-sidebar", toggle, "active",
                                 GObject.BindingFlags.BIDIRECTIONAL | GObject.BindingFlags.SYNC_CREATE)
        self.split.bind_property("collapsed", toggle, "visible", GObject.BindingFlags.SYNC_CREATE)
        toolbar = Adw.ToolbarView(content=self.stack)
        toolbar.add_top_bar(header)
        self.split.set_content(toolbar)
        self.toasts = Adw.ToastOverlay(child=self.split)
        self.set_content(self.toasts)
        narrow = Adw.Breakpoint.new(Adw.BreakpointCondition.parse("max-width: 660sp"))
        narrow.add_setter(self.split, "collapsed", True)
        self.add_breakpoint(narrow)
        self.sidebar.connect("row-activated", self.navigate)

        def tab(key, title, icon):
            content = Page()
            self.stack.add_titled_with_icon(content, key, title, icon)
            row = Gtk.ListBoxRow()
            line = Gtk.Box(spacing=12, margin_start=10, margin_end=10, margin_top=10, margin_bottom=10)
            line.append(Gtk.Image(icon_name=icon))
            line.append(Gtk.Label(label=title))
            row.set_child(line)
            self.pages[key] = row
            self.sidebar.append(row)
            return content

        page = tab("desk", "Dashboard", "user-home-symbolic")
        switching = Adw.PreferencesGroup()
        page.add(switching)
        self.enabled = Adw.SwitchRow(title="Edge switching")
        switching.add(self.enabled)
        self.clear_conflicts = action(switching, "Clear edges pointing to this computer", self.clear_local_edges)
        group = Adw.PreferencesGroup(title="Easy-Switch")
        page.add(group)
        self.protect_settings = False
        notice = None
        cfg = {}
        try:
            cfg = json.loads(PATH.read_text(encoding="utf-8-sig"))
            validate_profile(cfg)
        except FileNotFoundError:
            try:
                cfg = migrate_settings(read_legacy())
                notice = "Imported your 2.x settings. Check your displays before enabling screen edges."
            except FileNotFoundError:
                pass
            except (OSError, ValueError, RecursionError):
                notice = "Couldn’t import 2.x settings. You can retry in Settings."
        except (OSError, ValueError, RecursionError):
            cfg = {}
            self.protect_settings = True
            notice = "Couldn’t read your settings. Saving is paused to protect the original file."

        def combo(group, key, values):
            row = Adw.ComboRow(title=key, model=Gtk.StringList.new(values))
            val = cfg.get(key)
            row.set_selected(val if type(val) is int and 0 <= val < len(values) else 0)
            (group.add_row if isinstance(group, Adw.ExpanderRow) else group.add)(row)
            return row

        channels = ["Channel 1", "Channel 2", "Channel 3"]
        self.home = combo(group, "This computer", channels)
        self.rows = []
        self.indicators = []
        for n, label in enumerate(channels, 1):
            row = Adw.ActionRow(title=label, activatable=True)
            row.add_prefix(Gtk.Image(icon_name="video-display-symbolic"))
            indicator = Gtk.Image()
            row.add_suffix(indicator)
            row.connect("activated", self.ask, n)
            self.rows.append(row)
            self.indicators.append(indicator)
            group.add(row)
        self.setup = Adw.ExpanderRow(title="Set up your first edge")
        switching.add(self.setup)
        self.first_side = combo(self.setup, "Screen edge", list(EDGES))
        self.first_side.set_selected(1)
        self.first_target = combo(self.setup, "Switch to", channels)
        self.first_target.set_selected(1)
        assign = Adw.ActionRow(title="Assign and review", activatable=True)
        assign.add_suffix(Gtk.Image(icon_name="go-next-symbolic"))
        assign.connect("activated", self.assign_first)
        self.setup.add_row(assign)
        self.edge_status = action(switching, "Configure screen edges", lambda: self.stack.set_visible_child_name("edges"))
        hardware = Adw.PreferencesGroup(title="Devices")
        page.add(hardware)
        # Migrate the original connection IDs. Never resume a removed mode.
        old = cfg.get("Connection",0)
        if type(old) is not int or old not in (0,1,2,6,7,8):
            cfg["resume"] = False
            old = 0
        cfg["Connection"] = old-3 if old>=6 else old
        self.connections = Adw.ExpanderRow(title="Connection")
        hardware.add(self.connections)
        self.provider = combo(self.connections, "Connection", ["Automatic · all Logitech devices", "Logi Bolt",
                                    "Unifying", "Bluetooth only", "USB receivers only", "Solaar"])
        self.provider.set_use_subtitle(True)
        self.follow = self.toggle(hardware, cfg, "follow", "Follow Easy-Switch")
        self.follow.set_subtitle("Use a supported device’s channel key to switch the others. Match channel numbers on each computer.")
        self.info = Adw.ActionRow(title=notice or "Wake your mouse or keyboard, then check devices.", use_markup=False)
        hardware.add(self.info)
        self.info.connect("notify::title", self.show_message)
        self.hardware = hardware
        self.device_rows = []
        scan = Gtk.Button(label="Check devices", valign=Gtk.Align.CENTER)
        scan.connect("clicked", lambda *_: self.run(self.backend().discover))
        self.scan = scan
        hardware.set_header_suffix(scan)
        edge_page = tab("edges", "Screen edges", "video-display-symbolic")
        edges = Adw.PreferencesGroup(title="Display layout")
        edge_page.add(edges)
        self.setup_layout(edges,combo,cfg)
        self.parked = None
        self.repeat = Adw.SwitchRow(title="Rearm after the pointer returns")
        edges.add(self.repeat)
        self.repeat.set_active(cfg.get("repeat", True) is True)
        self.repeat.connect("notify::active",self.update)
        self.repeat.connect("notify::active", lambda row, *_: None if row.get_active() else self.enabled.set_active(False))
        self.active_area(edge_page, cfg)
        timing = Adw.PreferencesGroup(title="Timing")
        edge_page.add(timing)
        self.modifier = combo(timing, "Hold at the edge", ["No key required", "Ctrl", "Shift", "Alt", "Super"])
        self.timing(timing, cfg)
        self.peer = self.tracker = self.shortcuts = None
        self.prompt = self.share = False
        self.tray = LunifierTray(self.present, self.quit_desk, self.shortcut)
        self.tray.toggle = lambda: self.enabled.set_active(not self.enabled.get_active()) if self.enabled.get_sensitive() and not self.busy else None
        handoff = Adw.PreferencesGroup(title="Optional Bluetooth sync",
            description="Pair both computers in Bluetooth settings, then choose Find computers on both. Only paired computers running a search appear here.")
        self.no_sync = "--no-btsync" in sys.argv or os.getenv("LUNIFIER_NO_BTSYNC")=="1" or (Path(__file__).parent / "no-btsync").exists()
        if not self.no_sync:
            link_page = tab("link", "Bluetooth sync", "bluetooth-symbolic")
            link_page.add(handoff)
        self.address = Adw.EntryRow(title="Other computer’s Bluetooth address")
        self.address.set_text(str(cfg.get("peer", "")))
        self.search = None
        self.results = []
        self.find = action(handoff, "Find computers", self.find_peers)
        self.hand = handoff
        self.local = Adw.ActionRow(title="This computer’s Bluetooth address", subtitle_selectable=True)
        handoff.add(self.local)
        self.remote = combo(handoff, "Other computer", channels)
        if "Other computer" not in cfg:
            self.remote.set_selected(1)
        manual = Adw.ExpanderRow(title="Manual setup")
        handoff.add(manual)
        manual.add_row(self.address)
        self.manual = manual
        self.port = self.spin(manual,cfg,"bt_rfcomm_port","Bluetooth port",1,30,1,5)
        self.listen = self.toggle(manual,cfg,"listen","Other computer is a Mac")
        self.listen.set_subtitle("A Mac always starts the connection.")
        self.link = Adw.SwitchRow(title="Connect over Bluetooth")
        self.copy = Adw.SwitchRow(title="Share plain text after switching",
            subtitle=WAYLAND_SHARING if self.wayland else
                     "This can include passwords. Use only with a trusted computer. Turns off on disconnect.")
        handoff = Adw.PreferencesGroup(title="Sharing")
        if not self.no_sync:
            link_page.add(handoff)
        handoff.add(self.link)
        self.align=self.toggle(handoff,cfg,"sync_cursor_position","Move pointer on arrival",True)
        handoff.add(self.copy)
        self.link.connect("notify::active", self.update)
        self.address.connect("changed", self.update)
        self.copy.connect("notify::active", self.set_sharing)
        appearance = Adw.PreferencesGroup(title="Appearance")
        page = tab("settings", "Settings", "preferences-system-symbolic")
        mouse = Adw.PreferencesGroup(title="Mouse")
        page.add(mouse)
        self.thumb = combo(mouse, "Thumb button", ["Off", "1 ↔ 2", "1 ↔ 3", "2 ↔ 3", "1 → 2 → 3 → 1"])
        self.thumb.set_use_subtitle(True)
        self.thumb_group = mouse
        page.add(appearance)
        self.theme = combo(appearance, "Theme", ["System", "Light", "Dark"])
        self.keys = Adw.SwitchRow(title="Global shortcuts")
        self.keys.connect("notify::active", self.toggle_keys)
        appearance.add(self.keys)
        quit_row = Adw.ActionRow(title="Quit Lunifier", subtitle="Closing the window keeps Lunifier running when a tray is available.", activatable=True)
        quit_row.add_suffix(Gtk.Image(icon_name="application-exit-symbolic"))
        quit_row.connect("activated", self.quit_desk)
        appearance.add(quit_row)
        self.confirm = self.toggle(appearance, cfg, "confirm", "Confirm manual switches", True)
        labels = Adw.ExpanderRow(title="Rename channels")
        group.add(labels)
        self.names = []
        for i in range(3):
            entry = Adw.EntryRow(title=f"Channel {i+1}")
            entry.set_text(str(cfg.get(f"name{i}", ""))[:32])
            self.names.append(entry)
            labels.add_row(entry)
        self.diagnostics(page, tab("diagnostics", "Diagnostics", "view-list-symbolic"), combo, cfg)
        self.stack.connect("notify::visible-child-name", self.sync_sidebar)
        self.sync_sidebar()
        self.settings = [self.thumb, self.modifier, self.remote, self.provider, self.home, *self.edges, self.theme, self.level]
        self.rename()
        for entry in self.names:
            entry.connect("changed", self.rename)
        self.provider.connect("notify::selected", lambda *_: self.show_devices([]))
        self.keys.set_active(cfg.get("keys") is True)
        self.keys.connect("notify::active", self.update)
        for c in self.settings:
            c.connect("notify::selected", self.update)
        self.enabled.connect("notify::active", self.update)
        self.enabled.connect("notify::active", lambda *_: self.prepare_switch())
        if self.maps:
            self.draw_layout()
        else:
            self.loading = False
            self.update()
        if self.wayland:
            from .wayland import ShellBridge
            self.bridge = ShellBridge(self)
        self.watch_displays()
        self.keep_result = False
        self.refresh_generation = 0
        self.refreshing = False
        self.refresh_timer = 0
        self.first_target.connect("notify::selected", self.validate_first)
        if app.get_application_id() != "io.github.silviuk.Lunifier.Test":
            self.refresh_timer = GLib.timeout_add_seconds(12, self.refresh_devices)
            self.connect("map", lambda *_: GLib.idle_add(self.refresh_once))
            self.provider.connect("notify::selected", lambda *_: GLib.idle_add(self.refresh_once))
        if not self.wayland:
            self.resume_edges()

    def clear_local_edges(self):
        here = self.home.get_selected()+1
        for m in self.monitors:
            layout = self.maps.get(m.id)
            if layout and layout["enabled"]:
                layout["edges"] = {e:c for e,c in layout["edges"].items() if c != here}
        self.draw_layout()

    def validate_first(self, *_):
        if not self.loading and self.first_target.get_selected() == self.home.get_selected():
            self.first_target.set_selected(1 if self.home.get_selected()==0 else 0)

    def assign_first(self, *_):
        target = self.first_target.get_selected()
        edge = self.edges[self.first_side.get_selected()]
        if target in range(3) and target != self.home.get_selected() and not edge.get_selected():
            edge.set_selected(target+1)
            self.stack.set_visible_child_name("edges")

    def refresh_once(self):
        self.refresh_devices()
        return False

    def refresh_devices(self):
        if self.closed:
            return False
        if (self.refreshing or self.busy or self.prompt or not self.get_mapped()
                or self.stack.get_visible_child_name() != "desk"):
            return True
        backend, generation = self.backend(), self.refresh_generation
        self.refreshing = True
        def display(result):
            self.refreshing = False
            if (self.closed or self.busy or self.prompt or generation != self.refresh_generation
                    or self.backend() is not backend or self.stack.get_visible_child_name() != "desk"):
                return False
            lines = result.splitlines()
            self.show_devices(lines if all(" · " in line for line in lines) else [])
            if not self.keep_result and not self.protect_settings and not self.info.get_title().startswith(("Imported","Couldn’t")):
                self.info.set_title("Ready" if self.device_rows else "Wake your devices or check the connection.")
            return False
        def scan():
            try:
                result = backend.discover()
            except Exception:
                result = ""
            GLib.idle_add(display, result)
        threading.Thread(target=scan, daemon=True).start()
        return True

    def resume_edges(self):
        if self.resume.get_active() and self.enabled.get_sensitive() and not self.busy and not self.prompt:
            self.enabled.set_active(True)

    def rename(self, *_):
        names = [e.get_text().strip()[:32] for e in self.names]
        self.labels = [f"{i} · {name}" if name else f"Channel {i}" for i, name in enumerate(names, 1)]
        for row, name in zip(self.rows, self.labels):
            row.set_use_markup(False)
            row.set_title(name)
        loading, self.loading = self.loading, True
        for combo in (self.home, self.remote, self.first_target):
            previous = combo.get_selected()
            combo.set_model(Gtk.StringList.new(self.labels))
            combo.set_selected(previous)
        for edge in self.edges:
            previous = edge.get_selected()
            edge.set_model(Gtk.StringList.new(["Off"] + [label if len(label)<=9 else label[:8]+"…" for label in self.labels]))
            edge.set_selected(previous)
        self.loading = loading
        self.update()

    def show_devices(self, lines):
        for row in self.device_rows:
            self.hardware.remove(row)
        self.device_rows = []
        for line in lines:
            name, _, detail = line.partition(" · ")
            parts = detail.split(" · ")
            if parts[-1] not in ("Ready","Sent"):
                log("Devices",line)
                continue
            row = Adw.ActionRow(title=name, subtitle=parts[-1], use_markup=False)
            kind = parts[0]
            if kind in ("Bolt", "Unifying", "Bluetooth"):
                mark = Path(__file__).parent / "marks" / (kind.lower() + ".svg")
                symbol = Gtk.Image.new_from_file(str(mark))
                symbol.set_pixel_size(24)
            else:
                symbol = Gtk.Image(icon_name="input-mouse-symbolic")
            symbol.set_tooltip_text(kind)
            row.add_prefix(symbol)
            if len(parts)>2 and parts[-2] in ("Channel 1","Channel 2","Channel 3"):
                row.set_subtitle(parts[-2])
            self.hardware.add(row)
            self.device_rows.append(row)

    def navigate(self, sidebar, row):
        self.stack.set_visible_child_name(list(self.pages)[row.get_index()])
        if self.split.get_collapsed():
            self.split.set_show_sidebar(False)

    def find_peers(self):
        if self.search:
            self.search.stop()
            return
        from .discovery import Search
        for row in self.results:
            self.hand.remove(row)
        self.results.clear()
        self.find.set_title("Stop search")
        self.find.set_subtitle("Searching for 30 seconds…")
        def found(mac, name, channel, port, macos):
            def choose():
                if self.link.get_active():
                    return
                if self.search:
                    self.search.stop()
                self.address.set_text(mac)
                if not macos and self.home.get_selected()+1 > channel:
                    self.port.set_value(port)
                self.remote.set_selected(channel-1)
                self.listen.set_active(macos)
                self.find.set_subtitle(GLib.markup_escape_text(f"{name} · {mac}"))
                for item in self.results:
                    self.hand.remove(item)
                self.results.clear()
            row = action(self.hand, GLib.markup_escape_text(name), choose)
            row.set_subtitle(f"{mac} · Channel {channel}")
            self.results.append(row)
        def finished(matches, available):
            self.search = None
            self.find.set_title("Find computers")
            self.find.set_subtitle("Choose a computer." if matches else
                "No matches. Check pairing and search on both computers." if available else
                "Check Bluetooth permissions or use manual setup.")
        self.search = Search(found, finished)
        self.search.start(self.home.get_selected()+1, int(self.port.get_value()))

    def sync_sidebar(self, *_):
        key = self.stack.get_visible_child_name()
        if key == "desk" and getattr(self,"refresh_timer",0):
            GLib.idle_add(self.refresh_once)
        if key == "link" and not self.no_sync:
            def lookup():
                value = get_local_bluetooth_mac()
                GLib.idle_add(self.local.set_subtitle, value or "Check Bluetooth settings.")
            threading.Thread(target=lookup, daemon=True).start()
        self.sidebar.select_row(self.pages[key])
        self.heading.set_title(self.stack.get_page(self.stack.get_visible_child()).get_title())

    def show_message(self, row, *_):
        if self.stack.get_visible_child_name() != "desk":
            self.toasts.add_toast(Adw.Toast(title=GLib.markup_escape_text(row.get_title())))

    def hide_tray(self, *_):
        if self.tray.registered:
            self.set_visible(False)
        else:
            self.info.set_title("Your desktop needs a StatusNotifier or AppIndicator extension.")

    def toggle_keys(self, row, *_):
        if self.wayland:
            return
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
        if self.closed or self.prompt or not self.rows[channel-1].get_activatable():
            return
        if self.confirm.get_active():
            self.present()
        self.ask(self.rows[channel-1], channel)

    def set_sharing(self, row, *_):
        enable = bool(row.get_active() and self.peer and self.peer.is_connected and not self.closed)
        if self.wayland:
            self.share = False
            if self.bridge:
                self.copy.set_subtitle(WAYLAND_SHARING)
                self.bridge.sharing(enable)
        else:
            self.share = enable

    def disconnect_peer(self):
        old, self.peer = self.peer, None
        self.copy.set_active(False)
        if old:
            old.stop()
        if self.tracker:
            self.tracker.stop()
            self.tracker = None

    def refresh_link(self, supported, here):
        mac = normalize_peer(self.address.get_text())
        other = self.remote.get_selected() + 1
        valid = not self.no_sync and supported and valid_peer(mac) and here != other
        self.link.set_sensitive(valid)
        if not valid:
            self.link.set_active(False)
        active = valid and self.link.get_active()
        if active and self.search:
            self.search.stop()
        for row in (self.find, *self.results, self.address, self.remote, self.home, self.port, self.host, self.listen):
            row.set_sensitive(not active)
        self.copy.set_sensitive(bool(active and self.peer and self.peer.is_connected))
        if not active:
            self.disconnect_peer()
            self.link.set_subtitle(f"Ready to connect · {mac}" if valid else
                "Choose a paired computer and two different channels. On Wayland, enable the GNOME extension.")
            return
        if self.peer:
            return
        peer = PairedLink(self.host.get_text(), mac, int(self.port.get_value()))
        self.peer = peer
        peer.listen_only = self.listen.get_active()
        if self.wayland:
            peer.movement = lambda: self.bridge.motion
            peer.observe = lambda: GLib.idle_add(self.bridge.observe, peer)
        else:
            tracker = ScreenEdgeDetector(monitor_configs={"0": {"enabled": False, "edges": {}}})
            tracker.start()
            self.tracker = tracker
            peer.movement = lambda: tracker.last_movement
        def received(edge, ratio, text):
            permission = self.bridge.permission if self.bridge else None
            GLib.idle_add(self.receive, peer, edge, ratio, text if self.share else None, permission)
        peer.on_switch_received = received
        def connected(ok):
            if self.peer is peer:
                self.copy.set_sensitive(ok)
                if not ok:
                    self.copy.set_active(False)
                role = "Listening" if peer.listen_only or here < other else "Connecting"
                self.link.set_subtitle("Connected" if ok else f"{role} on port {int(self.port.get_value())} · Check pairing and port on both computers.")
            return False
        peer.on_peer_status_changed = lambda ok: GLib.idle_add(connected, ok)
        connected(False)
        peer.begin(here, other)

    def receive(self, peer, edge, ratio, text, permission=None):
        if self.peer is not peer or self.closed or not peer.is_connected:
            return False
        side = entry(edge, ratio)
        if not side:
            return False
        if self.align.get_active() and side != "manual":
            self.parked = None
            if self.detector:
                self.detector.notify_switched_in(side)
            self.prepare_switch()
            if self.wayland:
                self.bridge.send(self.capture_layout({}), arrival=[side, ratio])
            else:
                display = get_monitor_for_point(self.monitors, *self.tracker.get_cursor_pos())
                if display:
                    CursorManager().position_cursor_at_entry(side, ratio, get_virtual_desktop_bounds([display]))
        if self.share and safe_text(text):
            if self.wayland:
                if permission == self.bridge.permission:
                    self.bridge.write_text(text)
            else:
                self.get_clipboard().set(text)
        return False

    def update_listener(self):
        backend = self.backend()
        available = type(backend) is Logitech
        self.follow.set_sensitive(available and not self.busy)
        follow = self.follow.get_active()
        thumb = next_channel(self.thumb.get_selected(), self.home.get_selected()+1)
        self.thumb.set_sensitive(available and not self.busy)
        self.thumb_group.set_description(
            "Choose a built-in Logitech connection instead of Solaar." if not available else
            "Include this computer’s channel in the cycle." if self.thumb.get_selected() and not thumb else
            "Click the gesture button to switch your mouse and keyboard together. Choose the same cycle on each computer. Other mouse software may still run its gesture.")
        wanted = (available and (follow or thumb) and not self.closed and not self.blocked
                  and not self.protect_settings and not self.get_application().get_application_id().endswith(".Test"))
        if self.listener:
            if (wanted and self.listener.backend is backend and self.listener.is_alive()
                    and self.listener.follow == follow and self.listener.thumb == thumb):
                return
            self.listener.stop.set()
            self.retiring, self.listener = self.listener, None
        if wanted:
            self.listener = Listener(backend, lambda *args: GLib.idle_add(self.physical, *args), self.retiring, follow, thumb)
            self.listener.start()

    def physical(self, listener, source, target, received):
        if target == -1:
            source, target = None, listener.thumb
        if (listener is self.listener and target in (1, 2, 3) and not self.busy and not self.closed and not self.prompt
                and target != self.home.get_selected()+1 and received >= self.quiet_until
                and time.monotonic()-received < 0.75):
            self.quiet_until = received+1.2
            self.run(lambda: listener.backend.send(target, source=source), listener.backend, physical=True)
        return False

    def switch(self, backend, channel, edge="manual", ratio=0.5):
        self.quiet_until = time.monotonic()+1.2
        peer = self.peer
        other = self.remote.get_selected() + 1
        sharing = self.share
        permission = self.bridge.permission if self.bridge else None
        position = self.align.get_active() and edge != "manual"
        def read():
            if sharing and self.share and self.peer is peer and peer.is_connected:
                if self.wayland:
                    if permission != self.bridge.permission:
                        return None
                    text = self.bridge.read_text()
                    if self.share and self.peer is peer and permission == self.bridge.permission:
                        return safe_text(text)
                else:
                    return safe_text(ClipboardManager.get_text())
        def sync():
            try:
                if self.peer is peer and peer.is_connected:
                    peer.confirm_switch(channel, edge if position else "manual", ratio if position else 0.5, read)
            except Exception:
                pass  # A disconnected peer cannot invalidate a successful local switch.
        def send():
            result = backend.send(channel)
            if ((position or sharing) and peer and self.peer is peer and channel == other
                    and getattr(backend, "all_sent", False)):
                threading.Thread(target=sync, daemon=True).start()
            return result
        self.run(send, backend)

    def backend(self):
        return self.backends[self.provider.get_selected()]

    def prepare_switch(self, detector=None):
        backend = self.backend()
        if (not self.closed and not self.busy and not self.prompt and self.enabled.get_active()
                and (detector is None or detector is self.detector) and type(backend) is Logitech):
            backend.prepare()
        return False

    def request_close(self, *_):
        if not self.quitting and self.tray.registered:
            self.hide_tray()
            return True
        self.close_desk()
        return False

    def quit_desk(self, *_):
        self.quitting = True
        self.close()

    def close_desk(self, *_):
        if self.closed:
            return
        if self.preview_timer and not self.closed:
            self.update()
        self.closed = True
        self.update_listener()
        if self.retiring:
            self.retiring.join(timeout=0.6)
        if self.refresh_timer:
            GLib.source_remove(self.refresh_timer)
            self.refresh_timer = 0
        if self.bridge:
            self.bridge.close()
        self.unwatch_displays()
        if self.search:
            self.search.stop()
        self.tray.close()
        self.shutdown_advanced()
        self.disconnect_peer()
        if self.shortcuts:
            self.shortcuts.close()
        if self.detector:
            self.detector.stop()

    def update(self, *_, preview=False):
        if self.closed or self.loading:
            return
        if self.detector:
            self.detector.stop()
            self.detector = None
        mode = self.provider.get_selected()
        self.update_listener()
        here = self.home.get_selected() + 1
        self.connections.set_subtitle("Automatic" if mode == 0 else self.provider.get_selected_item().get_string())
        self.provider.set_sensitive(not self.busy)
        for n, row in enumerate(self.rows, 1):
            if n == here:
                row.add_css_class("accent")
            else:
                row.remove_css_class("accent")
            self.indicators[n-1].set_from_icon_name("object-select-symbolic" if n == here else "go-next-symbolic")
            row.set_subtitle("This computer" if n == here else "Switch")
            row.set_activatable(n != here and not self.busy)
            row.set_sensitive(not self.busy)
        Adw.StyleManager.get_default().set_color_scheme(
            [Adw.ColorScheme.DEFAULT, Adw.ColorScheme.FORCE_LIGHT,
             Adw.ColorScheme.FORCE_DARK][self.theme.get_selected()])
        cfg = {c.get_title(): c.get_selected() for c in self.settings if c not in self.edges}
        cfg.update({k:c.get_selected() for k,c in zip(EDGES,self.edges)})
        cfg["Connection"] = mode+3 if mode>=3 else mode
        layouts = self.capture_layout(cfg)
        cfg.update({f"name{i}": entry.get_text()[:32] for i, entry in enumerate(self.names)})
        cfg.update(follow=self.follow.get_active(), keys=self.keys.get_active(), confirm=self.confirm.get_active())
        self.scan.set_sensitive(not self.busy)
        cfg["peer"] = normalize_peer(self.address.get_text())
        cfg["listen"] = self.listen.get_active()
        try:
            if not self.protect_settings:
                save_settings(cfg)
        except OSError:
            self.info.set_title("Couldn’t save your layout.")
        targets = [ch for m in layouts.values() if m["enabled"] for ch in m["edges"].values()]
        x11 = not os.getenv("WAYLAND_DISPLAY") and bool(os.getenv("DISPLAY"))
        supported = x11 or bool(self.bridge and self.bridge.ready)
        self.refresh_link(supported, here)
        self.keys.set_sensitive(supported)
        self.keys.set_subtitle("Ctrl + Alt + 1, 2 or 3" if supported else "Enable the Lunifier GNOME extension for shortcuts.")
        self.draw_area()
        self.preview.set_sensitive(supported and (self.sample_display() is not None or any(ch != here for ch in targets)))
        allowed = any(ch != here for ch in targets) and supported
        self.clear_conflicts.set_visible(here in targets)
        if here in targets:
            layouts = {mid:dict(m,edges={e:c for e,c in m["edges"].items() if c!=here})
                       for mid,m in layouts.items()}
        self.validate_first()
        self.setup.set_visible(not self.protect_settings and not any(m["edges"] for m in self.maps.values())
                               and bool(self.monitors) and self.use_display.get_active())
        self.setup.set_subtitle(self.display.get_selected_item().get_string() if len(self.monitors)>1 and self.display.get_selected_item() else "")
        self.enabled.set_sensitive(allowed)
        self.repeat.set_sensitive(allowed and not self.busy)
        if not self.enabled.get_active():
            self.parked = None
        self.enabled.set_subtitle("Edges pointing here are ignored. Other assignments still work." if supported and here in targets else
                                  ("Switch when the pointer reaches an assigned edge." if allowed else "Assign an edge to another channel to get started.") if supported
                                  else "Enable Lunifier version 17 in GNOME Extensions, then reopen this page. Manual switching works without it.")
        if not allowed:
            self.enabled.set_active(False)
        elif x11 and self.enabled.get_active() and not self.busy and not self.prompt:
            detector = ScreenEdgeDetector(active_edges=[], trigger_edge="",
                hold_delay_ms=int(self.delay.get_value()), cooldown_ms=int(self.cooldown.get_value()),
                active_zone_pct=int(self.span.get_value()), knock_enabled=self.knock.get_active(),
                knock_timeout_ms=int(self.timeout.get_value()), monitor_configs=layouts,
                on_trigger_callback=lambda edge, x, y, ratio, mid, *_: GLib.idle_add(self.trigger, detector, layouts.get(str(mid), {}).get("edges", {}).get(edge), edge, ratio, x, y))
            detector.modifier = self.modifier.get_selected()
            detector.prepare_switch = lambda: GLib.idle_add(self.prepare_switch, detector)
            if self.parked:
                detector.notify_switched_out(*self.parked)
            self.detector = detector
            detector.start()
        if self.bridge and self.bridge.ready:
            self.bridge.send(layouts, preview=preview)
        elif preview and self.preview.get_sensitive():
            self.preview_edges()
        active = self.enabled.get_active()
        self.heading.set_subtitle(("Paused" if self.busy or self.prompt else "Active") if active else "Edge switching off")
        self.tray.refresh(self.labels, here, active, allowed and not self.busy)
        for edge in self.edges:
            edge.set_tooltip_text(self.labels[edge.get_selected()-1] if edge.get_selected() in (1,2,3) else "Off")

    def trigger(self, detector, channel, edge="manual", ratio=0.5, x=0, y=0):
        if detector is self.detector and channel and self.rows[channel-1].get_activatable():
            if self.repeat.get_active():
                self.parked = (edge, x, y)
            self.switch(self.backend(), channel, edge, ratio)
        return False

    def ask(self, row, channel):
        if self.prompt or not row.get_activatable() or self.closed:
            return
        if not self.confirm.get_active():
            self.switch(self.backend(), channel)
            return
        self.prompt = True
        self.update()
        dialog = Adw.AlertDialog(heading=f"Switch to {self.labels[channel-1]}?", heading_use_markup=False,
                                 body="Use the physical channel button to return if needed.")
        dialog.add_response("cancel", "Cancel")
        dialog.add_response("send", "Switch")
        dialog.set_close_response("cancel")
        dialog.set_response_appearance("send", Adw.ResponseAppearance.SUGGESTED)
        backend = self.backend()
        def answer(_, response):
            self.prompt = False
            if response == "send" and row.get_activatable() and backend is self.backend() and not self.closed:
                self.switch(backend, channel)
            else:
                self.update()
        dialog.connect("response", answer)
        dialog.present(self)

    def run(self, action, repeat_backend=None, physical=False):
        if self.busy or self.closed:
            return
        if repeat_backend and not physical and not self.repeat.get_active():
            self.enabled.set_active(False)
        self.keep_result = repeat_backend is not None
        self.refresh_generation += 1
        self.busy = True
        def worker():
            sent = repeat_backend is None
            try:
                result = action()
                sent = repeat_backend is None or bool(getattr(repeat_backend, "all_sent", False))
            except Exception as exc:
                result = f"Couldn’t complete the request. {exc}"
            GLib.idle_add(self.finish, result, sent)
        threading.Thread(target=worker, daemon=True).start()
        self.update()
        self.info.set_title("Working…")

    def finish(self, message, sent=False):
        self.busy = False
        if not self.closed:
            # A sleeping receiver slot must not override the user's rearm preference.
            lines = message.splitlines()
            if lines and all(" · " in line for line in lines):
                self.show_devices(lines)
                self.info.set_title("No devices responded. See Diagnostics." if not self.device_rows else
                                    "Some devices didn’t respond. See Diagnostics." if self.keep_result and len(self.device_rows)<len(lines) else
                                    "Switch requested" if lines[0].endswith("Sent") else "Ready")
            else:
                self.show_devices([])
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
