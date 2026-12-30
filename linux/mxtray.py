#!/usr/bin/env python3
"""MXTray for Ubuntu — Lightweight HID++ 2.0 CLI + GNOME Tray Utility."""

from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent
CONFIG_PATH = ROOT / "config.json"
STATE_PATH = Path.home() / ".config" / "mxtray-state.json"

sys.path.insert(0, str(ROOT))
from hidpp import HidppClient, WAVEFORMS  # noqa: E402


def load_config() -> dict:
    if CONFIG_PATH.exists():
        return json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    return {
        "gaming_dpi": 1600,
        "work_dpi": 1000,
        "dpi_steps": [800, 1000, 1600, 2400, 3200],
        "work_smartshift_threshold": 32,
        "auto_switch_fn_keys": True,
        "haptic_enabled": True,
        "haptic_level": 60,
        "low_battery_alert": True,
    }


def load_mode() -> str:
    if STATE_PATH.exists():
        try:
            return json.loads(STATE_PATH.read_text()).get("mode", "work")
        except Exception:
            pass
    return "work"


def save_mode(mode: str) -> None:
    STATE_PATH.parent.mkdir(parents=True, exist_ok=True)
    STATE_PATH.write_text(json.dumps({"mode": mode}))


def notify(title: str, body: str) -> None:
    try:
        subprocess.run(["notify-send", title, body], check=False)
    except Exception:
        pass


def apply_mode(client: HidppClient, cfg: dict, mode: str) -> str:
    if mode == "gaming":
        client.set_dpi(cfg["gaming_dpi"])
        client.set_smartshift(1, 0)  # Ratchet locked
        if cfg.get("auto_switch_fn_keys", True):
            client.set_fn_inversion(True)
        if cfg.get("haptic_enabled", True):
            client.play_waveform("sharp_collision")
        save_mode("gaming")
        msg = f"Gaming Mode ({cfg['gaming_dpi']} DPI, Ratchet, F1-F12)"
    else:
        client.set_dpi(cfg["work_dpi"])
        client.set_smartshift(2, cfg.get("work_smartshift_threshold", 32))  # Auto
        if cfg.get("auto_switch_fn_keys", True):
            client.set_fn_inversion(False)
        if cfg.get("haptic_enabled", True):
            client.play_waveform("happy_alert")
        save_mode("work")
        msg = f"Workstation Mode ({cfg['work_dpi']} DPI, SmartShift Auto, Media Keys)"
    notify("MXTray", msg)
    return msg


def run_tray() -> None:
    import fcntl
    lock_path = f"/run/user/{os.getuid()}/mxtray.lock"
    global _TRAY_LOCK_FH
    _TRAY_LOCK_FH = open(lock_path, "w")
    try:
        fcntl.flock(_TRAY_LOCK_FH, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        return
    import gi
    gi.require_version("Gtk", "3.0")
    gi.require_version("AyatanaAppIndicator3", "0.1")
    from gi.repository import AyatanaAppIndicator3 as AppIndicator3, GLib, Gtk

    cfg = load_config()
    client = HidppClient()
    client.discover()

    ind = AppIndicator3.Indicator.new(
        "mxtray",
        "input-mouse-symbolic",
        AppIndicator3.IndicatorCategory.HARDWARE,
    )
    ind.set_status(AppIndicator3.IndicatorStatus.ACTIVE)

    menu = Gtk.Menu()

    def rebuild_menu(*_):
        for child in menu.get_children():
            menu.remove(child)
        st = client.status_dict()
        mode = load_mode()
        hdr = Gtk.MenuItem(label=f"MXTray — Mode: {mode.title()}")
        hdr.set_sensitive(False)
        menu.append(hdr)

        m = st["mouse"]
        if m:
            mi = Gtk.MenuItem(label=f"Mouse: {m['name']}  ({m['battery_pct']}% | {m['dpi']} DPI)")
        else:
            mi = Gtk.MenuItem(label="Mouse: Not detected")
        mi.set_sensitive(False)
        menu.append(mi)

        k = st["keyboard"]
        if k:
            ki = Gtk.MenuItem(label=f"Keys: {k['name']}  ({k['battery_pct']}%)")
        else:
            ki = Gtk.MenuItem(label="Keys: Not detected")
        ki.set_sensitive(False)
        menu.append(ki)

        menu.append(Gtk.SeparatorMenuItem())

        tog = Gtk.MenuItem(label="Toggle Gaming / Workstation Mode")
        tog.connect("activate", lambda *_: (apply_mode(client, cfg, "work" if load_mode() == "gaming" else "gaming"), rebuild_menu()))
        menu.append(tog)

        dpi_item = Gtk.MenuItem(label="DPI")
        dpi_menu = Gtk.Menu()
        for step in cfg.get("dpi_steps", [800, 1000, 1600, 2400, 3200]):
            it = Gtk.MenuItem(label=f"{step} DPI")
            it.connect("activate", lambda _, v=step: (client.set_dpi(v), client.play_waveform("subtle_collision"), rebuild_menu()))
            dpi_menu.append(it)
        dpi_item.set_submenu(dpi_menu)
        menu.append(dpi_item)

        fn_item = Gtk.MenuItem(label="MX Keys Fn Row")
        fn_menu = Gtk.Menu()
        f1 = Gtk.MenuItem(label="Standard F1-F12")
        f1.connect("activate", lambda *_: (client.set_fn_inversion(True), rebuild_menu()))
        f2 = Gtk.MenuItem(label="Media / Special Keys")
        f2.connect("activate", lambda *_: (client.set_fn_inversion(False), rebuild_menu()))
        fn_menu.append(f1)
        fn_menu.append(f2)
        fn_item.set_submenu(fn_menu)
        menu.append(fn_item)

        bl_item = Gtk.MenuItem(label="Backlight")
        bl_menu = Gtk.Menu()
        b_on = Gtk.MenuItem(label="On")
        b_on.connect("activate", lambda *_: client.set_backlight(True))
        b_off = Gtk.MenuItem(label="Off")
        b_off.connect("activate", lambda *_: client.set_backlight(False))
        bl_menu.append(b_on)
        bl_menu.append(b_off)
        bl_item.set_submenu(bl_menu)
        menu.append(bl_item)

        wf_item = Gtk.MenuItem(label="Test Haptics")
        wf_menu = Gtk.Menu()
        for _, key, disp in WAVEFORMS:
            w = Gtk.MenuItem(label=disp)
            w.connect("activate", lambda _, k=key: client.play_waveform(k))
            wf_menu.append(w)
        wf_item.set_submenu(wf_menu)
        menu.append(wf_item)

        menu.append(Gtk.SeparatorMenuItem())
        rec = Gtk.MenuItem(label="Reconnect Devices")
        rec.connect("activate", lambda *_: (client.discover(), rebuild_menu()))
        menu.append(rec)

        q = Gtk.MenuItem(label="Quit")
        q.connect("activate", lambda *_: Gtk.main_quit())
        menu.append(q)

        menu.show_all()
        ind.set_menu(menu)
        return True

    rebuild_menu()
    GLib.timeout_add_seconds(60, rebuild_menu)
    Gtk.main()


def main() -> int:
    cfg = load_config()
    args = sys.argv[1:]
    if not args or args[0] == "tray":
        run_tray()
        return 0

    cmd = args[0].lower()
    client = HidppClient()
    client.discover()

    if cmd == "status":
        print(json.dumps({"mode": load_mode(), **client.status_dict()}, indent=2))
        return 0
    if cmd == "toggle":
        print(apply_mode(client, cfg, "work" if load_mode() == "gaming" else "gaming"))
        return 0
    if cmd == "mode" and len(args) > 1:
        print(apply_mode(client, cfg, args[1].lower()))
        return 0
    if cmd == "dpi" and len(args) > 1:
        val = int(args[1])
        ok = client.set_dpi(val)
        print(f"DPI {val}: {'OK' if ok else 'FAIL'}")
        return 0 if ok else 1
    if cmd == "fn" and len(args) > 1:
        std = args[1].lower() in ("standard", "f", "f1", "on", "true")
        ok = client.set_fn_inversion(std)
        print(f"Fn {'standard' if std else 'media'}: {'OK' if ok else 'FAIL'}")
        return 0 if ok else 1
    if cmd == "backlight" and len(args) > 1:
        on = args[1].lower() in ("on", "true", "1")
        ok = client.set_backlight(on)
        print(f"Backlight {'on' if on else 'off'}: {'OK' if ok else 'FAIL'}")
        return 0 if ok else 1
    if cmd == "buzz" and len(args) > 1:
        ok, msg = client.play_waveform(args[1])
        print(msg)
        return 0 if ok else 1

    print("Usage: mxtray [tray|status|toggle|mode gaming|work|dpi <n>|fn standard|media|backlight on|off|buzz <waveform>]")
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
