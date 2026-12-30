# MXTray for Linux / Ubuntu (`linux/`)

Zero-dependency Python **`/dev/hidraw*`** HID++ 2.0 port of **MXTray** for Ubuntu/GNOME, supporting **Logitech MX Master 4 + MX Keys S** over the Logi Bolt receiver (`046d:c548`).

## Features
- **Single-Instance GNOME Tray Icon** (`AyatanaAppIndicator3` + `flock` lock)
- **Live Battery % & DPI Display**
- **Gaming ↔ Workstation Toggle:** DPI (`1600`/`1000`), SmartShift Ratchet/Auto, Fn-lock (`F1–F12` / Media), and haptic pulse
- **DPI Selector, Backlight On/Off, and All 15 Haptic Waveforms**
- **Full CLI:** `mxtray status | toggle | mode gaming|work | dpi <n> | fn standard|media | backlight on|off | buzz <waveform>`

## Setup (Ubuntu / Debian)
```bash
sudo apt install -y python3-gi gir1.2-gtk-3.0 gir1.2-ayatanaappindicator3-0.1 libnotify-bin

# Allow non-root access to Logi Bolt hidraw devices
echo 'KERNEL=="hidraw*", SUBSYSTEM=="hidraw", ATTRS{idVendor}=="046d", ATTRS{idProduct}=="c548", MODE="0660", GROUP="plugdev", TAG+="uaccess"' | \
  sudo tee /etc/udev/rules.d/99-logitech-hidraw.rules
sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=hidraw
sudo usermod -aG plugdev "$USER"

sudo ln -sf "$(pwd)/mxtray.py" /usr/local/bin/mxtray
mxtray status
mxtray tray &
```

> **Wayland Note:** Manual triggers, mode/DPI/Fn/backlight controls, and test haptics work natively on Wayland. Global cursor-position watchers (monitor-edge ticks) require a GNOME Shell compositor extension on Wayland.
