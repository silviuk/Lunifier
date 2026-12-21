"""X11 passive grabs for three shortcuts. No keyboard stream or input logging."""
from gi.repository import GLib


class Shortcuts:
    def __init__(self, callback):
        from Xlib import X, XK, display, error
        self.display = display.Display()
        self.root = self.display.screen().root
        self.source = None
        self.callback = callback
        self.codes = {}
        failures = []
        try:
            for n in (1,2,3):
                code = self.display.keysym_to_keycode(XK.string_to_keysym(str(n)))
                if not code:
                    raise RuntimeError("Unavailable key")
                self.codes[code] = n
                for extra in (0, X.LockMask, X.Mod2Mask, X.Mod2Mask | X.LockMask):
                    self.root.grab_key(code, X.ControlMask | X.Mod1Mask | extra, False,
                                       X.GrabModeAsync, X.GrabModeAsync,
                                       onerror=lambda *args: failures.append(True) or True)
            self.display.sync()
            if failures:
                raise RuntimeError("Shortcut in use")
            self.source = GLib.timeout_add(60, self.poll)
        except Exception:
            self.close()
            raise

    def poll(self):
        from Xlib import X
        while self.display.pending_events():
            event = self.display.next_event()
            if event.type == X.KeyPress and event.detail in self.codes:
                self.callback(self.codes[event.detail])
        return True

    def close(self):
        if self.source:
            GLib.source_remove(self.source)
            self.source = None
        self.display.close()
