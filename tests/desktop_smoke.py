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
w.provider.set_selected(3)
assert not any(row.get_sensitive() for row in w.rows)
w.provider.set_selected(4)
w.ip.set_text("8.8.8.8")
assert not any(row.get_sensitive() for row in w.rows)
w.ip.set_text("10.0.1.1")
assert w.rows[0].get_sensitive()
w.close()
print("GNOME theme, state and provider checks passed")
