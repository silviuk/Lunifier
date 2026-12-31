import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Clutter from 'gi://Clutter';
import St from 'gi://St';
import Shell from 'gi://Shell';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as ModalDialog from 'resource:///org/gnome/shell/ui/modalDialog.js';
import * as Dialog from 'resource:///org/gnome/shell/ui/dialog.js';
import {Gate} from './gate.js';

const app = 'io.github.silviuk.Lunifier.Preview';
const path = '/io/github/silviuk/Lunifier/Edges';
const iface = app + '.Edges';
const xml = '<node><interface name="' + iface + '">' +
    '<method name="Configure17"><arg type="s" direction="in"/><arg type="b" direction="out"/></method>' +
    '<method name="Sharing"><arg type="b" direction="in"/><arg type="b" direction="out"/></method>' +
    '<method name="ReadText"><arg type="s" direction="out"/></method>' +
    '<method name="WriteText"><arg type="s" direction="in"/><arg type="b" direction="out"/></method>' +
    '<signal name="Event"><arg type="s"/><arg type="s"/><arg type="d"/><arg type="u"/></signal>' +
    '</interface></node>';

export default class Lunifier extends Extension {
    enable() {
        this._keys = new Map();
        this._gate = new Gate();
        this._dbus = Gio.DBusExportedObject.wrapJSObject(xml, this);
        this._dbus.export(Gio.DBus.session, path);
        this._watch = Gio.bus_watch_name_on_connection(Gio.DBus.session, app, Gio.BusNameWatcherFlags.NONE,
            (_bus, _name, owner) => { this._owner = owner; },
            () => { this._owner = null; this._stop(); });
        this._name = Gio.bus_own_name_on_connection(Gio.DBus.session, iface, Gio.BusNameOwnerFlags.NONE, null, null);
        this._accelerator = global.display.connect('accelerator-activated', (_d, id) => {
            if (this._keys.has(id)) this._event('', 'key', this._keys.get(id));
        });
        this._changed = Main.layoutManager.connect('monitors-changed', () => {
            this._event('', 'changed', 0);
            this._stop();
        });
    }

    Configure17Async([raw], invocation) {
        if (!this._owner || invocation.get_sender() !== this._owner || raw.length > 32768) {
            invocation.return_dbus_error(iface + '.Denied', 'Lunifier only');
            return;
        }
        try {
            const c = JSON.parse(raw);
            const monitors = Main.layoutManager.monitors;
            if (c.outputs.some(r => !monitors.some(m => m.x === r.x && m.y === r.y &&
                m.width === r.w && m.height === r.h))) throw Error('Display changed');
            if (!this._config || !this._config.outputs.length || !c.outputs.length) {
                this._gate.leave();
                this._gate.first = null;
            }
            if (!c.sync) {
                this._stopMotion();
                this._revoke();
            }
            if (c.sync && c.observe) this._observe();
            if (c.sync && c.arrival) this._arrive(c.arrival);
            if (c.preview.length) this._preview(c);
            this._config = c;
            if (!c.keys) this._releaseKeys();
            if (c.keys && !this._keys.size) {
                for (let i=1; i<=3; i++) {
                    const id = global.display.grab_accelerator('<Control><Alt>' + i, Meta.KeyBindingFlags.NONE);
                    if (!id) { this._releaseKeys(); break; }
                    this._keys.set(id, i);
                    Main.wm.allowKeybinding(Meta.external_binding_name_for_action(id), Shell.ActionMode.NORMAL);
                }
            }
            if (!c.outputs.length) this._removeTimer();
            if (c.outputs.length && !this._timer) {
                this._timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 25, () => {
                    if (Main.actionMode !== Shell.ActionMode.NORMAL) {
                        this._gate.leave();
                        return GLib.SOURCE_CONTINUE;
                    }
                    const [x,y,state] = global.get_pointer();
                    const hit = this._gate.sample(this._config, x,y,GLib.get_monotonic_time()/1000,
                        () => this._event('', 'prepare', 0), state);
                    if (hit) this._event(...hit);
                    return GLib.SOURCE_CONTINUE;
                });
            }
            invocation.return_value(new GLib.Variant('(b)', [!c.keys || this._keys.size === 3]));
        } catch (error) {
            this._stop();
            invocation.return_dbus_error(iface + '.Invalid', String(error));
        }
    }

    _revoke() {
        this._grant = null;
        this._answer?.(false);
        this._reading?.cancel();
    }

    _paired(invocation) {
        return this._config?.sync && this._owner && invocation.get_sender() === this._owner &&
            !Main.sessionMode.isLocked;
    }

    SharingAsync([allow], invocation) {
        const reply = ok => invocation.return_value(new GLib.Variant('(b)', [ok]));
        if (!this._owner || invocation.get_sender() !== this._owner)
            return reply(false);
        this._revoke();
        if (!allow || !this._paired(invocation) || Main.actionMode !== Shell.ActionMode.NORMAL)
            return reply(false);

        // A well-known session bus name alone is not consent to clipboard access.
        const dialog = new ModalDialog.ModalDialog();
        dialog.contentLayout.add_child(new Dialog.MessageDialogContent({
            title: 'Share clipboard text with Lunifier?',
            description: 'Lunifier can read and replace clipboard text during this Bluetooth session. Text can include passwords. Only allow this if you just enabled sharing.',
        }));
        let timer = 0;
        const answer = ok => {
            if (this._answer !== answer) return;
            this._answer = null;
            if (timer) GLib.Source.remove(timer);
            if (ok && this._paired(invocation)) this._grant = {};
            reply(Boolean(this._grant));
            dialog.close();
        };
        this._answer = answer;
        dialog.setButtons([
            {label: 'Cancel', action: () => answer(false), key: Clutter.KEY_Escape},
            {label: 'Allow', action: () => answer(true)},
        ]);
        if (!dialog.open()) {
            answer(false);
            dialog.destroy();
            return;
        }
        timer = GLib.timeout_add_seconds(GLib.PRIORITY_DEFAULT, 25, () => {
            timer = 0;
            answer(false);
            return GLib.SOURCE_REMOVE;
        });
    }

    _allowed(invocation) {
        return this._grant && this._paired(invocation) && Main.actionMode === Shell.ActionMode.NORMAL;
    }

    WriteTextAsync([text], invocation) {
        const valid = Boolean(this._allowed(invocation) && text.length && text.length <= 4096);
        if (valid) St.Clipboard.get_default().set_text(St.ClipboardType.CLIPBOARD, text);
        invocation.return_value(new GLib.Variant('(b)', [valid]));
    }

    ReadTextAsync(_args, invocation) {
        const reply = text => invocation.return_value(new GLib.Variant('(s)', [text]));
        if (!this._allowed(invocation) || this._reading) return reply('');
        const selection = global.display.get_selection();
        const kind = Meta.SelectionType.SELECTION_CLIPBOARD;
        const formats = selection.get_mimetypes(kind) ?? [];
        if (formats.some(f => /password|x-kde-passwordmanagerhint|sensitive|concealed/i.test(f)))
            return reply('');
        const mime = ['text/plain;charset=utf-8', 'UTF8_STRING', 'text/plain']
            .find(f => formats.includes(f));
        if (!mime) return reply('');

        const grant = this._grant;
        const stream = Gio.MemoryOutputStream.new_resizable();
        const cancel = new Gio.Cancellable();
        this._reading = cancel;
        let timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 450, () => {
            timer = 0;
            cancel.cancel();
            return GLib.SOURCE_REMOVE;
        });
        // At most three UTF-8 bytes per UTF-16 code unit, plus one to detect overflow.
        selection.transfer_async(kind, mime, 12289, stream, cancel, (source, result) => {
            if (timer) GLib.Source.remove(timer);
            this._reading = null;
            let text = '';
            try {
                if (source.transfer_finish(result) && !cancel.is_cancelled() &&
                    grant === this._grant && this._allowed(invocation) && stream.get_data_size() <= 12288) {
                    stream.close(null);
                    text = new TextDecoder('utf-8', {fatal: true}).decode(stream.steal_as_bytes().get_data());
                }
            } catch { /* Missing owner, invalid text or cancelled transfer. */ }
            reply(text.length <= 4096 && !text.includes(String.fromCharCode(0)) ? text : '');
        });
    }

    _event(id, side, ratio) {
        if (!this._owner || !this._config || Main.sessionMode.isLocked) return;
        Gio.DBus.session.emit_signal(this._owner, path, iface, 'Event',
            new GLib.Variant('(ssdu)', [id,side,ratio,this._config.serial]));
    }

    _stopMotion() {
        if (this._motion) GLib.Source.remove(this._motion);
        this._motion = 0;
    }

    _observe() {
        this._stopMotion();
        const [x,y] = global.get_pointer();
        const end = GLib.get_monotonic_time() + 1900000;
        this._motion = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 25, () => {
            const [a,b] = global.get_pointer();
            if (Main.actionMode !== Shell.ActionMode.NORMAL || GLib.get_monotonic_time() >= end) {
                this._motion = 0;
                return GLib.SOURCE_REMOVE;
            }
            if (a === x && b === y) return GLib.SOURCE_CONTINUE;
            this._motion = 0;
            this._event('', 'motion', 0);
            return GLib.SOURCE_REMOVE;
        });
    }

    _arrive([side, ratio]) {
        if (Main.actionMode !== Shell.ActionMode.NORMAL || !(ratio >= 0 && ratio <= 1)) return;
        const m = Main.layoutManager.currentMonitor;
        if (!m) return;
        const x = side === 'left' ? 12 : side === 'right' ? m.width-13 : 12+ratio*(m.width-25);
        const y = side === 'top' ? 12 : side === 'bottom' ? m.height-13 : 12+ratio*(m.height-25);
        this._gate = new Gate();
        this._gate.until = GLib.get_monotonic_time()/1000 + 600;
        (Clutter.get_default_backend?.() ?? global.backend).get_default_seat().warp_pointer(
            Math.round(m.x+x), Math.round(m.y+y));
    }

    _clearBars() {
        if (this._hide) GLib.Source.remove(this._hide);
        this._hide = 0;
        for (const bar of this._bars ?? []) bar.destroy();
        this._bars = [];
    }

    _preview(config) {
        const accent = /^#[0-9a-f]{6}$/i.test(config.accent) ? config.accent : '#3584e4';
        this._clearBars();
        for (const m of config.preview) {
            for (const side of m.sides) {
                const vertical = side === 'left' || side === 'right';
                const width = vertical ? 5 : Math.round(m.w*config.span/100);
                const height = vertical ? Math.round(m.h*config.span/100) : 5;
                const x = m.x + (vertical ? (side === 'left' ? 0 : m.w-width) : (m.w-width)/2);
                const y = m.y + (!vertical ? (side === 'top' ? 0 : m.h-height) : (m.h-height)/2);
                const bar = new St.Widget({x,y,width,height,reactive:false,
                    style:'background-color: ' + accent + '; border-radius: 2px;'});
                this._bars.push(bar);
                Main.uiGroup.add_child(bar);
            }
        }
        this._hide = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 1500, () => {
            this._hide = 0;
            this._clearBars();
            return GLib.SOURCE_REMOVE;
        });
    }

    _releaseKeys() {
        for (const id of this._keys.keys()) global.display.ungrab_accelerator(id);
        this._keys.clear();
    }

    _removeTimer() {
        if (this._timer) GLib.Source.remove(this._timer);
        this._timer = 0;
    }

    _stop() {
        this._revoke();
        this._clearBars();
        this._stopMotion();
        this._removeTimer();
        this._releaseKeys();
        this._gate = new Gate();
        this._config = null;
    }

    disable() {
        Gio.bus_unown_name(this._name);
        Gio.bus_unwatch_name(this._watch);
        global.display.disconnect(this._accelerator);
        Main.layoutManager.disconnect(this._changed);
        this._stop();
        this._dbus.unexport();
        this._dbus = null;
        this._owner = null;
    }
}
