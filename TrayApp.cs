using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MXTray
{
    internal class TrayMessageWindow : Form
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;

        public const int HOTKEY_TOGGLE_MODE = 1;
        public const int HOTKEY_CYCLE_DPI = 2;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public event EventHandler ClipboardUpdated;
        public event EventHandler<int> HotkeyPressed;

        public TrayMessageWindow()
        {
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            FormBorderStyle = FormBorderStyle.None;
            CreateHandle();
            AddClipboardFormatListener(Handle);
            RegisterHotKey(Handle, HOTKEY_TOGGLE_MODE, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.G);
            RegisterHotKey(Handle, HOTKEY_CYCLE_DPI, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.D);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                EventHandler handler = ClipboardUpdated;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            else if (m.Msg == WM_HOTKEY)
            {
                EventHandler<int> handler = HotkeyPressed;
                if (handler != null) handler(this, m.WParam.ToInt32());
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && IsHandleCreated)
            {
                RemoveClipboardFormatListener(Handle);
                UnregisterHotKey(Handle, HOTKEY_TOGGLE_MODE);
                UnregisterHotKey(Handle, HOTKEY_CYCLE_DPI);
            }
            base.Dispose(disposing);
        }
    }

    public class TrayApp : ApplicationContext
    {
        public const string PipeName = "MXTrayPipe";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "MXTray";

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly string _appDir;
        private readonly string _configPath;
        private readonly MxConfig _config;
        private readonly HidppClient _client;
        private readonly TrayMessageWindow _msgWin;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;

        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _batteryTimer;

        private ToolStripMenuItem _mouseStatusItem;
        private ToolStripMenuItem _kbStatusItem;
        private ToolStripMenuItem _toggleModeItem;
        private ToolStripMenuItem _dpiMenu;
        private ToolStripMenuItem _wheelMenu;
        private ToolStripMenuItem _kbMenu;
        private ToolStripMenuItem _fnStandardItem;
        private ToolStripMenuItem _fnMediaItem;
        private ToolStripMenuItem _fnAutoItem;
        private ToolStripMenuItem _blOnItem;
        private ToolStripMenuItem _blOffItem;
        private ToolStripMenuItem _clipTickItem;
        private ToolStripMenuItem _edgeTickItem;
        private ToolStripMenuItem _capsTickItem;
        private ToolStripMenuItem _powerCueItem;
        private ToolStripMenuItem _lowBatItem;
        private ToolStripMenuItem _hapticOffItem;
        private ToolStripMenuItem _hapticLowItem;
        private ToolStripMenuItem _hapticMedItem;
        private ToolStripMenuItem _hapticHighItem;
        private ToolStripMenuItem _startupItem;

        private Icon _workIcon;
        private Icon _gameIcon;
        private Icon _grayIcon;

        private bool _isGamingMode;
        private int? _lastDpi;
        private int? _lastMouseBat;
        private int? _lastKbBat;
        private bool? _lastFnStandard;
        private bool? _lastBacklight;
        private bool _lowMouseAlerted;
        private bool _lowKbAlerted;

        private DateTime _lastClipBuzzUtc = DateTime.MinValue;
        private DateTime _lastEdgeBuzzUtc = DateTime.MinValue;
        private string _lastScreenDevice;
        private bool _lastCapsState;
        private volatile bool _shuttingDown;
        private volatile bool _discovering;
        private Thread _pipeThread;
        private readonly System.Windows.Forms.Timer _discoverRetryTimer;

        public TrayApp(string appDir)
        {
            _appDir = appDir;
            _configPath = Path.Combine(appDir, "config.json");
            _config = MxConfig.Load(_configPath);
            _client = new HidppClient();

            _workIcon = CreateBadgeIcon(Color.FromArgb(0, 120, 212));
            _gameIcon = CreateBadgeIcon(Color.FromArgb(232, 92, 13));
            _grayIcon = CreateBadgeIcon(Color.FromArgb(95, 99, 104));

            _msgWin = new TrayMessageWindow();
            _msgWin.ClipboardUpdated += OnClipboardUpdated;
            _msgWin.HotkeyPressed += OnHotkeyPressed;

            _menu = BuildMenu();
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _grayIcon;
            _trayIcon.Text = "MXTray — Scanning Bolt devices...";
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { ToggleGamingMode(); };

            _lastScreenDevice = Screen.FromPoint(Cursor.Position).DeviceName;
            _lastCapsState = (GetKeyState(0x14) & 0x0001) != 0;

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 50;
            _pollTimer.Tick += OnPollTimerTick;
            UpdatePollTimerState();

            _batteryTimer = new System.Windows.Forms.Timer();
            _batteryTimer.Interval = 300000;
            _batteryTimer.Tick += delegate { RefreshDeviceTelemetry(true); };
            _batteryTimer.Start();

            _discoverRetryTimer = new System.Windows.Forms.Timer();
            _discoverRetryTimer.Interval = 30000;
            _discoverRetryTimer.Tick += delegate
            {
                if (!_client.HasBothDevices) TriggerAsyncDiscover(false, false);
            };
            _discoverRetryTimer.Start();

            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            StartPipeServer();
            TriggerAsyncDiscover(true, false);
        }

        private void TriggerAsyncDiscover(bool force, bool buzzOnDone)
        {
            if (_discovering || _shuttingDown) return;
            _discovering = true;
            var t = new Thread(delegate()
            {
                try
                {
                    if (force) _client.Discover();
                    else _client.EnsureDiscovered(15);

                    if (!_shuttingDown && _msgWin.IsHandleCreated)
                    {
                        _msgWin.BeginInvoke((MethodInvoker)delegate
                        {
                            if (_client.Mouse != null && _client.Mouse.FeatureHaptic != 0)
                            {
                                _client.SetHapticLevel(_config.HapticEnabled, _config.HapticLevel);
                            }
                            RefreshDeviceTelemetry(false);
                            if (buzzOnDone) SafeBuzz(0x05);
                        });
                    }
                }
                catch
                {
                }
                finally
                {
                    _discovering = false;
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Opening += delegate
            {
                if (!_client.HasBothDevices) TriggerAsyncDiscover(false, false);
                RefreshDeviceTelemetry(false);
                SyncMenuChecks();
            };

            _mouseStatusItem = new ToolStripMenuItem("Mouse: Checking...");
            _mouseStatusItem.Enabled = false;
            _kbStatusItem = new ToolStripMenuItem("Keyboard: Checking...");
            _kbStatusItem.Enabled = false;
            menu.Items.Add(_mouseStatusItem);
            menu.Items.Add(_kbStatusItem);
            menu.Items.Add(new ToolStripSeparator());

            _toggleModeItem = new ToolStripMenuItem("Switch to Gaming Mode (Ctrl+Alt+G)");
            _toggleModeItem.Font = new Font(_toggleModeItem.Font, FontStyle.Bold);
            _toggleModeItem.Click += delegate { ToggleGamingMode(); };
            menu.Items.Add(_toggleModeItem);

            _dpiMenu = new ToolStripMenuItem("Mouse DPI");
            foreach (int step in _config.DpiSteps)
            {
                int capturedDpi = step;
                var item = new ToolStripMenuItem(string.Format("{0} DPI", capturedDpi));
                item.Tag = capturedDpi;
                item.Click += delegate { ApplyDpi(capturedDpi, true); };
                _dpiMenu.DropDownItems.Add(item);
            }
            _dpiMenu.DropDownItems.Add(new ToolStripSeparator());
            var cycleItem = new ToolStripMenuItem("Cycle DPI (Ctrl+Alt+D)");
            cycleItem.Click += delegate { CycleDpi(); };
            _dpiMenu.DropDownItems.Add(cycleItem);
            menu.Items.Add(_dpiMenu);

            _wheelMenu = new ToolStripMenuItem("Scroll Wheel");
            var ratchetItem = new ToolStripMenuItem("Lock Ratchet (Gaming)");
            ratchetItem.Click += delegate { SetWheelMode(2, 0xFF, true); };
            var smartShiftItem = new ToolStripMenuItem("SmartShift Auto (Workstation)");
            smartShiftItem.Click += delegate { SetWheelMode(2, (byte)_config.WorkSmartShiftThreshold, true); };
            var freeSpinItem = new ToolStripMenuItem("Free-Spin");
            freeSpinItem.Click += delegate { SetWheelMode(1, 0xFF, true); };
            _wheelMenu.DropDownItems.Add(ratchetItem);
            _wheelMenu.DropDownItems.Add(smartShiftItem);
            _wheelMenu.DropDownItems.Add(freeSpinItem);
            menu.Items.Add(_wheelMenu);

            _kbMenu = new ToolStripMenuItem("MX Keys");
            _fnStandardItem = new ToolStripMenuItem("Standard F1-F12 (Gaming)");
            _fnStandardItem.Click += delegate { ApplyFnKeys(true); };
            _fnMediaItem = new ToolStripMenuItem("Media & Special Keys (Workstation)");
            _fnMediaItem.Click += delegate { ApplyFnKeys(false); };
            _fnAutoItem = new ToolStripMenuItem("Auto-Switch F-Keys with Gaming Mode");
            _fnAutoItem.Click += delegate { _config.AutoSwitchFnKeysWithMode = !_config.AutoSwitchFnKeysWithMode; _config.Save(_configPath); SyncMenuChecks(); };
            _blOnItem = new ToolStripMenuItem("Backlight: On");
            _blOnItem.Click += delegate { ApplyBacklight(true); };
            _blOffItem = new ToolStripMenuItem("Backlight: Off");
            _blOffItem.Click += delegate { ApplyBacklight(false); };
            _kbMenu.DropDownItems.Add(_fnStandardItem);
            _kbMenu.DropDownItems.Add(_fnMediaItem);
            _kbMenu.DropDownItems.Add(_fnAutoItem);
            _kbMenu.DropDownItems.Add(new ToolStripSeparator());
            _kbMenu.DropDownItems.Add(_blOnItem);
            _kbMenu.DropDownItems.Add(_blOffItem);
            menu.Items.Add(_kbMenu);

            var easySwitchMenu = new ToolStripMenuItem("Easy-Switch Both");
            for (int ch = 1; ch <= 3; ch++)
            {
                int channel = ch;
                var chItem = new ToolStripMenuItem(string.Format("Channel {0}", channel));
                chItem.Click += delegate { SwitchBothHosts(channel); };
                easySwitchMenu.DropDownItems.Add(chItem);
            }
            menu.Items.Add(easySwitchMenu);
            menu.Items.Add(new ToolStripSeparator());

            var hapticsDayMenu = new ToolStripMenuItem("Day-to-Day Haptics");
            _clipTickItem = new ToolStripMenuItem("Clipboard Copy Tick (Ctrl+C)");
            _clipTickItem.Click += delegate { _config.ClipboardTickEnabled = !_config.ClipboardTickEnabled; _config.Save(_configPath); SyncMenuChecks(); };
            _edgeTickItem = new ToolStripMenuItem("Monitor Edge Crossing Tick");
            _edgeTickItem.Click += delegate { _config.MonitorEdgeTickEnabled = !_config.MonitorEdgeTickEnabled; _config.Save(_configPath); UpdatePollTimerState(); SyncMenuChecks(); };
            _capsTickItem = new ToolStripMenuItem("Caps Lock Alert Tick");
            _capsTickItem.Click += delegate { _config.CapsLockTickEnabled = !_config.CapsLockTickEnabled; _config.Save(_configPath); UpdatePollTimerState(); SyncMenuChecks(); };
            _powerCueItem = new ToolStripMenuItem("Power Plug / Unplug Cue");
            _powerCueItem.Click += delegate { _config.PowerChangeCueEnabled = !_config.PowerChangeCueEnabled; _config.Save(_configPath); SyncMenuChecks(); };
            _lowBatItem = new ToolStripMenuItem("Low Battery Alert (<= 15%)");
            _lowBatItem.Click += delegate { _config.LowBatteryAlertEnabled = !_config.LowBatteryAlertEnabled; _config.Save(_configPath); SyncMenuChecks(); };
            hapticsDayMenu.DropDownItems.Add(_clipTickItem);
            hapticsDayMenu.DropDownItems.Add(_edgeTickItem);
            hapticsDayMenu.DropDownItems.Add(_capsTickItem);
            hapticsDayMenu.DropDownItems.Add(_powerCueItem);
            hapticsDayMenu.DropDownItems.Add(_lowBatItem);
            menu.Items.Add(hapticsDayMenu);

            var intensityMenu = new ToolStripMenuItem("Haptic Intensity");
            _hapticOffItem = new ToolStripMenuItem("Off");
            _hapticOffItem.Click += delegate { ApplyHapticLevel(false, _config.HapticLevel); };
            _hapticLowItem = new ToolStripMenuItem("Low (25%)");
            _hapticLowItem.Click += delegate { ApplyHapticLevel(true, 25); };
            _hapticMedItem = new ToolStripMenuItem("Medium (60%)");
            _hapticMedItem.Click += delegate { ApplyHapticLevel(true, 60); };
            _hapticHighItem = new ToolStripMenuItem("High (100%)");
            _hapticHighItem.Click += delegate { ApplyHapticLevel(true, 100); };
            intensityMenu.DropDownItems.Add(_hapticOffItem);
            intensityMenu.DropDownItems.Add(_hapticLowItem);
            intensityMenu.DropDownItems.Add(_hapticMedItem);
            intensityMenu.DropDownItems.Add(_hapticHighItem);
            menu.Items.Add(intensityMenu);

            var testMenu = new ToolStripMenuItem("Test Haptics");
            foreach (HapticWaveform wf in HidppClient.Waveforms)
            {
                HapticWaveform capturedWf = wf;
                var wItem = new ToolStripMenuItem(string.Format("{0} (0x{1:X2})", capturedWf.DisplayName, capturedWf.Id));
                wItem.Click += delegate { SafeBuzz(capturedWf.Id); };
                testMenu.DropDownItems.Add(wItem);
            }
            menu.Items.Add(testMenu);
            menu.Items.Add(new ToolStripSeparator());

            _startupItem = new ToolStripMenuItem("Start with Windows");
            _startupItem.Click += delegate { ToggleStartup(); };
            menu.Items.Add(_startupItem);

            var reconnectItem = new ToolStripMenuItem("Reconnect Devices");
            reconnectItem.Click += delegate
            {
                TriggerAsyncDiscover(true, true);
            };
            menu.Items.Add(reconnectItem);

            var openFolderItem = new ToolStripMenuItem("Open App Folder");
            openFolderItem.Click += delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", _appDir); } catch { }
            };
            menu.Items.Add(openFolderItem);

            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += delegate { ExitApp(); };
            menu.Items.Add(exitItem);

            SyncMenuChecks();
            return menu;
        }

        private void SyncMenuChecks()
        {
            _toggleModeItem.Text = _isGamingMode
                ? "Switch to Workstation Mode (Ctrl+Alt+G)"
                : "Switch to Gaming Mode (Ctrl+Alt+G)";

            foreach (ToolStripItem item in _dpiMenu.DropDownItems)
            {
                var mi = item as ToolStripMenuItem;
                if (mi != null && mi.Tag is int)
                {
                    mi.Checked = _lastDpi.HasValue && ((int)mi.Tag == _lastDpi.Value);
                }
            }

            _fnStandardItem.Checked = _lastFnStandard.HasValue && _lastFnStandard.Value;
            _fnMediaItem.Checked = _lastFnStandard.HasValue && !_lastFnStandard.Value;
            _fnAutoItem.Checked = _config.AutoSwitchFnKeysWithMode;
            _blOnItem.Checked = _lastBacklight.HasValue && _lastBacklight.Value;
            _blOffItem.Checked = _lastBacklight.HasValue && !_lastBacklight.Value;

            _clipTickItem.Checked = _config.ClipboardTickEnabled;
            _edgeTickItem.Checked = _config.MonitorEdgeTickEnabled;
            _capsTickItem.Checked = _config.CapsLockTickEnabled;
            _powerCueItem.Checked = _config.PowerChangeCueEnabled;
            _lowBatItem.Checked = _config.LowBatteryAlertEnabled;

            _hapticOffItem.Checked = !_config.HapticEnabled;
            _hapticLowItem.Checked = _config.HapticEnabled && _config.HapticLevel <= 35;
            _hapticMedItem.Checked = _config.HapticEnabled && _config.HapticLevel > 35 && _config.HapticLevel < 80;
            _hapticHighItem.Checked = _config.HapticEnabled && _config.HapticLevel >= 80;

            _startupItem.Checked = IsStartupEnabled();
        }

        private void RefreshDeviceTelemetry(bool checkLowBattery)
        {
            if (_client.Mouse != null)
            {
                int? bat = _client.GetBattery(_client.Mouse);
                int? dpi = _client.GetDpi();
                if (bat.HasValue) _lastMouseBat = bat;
                if (dpi.HasValue) _lastDpi = dpi;

                string mName = string.IsNullOrEmpty(_client.Mouse.Name) ? "MX Mouse" : _client.Mouse.Name;
                string batStr = _lastMouseBat.HasValue ? string.Format("{0}%", _lastMouseBat.Value) : "?%";
                string dpiStr = _lastDpi.HasValue ? string.Format("{0} DPI", _lastDpi.Value) : "? DPI";
                _mouseStatusItem.Text = string.Format("Mouse: {0} — {1} | {2}", mName, batStr, dpiStr);

                if (checkLowBattery && _config.LowBatteryAlertEnabled && bat.HasValue)
                {
                    if (bat.Value <= 15 && !_lowMouseAlerted)
                    {
                        _lowMouseAlerted = true;
                        SafeBuzz(0x06);
                        _trayIcon.ShowBalloonTip(4000, "MXTray Low Battery", string.Format("{0} is at {1}% battery.", mName, bat.Value), ToolTipIcon.Warning);
                    }
                    else if (bat.Value > 20)
                    {
                        _lowMouseAlerted = false;
                    }
                }
            }
            else
            {
                _mouseStatusItem.Text = "Mouse: Not detected / sleeping";
            }

            if (_client.Keyboard != null)
            {
                int? kbat = _client.GetBattery(_client.Keyboard);
                if (kbat.HasValue) _lastKbBat = kbat;
                bool fnStd;
                if (_client.GetFnInversion(out fnStd)) _lastFnStandard = fnStd;
                bool bl;
                if (_client.GetBacklight(out bl)) _lastBacklight = bl;

                string kName = string.IsNullOrEmpty(_client.Keyboard.Name) ? "MX Keys" : _client.Keyboard.Name;
                string kBatStr = _lastKbBat.HasValue ? string.Format("{0}%", _lastKbBat.Value) : "?%";
                string fnStr = _lastFnStandard.HasValue ? (_lastFnStandard.Value ? "F1-F12" : "Media Keys") : "Unknown F-Keys";
                _kbStatusItem.Text = string.Format("Keyboard: {0} — {1} | {2}", kName, kBatStr, fnStr);

                if (checkLowBattery && _config.LowBatteryAlertEnabled && kbat.HasValue)
                {
                    if (kbat.Value <= 15 && !_lowKbAlerted)
                    {
                        _lowKbAlerted = true;
                        SafeBuzz(0x06);
                        _trayIcon.ShowBalloonTip(4000, "MXTray Low Battery", string.Format("{0} is at {1}% battery.", kName, kbat.Value), ToolTipIcon.Warning);
                    }
                    else if (kbat.Value > 20)
                    {
                        _lowKbAlerted = false;
                    }
                }
            }
            else
            {
                _kbStatusItem.Text = "Keyboard: Not detected (pair to Bolt & Reconnect)";
            }

            UpdateTrayVisuals();
        }

        private void UpdateTrayVisuals()
        {
            if (_client.Mouse == null && _client.Keyboard == null)
            {
                _trayIcon.Icon = _grayIcon;
                _trayIcon.Text = "MXTray — No Bolt devices";
                return;
            }

            _trayIcon.Icon = _isGamingMode ? _gameIcon : _workIcon;
            string modeLabel = _isGamingMode ? "Gaming" : "Workstation";
            string mStr = _lastMouseBat.HasValue ? string.Format("M:{0}%", _lastMouseBat.Value) : "M:?";
            string kStr = _client.Keyboard != null
                ? (_lastKbBat.HasValue ? string.Format(" K:{0}%", _lastKbBat.Value) : " K:?")
                : "";
            string dpiStr = _lastDpi.HasValue ? string.Format(" | {0} DPI", _lastDpi.Value) : "";
            string tip = string.Format("MXTray ({0}) {1}{2}{3}", modeLabel, mStr, kStr, dpiStr);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;
        }

        public string SetMode(bool gaming)
        {
            _isGamingMode = gaming;
            int targetDpi = gaming ? _config.GamingDpi : _config.WorkDpi;
            byte ssThresh = gaming ? (byte)0xFF : (byte)_config.WorkSmartShiftThreshold;

            if (_client.Mouse == null) _client.Discover();
            if (_client.Mouse != null)
            {
                if (_client.SetDpi(targetDpi)) _lastDpi = targetDpi;
                _client.SetSmartShift(2, ssThresh);
                SafeBuzz(gaming ? (byte)0x02 : (byte)0x05);
            }
            if (_client.Keyboard != null && _config.AutoSwitchFnKeysWithMode)
            {
                if (_client.SetFnInversion(gaming)) _lastFnStandard = gaming;
            }
            RefreshDeviceTelemetry(false);
            return string.Format("OK Mode={0} DPI={1}", gaming ? "Gaming" : "Workstation", targetDpi);
        }

        public string ToggleGamingMode()
        {
            return SetMode(!_isGamingMode);
        }

        public string ApplyDpi(int dpi, bool buzz)
        {
            if (_client.Mouse == null) _client.Discover();
            if (_client.Mouse == null) return "ERR Mouse not connected";
            if (_client.SetDpi(dpi))
            {
                _lastDpi = dpi;
                if (buzz) SafeBuzz(0x04);
                UpdateTrayVisuals();
                return string.Format("OK DPI={0}", dpi);
            }
            return "ERR Failed to set DPI";
        }

        public string CycleDpi()
        {
            int cur = _lastDpi ?? (_client.GetDpi() ?? _config.WorkDpi);
            int next = _config.DpiSteps[0];
            for (int i = 0; i < _config.DpiSteps.Length; i++)
            {
                if (_config.DpiSteps[i] > cur)
                {
                    next = _config.DpiSteps[i];
                    break;
                }
            }
            return ApplyDpi(next, true);
        }

        private void SetWheelMode(byte wheelMode, byte autoDisengage, bool buzz)
        {
            if (_client.Mouse == null) _client.Discover();
            if (_client.Mouse != null && _client.SetSmartShift(wheelMode, autoDisengage) && buzz)
            {
                SafeBuzz(0x04);
            }
        }

        private string ApplyFnKeys(bool standard)
        {
            if (_client.Keyboard == null) _client.Discover();
            if (_client.Keyboard == null) return "ERR Keyboard not detected";
            if (_client.SetFnInversion(standard))
            {
                _lastFnStandard = standard;
                SafeBuzz(0x04);
                RefreshDeviceTelemetry(false);
                return string.Format("OK FnKeys={0}", standard ? "Standard" : "Media");
            }
            return "ERR Failed to set Fn-keys";
        }

        private string ApplyBacklight(bool enabled)
        {
            if (_client.Keyboard == null) _client.Discover();
            if (_client.Keyboard == null) return "ERR Keyboard not detected";
            if (_client.SetBacklight(enabled))
            {
                _lastBacklight = enabled;
                SafeBuzz(0x04);
                RefreshDeviceTelemetry(false);
                return string.Format("OK Backlight={0}", enabled ? "On" : "Off");
            }
            return "ERR Failed to set backlight";
        }

        private void SwitchBothHosts(int channel)
        {
            if (_client.Mouse != null) _client.SwitchHost(_client.Mouse, channel);
            if (_client.Keyboard != null) _client.SwitchHost(_client.Keyboard, channel);
        }

        private string ApplyHapticLevel(bool enabled, int level)
        {
            _config.HapticEnabled = enabled;
            _config.HapticLevel = level;
            _config.Save(_configPath);
            if (_client.Mouse == null) _client.Discover();
            if (_client.Mouse != null && _client.SetHapticLevel(enabled, level))
            {
                if (enabled) SafeBuzz(0x04);
                SyncMenuChecks();
                return string.Format("OK Haptic={0} ({1}%)", enabled ? "On" : "Off", level);
            }
            return "ERR Failed to update haptic level";
        }

        private void SafeBuzz(byte waveformId)
        {
            if (!_config.HapticEnabled) return;
            _client.EnsureDiscovered(5);
            string err;
            _client.PlayWaveform(waveformId, out err);
        }

        private void OnClipboardUpdated(object sender, EventArgs e)
        {
            if (!_config.ClipboardTickEnabled || !_config.HapticEnabled) return;
            DateTime now = DateTime.UtcNow;
            if ((now - _lastClipBuzzUtc).TotalMilliseconds < 300) return;
            _lastClipBuzzUtc = now;
            SafeBuzz(0x04);
        }

        private void OnHotkeyPressed(object sender, int id)
        {
            if (id == TrayMessageWindow.HOTKEY_TOGGLE_MODE)
            {
                ToggleGamingMode();
            }
            else if (id == TrayMessageWindow.HOTKEY_CYCLE_DPI)
            {
                CycleDpi();
            }
        }

        private void OnPollTimerTick(object sender, EventArgs e)
        {
            if (!_config.HapticEnabled) return;

            if (_config.MonitorEdgeTickEnabled)
            {
                try
                {
                    string curScreen = Screen.FromPoint(Cursor.Position).DeviceName;
                    if (!string.IsNullOrEmpty(_lastScreenDevice) && curScreen != _lastScreenDevice)
                    {
                        DateTime now = DateTime.UtcNow;
                        if ((now - _lastEdgeBuzzUtc).TotalMilliseconds >= 450)
                        {
                            _lastEdgeBuzzUtc = now;
                            SafeBuzz(0x0C);
                        }
                    }
                    _lastScreenDevice = curScreen;
                }
                catch
                {
                }
            }

            if (_config.CapsLockTickEnabled)
            {
                bool caps = (GetKeyState(0x14) & 0x0001) != 0;
                if (caps != _lastCapsState)
                {
                    _lastCapsState = caps;
                    SafeBuzz(0x00);
                }
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (_config.PowerChangeCueEnabled && e.Mode == PowerModes.StatusChange)
            {
                SafeBuzz(0x09);
            }
        }

        private void UpdatePollTimerState()
        {
            bool need = _config.MonitorEdgeTickEnabled || _config.CapsLockTickEnabled;
            if (need && !_pollTimer.Enabled)
            {
                _lastScreenDevice = Screen.FromPoint(Cursor.Position).DeviceName;
                _lastCapsState = (GetKeyState(0x14) & 0x0001) != 0;
                _pollTimer.Start();
            }
            else if (!need && _pollTimer.Enabled)
            {
                _pollTimer.Stop();
            }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (rk == null) return false;
                    object v = rk.GetValue(RunValueName);
                    return v != null;
                }
            }
            catch
            {
                return false;
            }
        }

        private void ToggleStartup()
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (rk == null) return;
                    if (rk.GetValue(RunValueName) != null)
                    {
                        rk.DeleteValue(RunValueName, false);
                    }
                    else
                    {
                        rk.SetValue(RunValueName, string.Format("\"{0}\"", Application.ExecutablePath));
                    }
                }
            }
            catch
            {
            }
            SyncMenuChecks();
        }

        private void StartPipeServer()
        {
            _pipeThread = new Thread(PipeServerLoop);
            _pipeThread.IsBackground = true;
            _pipeThread.Start();
        }

        private void PipeServerLoop()
        {
            while (!_shuttingDown)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.None))
                    {
                        server.WaitForConnection();
                        if (_shuttingDown) break;
                        using (var reader = new StreamReader(server, Encoding.UTF8, false, 1024, true))
                        using (var writer = new StreamWriter(server, Encoding.UTF8, 1024, true))
                        {
                            string line = reader.ReadLine();
                            string resp = InvokeCommandOnUi(line ?? "");
                            writer.WriteLine(resp);
                            writer.Flush();
                        }
                    }
                }
                catch
                {
                    if (_shuttingDown) break;
                    Thread.Sleep(150);
                }
            }
        }

        private string InvokeCommandOnUi(string cmdLine)
        {
            if (_shuttingDown || !_msgWin.IsHandleCreated) return "ERR Shutting down";
            string result = "ERR";
            var done = new ManualResetEventSlim(false);
            try
            {
                _msgWin.BeginInvoke((MethodInvoker)delegate
                {
                    try { result = HandleCommand(cmdLine); }
                    catch (Exception ex) { result = "ERR " + ex.Message; }
                    finally { done.Set(); }
                });
                done.Wait(5000);
            }
            catch (Exception ex)
            {
                return "ERR " + ex.Message;
            }
            finally
            {
                done.Dispose();
            }
            return result;
        }

        private string HandleCommand(string cmdLine)
        {
            string[] parts = (cmdLine ?? "").Trim().Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return BuildStatusLine();
            string cmd = parts[0].ToLowerInvariant();
            string arg = parts.Length > 1 ? parts[1].Trim() : "";

            switch (cmd)
            {
                case "status":
                    RefreshDeviceTelemetry(false);
                    return BuildStatusLine();
                case "gaming":
                    return SetMode(true);
                case "work":
                case "workstation":
                    return SetMode(false);
                case "toggle":
                    return ToggleGamingMode();
                case "dpi":
                    int dpi;
                    if (int.TryParse(arg, out dpi) && dpi >= 200 && dpi <= 8000) return ApplyDpi(dpi, true);
                    return "ERR Invalid DPI (200..8000)";
                case "buzz":
                    string resolved, err;
                    if (_client.Mouse == null) _client.Discover();
                    if (_client.PlayWaveformByName(arg, out resolved, out err))
                        return string.Format("OK Played {0}", resolved);
                    return "ERR " + err;
                case "fn":
                    if (arg.Equals("standard", StringComparison.OrdinalIgnoreCase) || arg.Equals("fkeys", StringComparison.OrdinalIgnoreCase))
                        return ApplyFnKeys(true);
                    if (arg.Equals("media", StringComparison.OrdinalIgnoreCase))
                        return ApplyFnKeys(false);
                    return "ERR Usage: fn <standard|media>";
                case "backlight":
                    if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)) return ApplyBacklight(true);
                    if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)) return ApplyBacklight(false);
                    return "ERR Usage: backlight <on|off>";
                case "haptic":
                    if (arg.Equals("off", StringComparison.OrdinalIgnoreCase)) return ApplyHapticLevel(false, _config.HapticLevel);
                    if (arg.Equals("low", StringComparison.OrdinalIgnoreCase)) return ApplyHapticLevel(true, 25);
                    if (arg.Equals("med", StringComparison.OrdinalIgnoreCase) || arg.Equals("medium", StringComparison.OrdinalIgnoreCase)) return ApplyHapticLevel(true, 60);
                    if (arg.Equals("high", StringComparison.OrdinalIgnoreCase)) return ApplyHapticLevel(true, 100);
                    int lvl;
                    if (int.TryParse(arg, out lvl) && lvl >= 0 && lvl <= 100) return ApplyHapticLevel(lvl > 0, lvl);
                    return "ERR Usage: haptic <off|low|med|high|0..100>";
                case "reconnect":
                    _client.Discover();
                    RefreshDeviceTelemetry(false);
                    return BuildStatusLine();
                case "quit":
                case "exit":
                    ExitApp();
                    return "OK Exiting";
                default:
                    return "ERR Unknown command: " + cmd;
            }
        }

        private string BuildStatusLine()
        {
            string m = _client.Mouse != null
                ? string.Format("{0} ({1}%, {2} DPI)", _client.Mouse.Name ?? "Mouse", _lastMouseBat.HasValue ? _lastMouseBat.Value.ToString() : "?", _lastDpi.HasValue ? _lastDpi.Value.ToString() : "?")
                : "Not detected";
            string k = _client.Keyboard != null
                ? string.Format("{0} ({1}%, {2})", _client.Keyboard.Name ?? "Keyboard", _lastKbBat.HasValue ? _lastKbBat.Value.ToString() : "?", _lastFnStandard.HasValue ? (_lastFnStandard.Value ? "F1-F12" : "Media") : "?")
                : "Not detected";
            return string.Format("Mode={0} | Mouse={1} | Keyboard={2}", _isGamingMode ? "Gaming" : "Workstation", m, k);
        }

        private void ExitApp()
        {
            _shuttingDown = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _pollTimer.Stop();
            _batteryTimer.Stop();
            _discoverRetryTimer.Stop();
            _trayIcon.Visible = false;
            try
            {
                using (var wake = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
                {
                    wake.Connect(100);
                }
            }
            catch
            {
            }
            _trayIcon.Dispose();
            _msgWin.Dispose();
            _client.Dispose();
            if (_workIcon != null) _workIcon.Dispose();
            if (_gameIcon != null) _gameIcon.Dispose();
            if (_grayIcon != null) _grayIcon.Dispose();
            Application.ExitThread();
        }

        private static Icon CreateBadgeIcon(Color bg)
        {
            using (var bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var brush = new SolidBrush(bg))
                using (var path = new GraphicsPath())
                {
                    int r = 7;
                    path.AddArc(1, 1, r * 2, r * 2, 180, 90);
                    path.AddArc(31 - r * 2, 1, r * 2, r * 2, 270, 90);
                    path.AddArc(31 - r * 2, 31 - r * 2, r * 2, r * 2, 0, 90);
                    path.AddArc(1, 31 - r * 2, r * 2, r * 2, 90, 90);
                    path.CloseFigure();
                    g.FillPath(brush, path);
                }
                using (var font = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Point))
                using (var textBrush = new SolidBrush(Color.White))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("MX", font, textBrush, new RectangleF(0, 1, 32, 31), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
