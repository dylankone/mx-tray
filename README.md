# MXTray — Lightweight HID++ Utility for MX Master 4 + MX Keys

Zero-bloat native Windows tray app (~0% idle CPU, no external dependencies, no low-level keyboard/mouse hooks) communicating directly with your Logitech peripherals via HID++ 2.0 over the Logi Bolt receiver.

## Hotkeys & Tray Features
* **`Ctrl+Alt+G`** (or double-click tray icon): Toggle **Gaming Mode** ↔ **Workstation Mode**
  * **Gaming:** Sets mouse to `1600 DPI`, locks SmartShift wheel to Ratchet, switches MX Keys to standard `F1–F12`, and triggers a `sharp_collision` pulse.
  * **Workstation:** Sets mouse to `1000 DPI`, restores SmartShift Auto, switches MX Keys back to Media/Special keys, and triggers a `happy_alert` pulse.
* **`Ctrl+Alt+D`**: Cycle mouse DPI (`800 / 1000 / 1600 / 2400 / 3200`) with a subtle tactile tick.
* **Day-to-Day Haptics** (all toggleable in tray menu, saved to `config.json`):
  * **Clipboard Copy Tick (`Ctrl+C`)** — event-driven `subtle_collision` tick when copying text/files.
  * **Monitor Edge Crossing Tick** — subtle `knock` when moving the cursor between displays.
  * **Caps Lock Alert Tick** — `sharp_state_change` when Caps Lock toggles.
  * **Power Plug / Unplug Cue** — `wave` cue when AC power connects/disconnects.
  * **Low Battery Alert (`<= 15%`)** — `angry_alert` + tray notification for Mouse or MX Keys.
* **Test Haptics**: Try all 15 built-in MX Master 4 waveforms from the tray menu.
* **Start with Windows**: Toggle in the tray menu whenever you're ready to keep it on permanently.

## Pairing MX Keys to Logi Bolt (Without Reinstalling Options+)
1. Open Chrome or Edge and go to `https://logiwebconnect.com`.
2. Plug in your Logi Bolt receiver, hold an Easy-Switch key (`1`, `2`, or `3`) on your MX Keys for 3 seconds until it blinks fast, and pair it.
3. Right-click the **`MX`** tray icon and click **Reconnect Devices**.

## CLI Examples (for Scripts / Builds)
```powershell
.\MXTray.exe status
.\MXTray.exe buzz completed
.\MXTray.exe buzz angry_alert
.\MXTray.exe toggle
.\MXTray.exe dpi 1600
.\MXTray.exe fn standard
.\MXTray.exe backlight off
```

## Rebuild
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

## Linux / Ubuntu Port
See [`linux/README.md`](linux/README.md) for the zero-dependency Python `/dev/hidraw*` + GNOME AppIndicator tray & CLI port.
