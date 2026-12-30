"""Zero-dependency Linux /dev/hidraw* HID++ 2.0 client for Logitech Logi Bolt (MX Master 4 + MX Keys)."""

from __future__ import annotations

import glob
import os
import select
import time
from dataclasses import dataclass
from typing import Any

WAVEFORMS: list[tuple[int, str, str]] = [
    (0x00, "sharp_state_change", "Sharp State Change"),
    (0x01, "damp_state_change", "Damp State Change"),
    (0x02, "sharp_collision", "Sharp Collision"),
    (0x03, "damp_collision", "Damp Collision"),
    (0x04, "subtle_collision", "Subtle Collision"),
    (0x05, "happy_alert", "Happy Alert"),
    (0x06, "angry_alert", "Angry Alert"),
    (0x07, "completed", "Completed"),
    (0x08, "square", "Square"),
    (0x09, "wave", "Wave"),
    (0x0A, "firework", "Firework"),
    (0x0B, "mad", "Mad"),
    (0x0C, "knock", "Knock"),
    (0x0D, "jingle", "Jingle"),
    (0x0E, "ringing", "Ringing"),
]


@dataclass
class MxDevice:
    path: str
    slot: int
    name: str = ""
    is_mouse: bool = False
    is_keyboard: bool = False
    f_name: int = 0
    f_battery: int = 0
    f_change_host: int = 0
    f_haptic: int = 0
    f_smartshift: int = 0
    smartshift_id: int = 0
    f_dpi: int = 0
    f_fn: int = 0
    fn_id: int = 0
    f_backlight: int = 0
    backlight_id: int = 0


def find_logitech_hidpp_paths() -> list[str]:
    paths: list[str] = []
    for hidraw in sorted(glob.glob("/dev/hidraw*")):
        base = os.path.basename(hidraw)
        uevent = f"/sys/class/hidraw/{base}/device/uevent"
        rdesc = f"/sys/class/hidraw/{base}/device/report_descriptor"
        try:
            with open(uevent, "r", encoding="utf-8", errors="ignore") as f:
                txt = f.read().upper()
            if "0000046D" not in txt:
                continue
            with open(rdesc, "rb") as f:
                rd = f.read()
            # Match vendor page 0xFF00 (0x06 0x00 0xFF) supporting 20-byte HID++ long reports (0x85 0x11)
            if b"\x06\x00\xff" in rd and b"\x85\x11" in rd:
                paths.append(hidraw)
        except OSError:
            continue
    return paths


class HidppClient:
    def __init__(self) -> None:
        self.devices: list[MxDevice] = []
        self.mouse: MxDevice | None = None
        self.keyboard: MxDevice | None = None

    def discover(self) -> list[MxDevice]:
        self.devices = []
        self.mouse = None
        self.keyboard = None
        for path in find_logitech_hidpp_paths():
            try:
                fd = os.open(path, os.O_RDWR | os.O_NONBLOCK)
            except OSError:
                continue
            try:
                slots = self._find_active_slots(fd, [1, 2, 3, 4, 5, 6], 1.2)
                for slot in slots:
                    dev = self._inspect(fd, path, slot)
                    self.devices.append(dev)
                    if dev.is_mouse and (self.mouse is None or (self.mouse.f_haptic == 0 and dev.f_haptic != 0)):
                        self.mouse = dev
                    if dev.is_keyboard and self.keyboard is None:
                        self.keyboard = dev
            finally:
                os.close(fd)
        return self.devices

    def _exchange(self, fd: int, req: bytes, timeout_s: float = 0.35) -> bytes | None:
        pkt = (req + b"\x00" * 20)[:20]
        # Drain stale packets
        while True:
            r, _, _ = select.select([fd], [], [], 0)
            if not r:
                break
            try:
                os.read(fd, 64)
            except OSError:
                break
        try:
            os.write(fd, pkt)
        except OSError:
            return None
        deadline = time.time() + timeout_s
        while time.time() < deadline:
            rem = max(0.01, deadline - time.time())
            r, _, _ = select.select([fd], [], [], rem)
            if not r:
                break
            try:
                buf = os.read(fd, 64)
            except OSError:
                break
            if len(buf) >= 7 and buf[1] == pkt[1]:
                if (
                    (buf[2] == pkt[2] and (buf[3] & 0x0F) == (pkt[3] & 0x0F))
                    or (buf[2] == 0xFF and buf[3] == pkt[2])
                    or buf[2] == 0x8F
                ):
                    return buf
        return None

    def _find_active_slots(self, fd: int, slots: list[int], window_s: float) -> list[int]:
        found: list[int] = []
        for s in slots:
            pkt = bytes([0x11, s, 0x00, 0x1A, 0x00, 0x00, 0xAA]) + b"\x00" * 13
            try:
                os.write(fd, pkt)
            except OSError:
                pass
        deadline = time.time() + window_s
        while time.time() < deadline:
            rem = max(0.01, deadline - time.time())
            r, _, _ = select.select([fd], [], [], rem)
            if not r:
                break
            try:
                buf = os.read(fd, 64)
            except OSError:
                break
            if len(buf) >= 7 and buf[2] == 0x00 and (buf[3] & 0x0F) == 0x0A and buf[6] == 0xAA:
                s = buf[1]
                if s not in found:
                    found.append(s)
        return found

    def _qfeat(self, fd: int, slot: int, fid: int) -> int:
        resp = self._exchange(fd, bytes([0x11, slot, 0x00, 0x0A, (fid >> 8) & 0xFF, fid & 0xFF]), 0.25)
        if not resp or resp[2] in (0xFF, 0x8F):
            return 0
        return resp[4]

    def _inspect(self, fd: int, path: str, slot: int) -> MxDevice:
        d = MxDevice(path=path, slot=slot)
        d.f_name = self._qfeat(fd, slot, 0x0005)
        d.f_battery = self._qfeat(fd, slot, 0x1004)
        d.f_change_host = self._qfeat(fd, slot, 0x1814)
        d.f_haptic = self._qfeat(fd, slot, 0x19B0)
        d.f_dpi = self._qfeat(fd, slot, 0x2201)

        ss = self._qfeat(fd, slot, 0x2111)
        if ss:
            d.f_smartshift, d.smartshift_id = ss, 0x2111
        else:
            ss = self._qfeat(fd, slot, 0x2110)
            if ss:
                d.f_smartshift, d.smartshift_id = ss, 0x2110

        for fid in (0x40A3, 0x40A2, 0x40A0):
            idx = self._qfeat(fd, slot, fid)
            if idx:
                d.f_fn, d.fn_id = idx, fid
                break

        for bid in (0x1982, 0x1983):
            idx = self._qfeat(fd, slot, bid)
            if idx:
                d.f_backlight, d.backlight_id = idx, bid
                break

        if d.f_name:
            nl = self._exchange(fd, bytes([0x11, slot, d.f_name, 0x0A]), 0.3)
            if nl and nl[2] not in (0xFF, 0x8F):
                length = nl[4]
                if 0 < length <= 64:
                    raw = bytearray()
                    for off in range(0, length, 16):
                        nc = self._exchange(fd, bytes([0x11, slot, d.f_name, 0x1A, off]), 0.3)
                        if not nc or nc[2] in (0xFF, 0x8F):
                            break
                        raw.extend(nc[4 : 4 + min(16, length - off)])
                    d.name = raw.decode("ascii", errors="ignore").rstrip("\x00 ").strip()

        d.is_mouse = bool(d.f_haptic or d.f_dpi or d.f_smartshift)
        looks_kb = ("keys" in d.name.lower()) or ("keyboard" in d.name.lower())
        d.is_keyboard = (not d.is_mouse) and bool(d.f_fn or d.f_backlight or looks_kb)
        return d

    def _send(self, dev: MxDevice | None, fidx: int, fn: int, *args: int) -> bytes | None:
        if not dev or not fidx:
            return None
        try:
            fd = os.open(dev.path, os.O_RDWR | os.O_NONBLOCK)
        except OSError:
            return None
        try:
            req = bytes([0x11, dev.slot, fidx, ((fn & 0x0F) << 4) | 0x0A] + list(args))
            return self._exchange(fd, req, 0.45)
        finally:
            os.close(fd)

    @staticmethod
    def _ok(resp: bytes | None) -> bool:
        return bool(resp) and resp[2] not in (0xFF, 0x8F)

    def get_battery(self, dev: MxDevice | None) -> int | None:
        resp = self._send(dev, dev.f_battery if dev else 0, 1)
        return resp[4] if self._ok(resp) else None

    def get_dpi(self) -> int | None:
        resp = self._send(self.mouse, self.mouse.f_dpi if self.mouse else 0, 2, 0x00)
        return ((resp[5] << 8) | resp[6]) if self._ok(resp) else None

    def set_dpi(self, dpi: int) -> bool:
        return self._ok(self._send(self.mouse, self.mouse.f_dpi if self.mouse else 0, 3, 0x00, (dpi >> 8) & 0xFF, dpi & 0xFF))

    def set_smartshift(self, wheel_mode: int, auto_disengage: int) -> bool:
        return self._ok(self._send(self.mouse, self.mouse.f_smartshift if self.mouse else 0, 1, wheel_mode, auto_disengage, 0x00))

    def get_fn_inversion(self) -> bool | None:
        if not self.keyboard or not self.keyboard.f_fn:
            return None
        if self.keyboard.fn_id == 0x40A3:
            resp = self._send(self.keyboard, self.keyboard.f_fn, 0, 0xFF)
            return bool(resp[5]) if self._ok(resp) else None
        resp = self._send(self.keyboard, self.keyboard.f_fn, 0)
        return bool(resp[4]) if self._ok(resp) else None

    def set_fn_inversion(self, standard_f_keys: bool) -> bool:
        if not self.keyboard or not self.keyboard.f_fn:
            return False
        val = 1 if standard_f_keys else 0
        if self.keyboard.fn_id == 0x40A3:
            return self._ok(self._send(self.keyboard, self.keyboard.f_fn, 1, 0xFF, val))
        return self._ok(self._send(self.keyboard, self.keyboard.f_fn, 1, val))

    def set_backlight(self, enabled: bool) -> bool:
        if not self.keyboard or not self.keyboard.f_backlight:
            return False
        cur = self._send(self.keyboard, self.keyboard.f_backlight, 0)
        opt = cur[5] if self._ok(cur) else 0x00
        en = ((cur[4] | 0x01) if enabled else (cur[4] & 0xFE)) if self._ok(cur) else (1 if enabled else 0)
        return self._ok(self._send(self.keyboard, self.keyboard.f_backlight, 1, en, opt))

    def play_waveform(self, name_or_hex: str) -> tuple[bool, str]:
        if not self.mouse or not self.mouse.f_haptic:
            return False, "Haptic feature not available"
        needle = name_or_hex.strip().lower().replace("-", "_").replace(" ", "_")
        wf_id = None
        for wid, key, disp in WAVEFORMS:
            if key == needle or disp.lower().replace(" ", "_") == needle:
                wf_id = wid
                break
        if wf_id is None:
            try:
                wf_id = int(needle.removeprefix("0x"), 16)
            except ValueError:
                return False, f"Unknown waveform: {name_or_hex}"
        resp = self._send(self.mouse, self.mouse.f_haptic, 4, wf_id)
        if not self._ok(resp):
            return False, "No response or HID++ error"
        return True, f"Played 0x{wf_id:02X}"

    def status_dict(self) -> dict[str, Any]:
        return {
            "mouse": {
                "name": self.mouse.name,
                "slot": self.mouse.slot,
                "path": self.mouse.path,
                "battery_pct": self.get_battery(self.mouse),
                "dpi": self.get_dpi(),
                "has_haptic": bool(self.mouse.f_haptic),
                "has_smartshift": bool(self.mouse.f_smartshift),
            } if self.mouse else None,
            "keyboard": {
                "name": self.keyboard.name,
                "slot": self.keyboard.slot,
                "path": self.keyboard.path,
                "battery_pct": self.get_battery(self.keyboard),
                "standard_f_keys": self.get_fn_inversion(),
                "has_backlight": bool(self.keyboard.f_backlight),
            } if self.keyboard else None,
        }
