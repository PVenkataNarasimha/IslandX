// Tells IslandX which app is in front: Wayland lets no ordinary app see that, only the shell.
// It answers on the session bus, under GNOME Shell's own name, at /io/github/IslandX/FrontApp:
// Get() gives the app's id ("firefox_firefox.desktop"), its name ("Firefox") and the window's title,
// and Changed sends the same whenever another window comes to the front or its title changes.
// The title stays empty unless a program asked for titles with WatchTitles(true) (IslandX does, to tell
// distracting websites apart), and only until that program goes: titles can say private things.
// The desktop (and no window at all) is "nothing in front": three empty strings. A panel or dock that takes
// the keyboard, IslandX's own island among them, changes nothing: the app behind is still in front.
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

const Path = '/io/github/IslandX/FrontApp';
const Counted = [Meta.WindowType.NORMAL, Meta.WindowType.DIALOG, Meta.WindowType.MODAL_DIALOG, Meta.WindowType.UTILITY];
const Nothing = ['', '', ''];
const Interface = `<node>
  <interface name="io.github.IslandX.FrontApp">
    <method name="Get">
      <arg type="s" direction="out" name="id"/>
      <arg type="s" direction="out" name="name"/>
      <arg type="s" direction="out" name="title"/>
    </method>
    <method name="WatchTitles">
      <arg type="b" direction="in" name="on"/>
    </method>
    <signal name="Changed">
      <arg type="s" name="id"/>
      <arg type="s" name="name"/>
      <arg type="s" name="title"/>
    </signal>
  </interface>
</node>`;

export default class FrontAppExtension extends Extension {
    enable() {
        this._object = Gio.DBusExportedObject.wrapJSObject(Interface, this);
        this._object.export(Gio.DBus.session, Path);
        this._focusId = global.display.connect('notify::focus-window', () => this._follow());
        this._follow();
    }

    disable() {
        global.display.disconnect(this._focusId);
        this._forgetCaller();
        this._titles = false;
        this._unfollow();
        this._object.unexport();
        this._object = null;
        this._last = null;
    }

    Get() {
        return this._last ?? Nothing;
    }

    WatchTitlesAsync([on], invocation) {
        this._forgetCaller();
        this._titles = on;
        if (on) {
            this._callerId = Gio.bus_watch_name_on_connection(Gio.DBus.session, invocation.get_sender(),
                Gio.BusNameWatcherFlags.NONE, null, () => {
                    this._forgetCaller();
                    this._titles = false;
                    this._tell();
                });
        }
        this._tell();
        invocation.return_value(null);
    }

    _forgetCaller() {
        if (this._callerId)
            Gio.bus_unwatch_name(this._callerId);
        this._callerId = 0;
    }

    // Titles change without another window coming to the front: a browser's tab, for example.
    _follow() {
        const w = global.display.focus_window;
        if (w && !Counted.includes(w.get_window_type()))
            return;
        this._unfollow();
        this._window = w;
        if (w)
            this._titleId = w.connect('notify::title', () => this._tell());
        this._tell();
    }

    _unfollow() {
        if (this._window && this._titleId)
            this._window.disconnect(this._titleId);
        this._window = null;
        this._titleId = 0;
    }

    _describe(w) {
        if (!w || w.skip_taskbar)
            return Nothing; // No window, or the desktop's icons.
        const app = Shell.WindowTracker.get_default().get_window_app(w);
        const known = app && !app.is_window_backed();
        const id = known ? app.get_id() : w.get_gtk_application_id() ?? w.get_wm_class() ?? '';
        const name = known ? app.get_name() : w.get_wm_class() ?? '';
        return [id ?? '', name ?? '', this._titles ? w.get_title() ?? '' : ''];
    }

    _tell() {
        this._last = this._describe(this._window);
        this._object?.emit_signal('Changed', new GLib.Variant('(sss)', this._last));
    }
}
