"""Local GNOME Shell bridge. No pointer polling or synthesized input in GTK."""
import json
from gi.repository import Gio, GLib
from .monitors import MonitorInfo

SHELL = "org.gnome.Shell"
PATH = "/io/github/silviuk/Lunifier/Edges"
IFACE = "io.github.silviuk.Lunifier.Preview.Edges"


def logical_monitors(display):
    result = []
    for i, output in enumerate(display.get_monitors()):
        r = output.get_geometry()
        result.append(MonitorInfo(id=str(i), name=output.get_connector() or f"Display {i+1}",
            left=r.x, top=r.y, right=r.x+r.width, bottom=r.y+r.height))
    return result or [MonitorInfo(id="0")]


class ShellBridge:
    def __init__(self, window):
        self.window = window
        self.serial = 0
        self.ready = False
        # Only the initial Shell handshake may apply launch preferences.
        self.resume_until = GLib.get_monotonic_time() + 10_000_000 if window.resume.get_active() else 0
        self.motion = 0
        self.permission = 0
        self.bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        self.token = self.bus.signal_subscribe(SHELL, IFACE, "Event", PATH, None,
            Gio.DBusSignalFlags.NONE, self.event)
        self.retry = 0
        self.watch = Gio.bus_watch_name_on_connection(self.bus, IFACE, Gio.BusNameWatcherFlags.NONE,
            self.appeared, self.vanished)

    def appeared(self, *_):
        if self.retry:
            GLib.source_remove(self.retry)
            self.retry = 0
        if not self.window.closed:
            self.send({})
        return False

    def retry_connection(self):
        self.retry = 0
        return self.appeared()

    def vanished(self, *_):
        self.serial += 1
        if self.ready and not self.window.closed:
            self.ready = False
            self.window.link.set_active(False)
            self.window.enabled.set_active(False)
            self.window.update()

    def sharing(self, enable):
        w = self.window
        self.permission += 1
        request, peer = self.permission, w.peer
        w.share = False
        if not self.ready:
            return

        def answered(bus, result):
            try:
                allowed, = bus.call_finish(result).unpack()
            except GLib.Error:
                allowed = None
            if (not enable or request != self.permission or w.closed or
                    peer is not w.peer or not w.copy.get_active()):
                return
            if allowed and self.ready and peer and peer.is_connected:
                w.share = True
            else:
                w.copy.set_active(False)
                if allowed is None:
                    w.copy.set_subtitle("Update the Lunifier extension, then sign out and back in.")

        self.bus.call(SHELL, PATH, IFACE, "Sharing", GLib.Variant("(b)", (enable,)),
                      GLib.VariantType.new("(b)"), Gio.DBusCallFlags.NO_AUTO_START, 30000,
                      None, answered)

    def read_text(self):
        # Called only by the Bluetooth reader thread after a matching READY.
        try:
            result = self.bus.call_sync(SHELL, PATH, IFACE, "ReadText", None,
                GLib.VariantType.new("(s)"), Gio.DBusCallFlags.NO_AUTO_START, 600, None)
            return result.unpack()[0]
        except GLib.Error:
            return None

    def write_text(self, text):
        def written(bus, result):
            try:
                ok, = bus.call_finish(result).unpack()
            except GLib.Error:
                ok = False
            if not ok and self.window.share and not self.window.closed:
                self.window.info.set_title("GNOME couldn’t update the clipboard.")

        self.bus.call(SHELL, PATH, IFACE, "WriteText", GLib.Variant("(s)", (text,)),
                      GLib.VariantType.new("(b)"), Gio.DBusCallFlags.NO_AUTO_START, 600,
                      None, written)

    def observe(self, peer):
        if not self.window.closed and peer is self.window.peer and self.ready:
            self.send(self.window.capture_layout({}), observe=True)
        return False

    def send(self, layouts, preview=False, observe=False, arrival=None):
        w = self.window
        self.serial = (self.serial + 1) % (2**32)
        active = w.enabled.get_active() and not (w.closed or w.busy or w.prompt)
        outputs = []
        if active or preview:
            for m in w.monitors:
                data = layouts.get(m.id, {})
                if data.get("enabled") and data.get("edges"):
                    sides = [side for side,ch in data["edges"].items() if ch != w.home.get_selected()+1]
                    if sides:
                        outputs.append(dict(id=m.id, x=m.left, y=m.top, w=m.width, h=m.height, sides=sides))
        highlights = outputs if preview else []
        sample = w.sample_display() if preview else None
        if sample is not None:
            # Only the preview may include unassigned sides, never the gesture detector.
            highlights = [dict(id=sample.id, x=sample.left, y=sample.top, w=sample.width, h=sample.height,
                               sides=["left","right","top","bottom"])]
        payload = dict(sync=w.peer is not None and not w.closed, observe=observe, arrival=arrival,
                       outputs=outputs if active else [], preview=highlights, keys=w.keys.get_active() and not w.closed,
                       modifier=w.modifier.get_selected(), span=w.span.get_value(), delay=w.delay.get_value(), cooldown=w.cooldown.get_value(),
                       twice=w.knock.get_active(), interval=w.timeout.get_value(), serial=self.serial)
        if highlights:
            found, color = w.diagram.get_style_context().lookup_color("accent_bg_color")
            if found:
                payload["accent"] = "#%02x%02x%02x" % tuple(round(max(0,min(1,c))*255)
                                                            for c in (color.red,color.green,color.blue))
        self.bus.call(SHELL, PATH, IFACE, "Configure17", GLib.Variant("(s)", (json.dumps(payload),)),
                      GLib.VariantType.new("(b)"), Gio.DBusCallFlags.NO_AUTO_START, 1800,
                      None, self.reply, self.serial)

    def reply(self, bus, result, serial):
        w = self.window
        try:
            keys_ok, = bus.call_finish(result).unpack()
            available = True
        except GLib.Error:
            available, keys_ok = False, False
        if w.closed or serial != self.serial:
            return
        if not available and not self.retry:
            self.retry = GLib.timeout_add_seconds(5, self.retry_connection)
        if available and not keys_ok and w.keys.get_active():
            w.keys.set_active(False)
            w.info.set_title("A desktop shortcut is already taken.")
        if available != self.ready:
            self.ready = available
            if not available:
                w.link.set_active(False)
                w.enabled.set_active(False)
            w.update()
            if available:
                deadline, self.resume_until = self.resume_until, 0
                if GLib.get_monotonic_time() < deadline:
                    w.resume_edges()

    def event(self, bus, sender, path, interface, signal, params):
        w = self.window
        mid, edge, ratio, serial = params.unpack()
        if w.closed or not self.ready or serial != self.serial:
            return
        if edge == "motion" and w.peer is not None:
            self.motion += 1
        elif edge == "changed":
            w.queue_refresh()
        elif edge == "prepare":
            w.prepare_switch()
        elif edge == "key" and w.keys.get_active() and ratio in (1, 2, 3):
            w.shortcut(int(ratio))
        elif w.enabled.get_active() and not w.busy and not w.prompt and 0 <= ratio <= 1:
            config = w.maps.get(mid, {})
            channel = config.get("edges", {}).get(edge)
            if config.get("enabled") and channel in (1,2,3) and w.rows[channel-1].get_activatable():
                w.switch(w.backend(), channel, edge, ratio)

    def close(self):
        Gio.bus_unwatch_name(self.watch)
        if self.retry:
            GLib.source_remove(self.retry)
        self.bus.signal_unsubscribe(self.token)
        self.send({})
