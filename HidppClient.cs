using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MXTray
{
    public class HapticWaveform
    {
        public byte Id { get; private set; }
        public string Key { get; private set; }
        public string DisplayName { get; private set; }

        public HapticWaveform(byte id, string key, string displayName)
        {
            Id = id;
            Key = key;
            DisplayName = displayName;
        }
    }

    public class MxDevice
    {
        public string InterfacePath { get; set; }
        public byte Slot { get; set; }
        public string Name { get; set; }
        public bool IsMouse { get; set; }
        public bool IsKeyboard { get; set; }

        public byte FeatureName { get; set; }
        public byte FeatureBattery { get; set; }
        public byte FeatureChangeHost { get; set; }
        public byte FeatureHaptic { get; set; }
        public byte FeatureSmartShift { get; set; }
        public ushort SmartShiftFeatureId { get; set; }
        public byte FeatureDpi { get; set; }
        public byte FeatureFnInversion { get; set; }
        public ushort FnInversionFeatureId { get; set; }
        public byte FeatureBacklight { get; set; }
        public ushort BacklightFeatureId { get; set; }

        public string SummaryLabel()
        {
            return string.Format("{0} (Slot {1})", string.IsNullOrEmpty(Name) ? "Logitech Device" : Name, Slot);
        }
    }

    public class HidppClient : IDisposable
    {
        private const uint GENERIC_READ_WRITE = 0xC0000000;
        private const uint FILE_SHARE_RW = 3;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const int ERROR_IO_PENDING = 997;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr ppd);

        [DllImport("hid.dll")]
        private static extern bool HidD_FreePreparsedData(IntPtr ppd);

        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr ppd, out HIDP_CAPS caps);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, uint f);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint idx, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint req, IntPtr info);

        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle h, byte[] buf, uint len, out uint written, ref NativeOverlapped ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle h, byte[] buf, uint len, out uint read, ref NativeOverlapped ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetOverlappedResult(SafeFileHandle h, ref NativeOverlapped ov, out uint transferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr h, uint ms);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr a, bool manual, bool init, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ResetEvent(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);

        public static readonly HapticWaveform[] Waveforms = new HapticWaveform[]
        {
            new HapticWaveform(0x00, "sharp_state_change", "Sharp State Change"),
            new HapticWaveform(0x01, "damp_state_change", "Damp State Change"),
            new HapticWaveform(0x02, "sharp_collision", "Sharp Collision"),
            new HapticWaveform(0x03, "damp_collision", "Damp Collision"),
            new HapticWaveform(0x04, "subtle_collision", "Subtle Collision"),
            new HapticWaveform(0x05, "happy_alert", "Happy Alert"),
            new HapticWaveform(0x06, "angry_alert", "Angry Alert"),
            new HapticWaveform(0x07, "completed", "Completed"),
            new HapticWaveform(0x08, "square", "Square"),
            new HapticWaveform(0x09, "wave", "Wave"),
            new HapticWaveform(0x0A, "firework", "Firework"),
            new HapticWaveform(0x0B, "mad", "Mad"),
            new HapticWaveform(0x0C, "knock", "Knock"),
            new HapticWaveform(0x0D, "jingle", "Jingle"),
            new HapticWaveform(0x0E, "ringing", "Ringing")
        };

        private readonly object _sync = new object();
        private readonly Dictionary<string, SafeFileHandle> _handles = new Dictionary<string, SafeFileHandle>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastAutoDiscoverUtc = DateTime.MinValue;

        public MxDevice Mouse { get; private set; }
        public MxDevice Keyboard { get; private set; }
        public List<MxDevice> Devices { get; private set; }

        public HidppClient()
        {
            Devices = new List<MxDevice>();
        }

        public bool HasBothDevices
        {
            get { return Mouse != null && Keyboard != null; }
        }

        public void EnsureDiscovered(int minIntervalSeconds)
        {
            if (HasBothDevices) return;
            DateTime now = DateTime.UtcNow;
            if ((now - _lastAutoDiscoverUtc).TotalSeconds < minIntervalSeconds) return;
            _lastAutoDiscoverUtc = now;
            Discover();
        }

        public void Discover()
        {
            lock (_sync)
            {
                _lastAutoDiscoverUtc = DateTime.UtcNow;
                CloseHandlesInternal();
                Devices.Clear();
                Mouse = null;
                Keyboard = null;

                List<string> paths = FindLogitechHidppPaths();
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                byte[] boltSlots = new byte[] { 1, 2, 3, 4, 5, 6 };
                byte[] allSlots = new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 };

                foreach (string path in paths)
                {
                    SafeFileHandle h = GetOrOpenHandle(path);
                    if (h == null || h.IsInvalid) continue;

                    bool isBolt = path.IndexOf("pid_c548", StringComparison.OrdinalIgnoreCase) >= 0;
                    byte[] candidateSlots = isBolt ? boltSlots : allSlots;
                    List<byte> activeSlots = FindActiveSlots(h, candidateSlots, 450);

                    foreach (byte slot in activeSlots)
                    {
                        MxDevice dev = InspectDevice(h, path, slot);
                        if (dev == null) continue;

                        string dedupKey = string.Format("{0}|{1}|{2}|{3}", dev.Name ?? "", dev.Slot, dev.IsMouse, dev.IsKeyboard);
                        if (seenKeys.Contains(dedupKey)) continue;
                        seenKeys.Add(dedupKey);

                        Devices.Add(dev);
                        if (dev.IsMouse && (Mouse == null || (Mouse.FeatureHaptic == 0 && dev.FeatureHaptic != 0)))
                        {
                            Mouse = dev;
                        }
                        if (dev.IsKeyboard && Keyboard == null)
                        {
                            Keyboard = dev;
                        }
                    }
                }
            }
        }

        private List<byte> FindActiveSlots(SafeFileHandle h, byte[] candidateSlots, int windowMs)
        {
            var found = new List<byte>();
            var seen = new HashSet<byte>();
            IntPtr wev = CreateEvent(IntPtr.Zero, true, false, null);
            IntPtr rev = CreateEvent(IntPtr.Zero, true, false, null);
            try
            {
                foreach (byte slot in candidateSlots)
                {
                    byte[] wbuf = new byte[20];
                    wbuf[0] = 0x11;
                    wbuf[1] = slot;
                    wbuf[2] = 0x00;
                    wbuf[3] = 0x1A;
                    wbuf[4] = 0x00;
                    wbuf[5] = 0x00;
                    wbuf[6] = 0xAA;

                    ResetEvent(wev);
                    var wov = new NativeOverlapped();
                    wov.EventHandle = wev;
                    uint written;
                    if (!WriteFile(h, wbuf, 20, out written, ref wov))
                    {
                        if (Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                        {
                            if (WaitForSingleObject(wev, 150) == 0)
                            {
                                GetOverlappedResult(h, ref wov, out written, false);
                            }
                            else
                            {
                                CancelIoEx(h, IntPtr.Zero);
                            }
                        }
                    }
                }

                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < windowMs)
                {
                    byte[] rbuf = new byte[20];
                    ResetEvent(rev);
                    var rov = new NativeOverlapped();
                    rov.EventHandle = rev;
                    uint read;
                    if (!ReadFile(h, rbuf, 20, out read, ref rov))
                    {
                        if (Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                        {
                            uint waitMs = (uint)Math.Max(20, windowMs - (int)sw.ElapsedMilliseconds);
                            if (WaitForSingleObject(rev, waitMs) == 0)
                            {
                                GetOverlappedResult(h, ref rov, out read, false);
                            }
                            else
                            {
                                CancelIoEx(h, IntPtr.Zero);
                                break;
                            }
                        }
                        else
                        {
                            break;
                        }
                    }

                    if (rbuf[2] == 0x00 && (rbuf[3] & 0x0F) == 0x0A && rbuf[6] == 0xAA)
                    {
                        byte s = rbuf[1];
                        if (!seen.Contains(s))
                        {
                            seen.Add(s);
                            found.Add(s);
                        }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (wev != IntPtr.Zero) CloseHandle(wev);
                if (rev != IntPtr.Zero) CloseHandle(rev);
            }
            return found;
        }

        private MxDevice InspectDevice(SafeFileHandle h, string path, byte slot)
        {
            var dev = new MxDevice();
            dev.InterfacePath = path;
            dev.Slot = slot;

            dev.FeatureName = QueryFeatureIndex(h, slot, 0x0005);
            dev.FeatureBattery = QueryFeatureIndex(h, slot, 0x1004);
            dev.FeatureChangeHost = QueryFeatureIndex(h, slot, 0x1814);
            dev.FeatureHaptic = QueryFeatureIndex(h, slot, 0x19B0);
            dev.FeatureDpi = QueryFeatureIndex(h, slot, 0x2201);

            byte ss = QueryFeatureIndex(h, slot, 0x2111);
            if (ss != 0)
            {
                dev.FeatureSmartShift = ss;
                dev.SmartShiftFeatureId = 0x2111;
            }
            else
            {
                ss = QueryFeatureIndex(h, slot, 0x2110);
                if (ss != 0)
                {
                    dev.FeatureSmartShift = ss;
                    dev.SmartShiftFeatureId = 0x2110;
                }
            }

            ushort[] fnIds = new ushort[] { 0x40A3, 0x40A2, 0x40A0 };
            foreach (ushort fid in fnIds)
            {
                byte idx = QueryFeatureIndex(h, slot, fid);
                if (idx != 0)
                {
                    dev.FeatureFnInversion = idx;
                    dev.FnInversionFeatureId = fid;
                    break;
                }
            }

            ushort[] blIds = new ushort[] { 0x1982, 0x1983 };
            foreach (ushort bid in blIds)
            {
                byte idx = QueryFeatureIndex(h, slot, bid);
                if (idx != 0)
                {
                    dev.FeatureBacklight = idx;
                    dev.BacklightFeatureId = bid;
                    break;
                }
            }

            if (dev.FeatureName != 0)
            {
                byte[] nl = ExchangeOnHandle(h, new byte[] { 0x11, slot, dev.FeatureName, 0x0A }, 300);
                if (nl != null && nl[2] != 0xFF)
                {
                    int len = nl[4];
                    if (len > 0 && len <= 64)
                    {
                        var sb = new StringBuilder();
                        for (int off = 0; off < len; off += 16)
                        {
                            byte[] nc = ExchangeOnHandle(h, new byte[] { 0x11, slot, dev.FeatureName, 0x1A, (byte)off }, 300);
                            if (nc == null || nc[2] == 0xFF) break;
                            int take = Math.Min(16, len - off);
                            sb.Append(Encoding.ASCII.GetString(nc, 4, take));
                        }
                        dev.Name = sb.ToString().TrimEnd('\0', ' ');
                    }
                }
            }

            dev.IsMouse = (dev.FeatureHaptic != 0 || dev.FeatureDpi != 0 || dev.FeatureSmartShift != 0);
            bool nameLooksKeyboard = !string.IsNullOrEmpty(dev.Name) &&
                (dev.Name.IndexOf("Keys", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 dev.Name.IndexOf("Keyboard", StringComparison.OrdinalIgnoreCase) >= 0);
            dev.IsKeyboard = !dev.IsMouse && (dev.FeatureFnInversion != 0 || dev.FeatureBacklight != 0 || nameLooksKeyboard);

            return dev;
        }

        private byte QueryFeatureIndex(SafeFileHandle h, byte slot, ushort featureId)
        {
            byte[] resp = ExchangeOnHandle(h, new byte[] { 0x11, slot, 0x00, 0x0A, (byte)(featureId >> 8), (byte)(featureId & 0xFF) }, 260);
            if (resp == null || resp[2] == 0xFF || resp[2] == 0x8F) return 0;
            return resp[4];
        }

        private List<string> FindLogitechHidppPaths()
        {
            var result = new List<string>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;

            try
            {
                var did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref did); i++)
                {
                    uint req;
                    SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;

                    IntPtr det = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref did, det, req, out req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringAuto(IntPtr.Add(det, 4));
                        if (string.IsNullOrEmpty(path)) continue;
                        if (path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) < 0) continue;

                        using (SafeFileHandle test = CreateFile(path, GENERIC_READ_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                        {
                            if (test.IsInvalid) continue;
                            IntPtr ppd;
                            if (!HidD_GetPreparsedData(test, out ppd)) continue;
                            HIDP_CAPS caps;
                            HidP_GetCaps(ppd, out caps);
                            HidD_FreePreparsedData(ppd);
                            if (caps.UsagePage == 0xFF00 && caps.OutputReportByteLength == 20 && caps.InputReportByteLength == 20)
                            {
                                result.Add(path);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(det);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        private SafeFileHandle GetOrOpenHandle(string path)
        {
            SafeFileHandle h;
            if (_handles.TryGetValue(path, out h))
            {
                if (h != null && !h.IsInvalid && !h.IsClosed) return h;
                _handles.Remove(path);
            }
            h = CreateFile(path, GENERIC_READ_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (!h.IsInvalid)
            {
                _handles[path] = h;
                return h;
            }
            h.Dispose();
            return null;
        }

        private byte[] SendCommand(MxDevice dev, byte featureIndex, byte fn, params byte[] args)
        {
            if (dev == null || featureIndex == 0) return null;
            lock (_sync)
            {
                byte[] pkt = new byte[20];
                pkt[0] = 0x11;
                pkt[1] = dev.Slot;
                pkt[2] = featureIndex;
                pkt[3] = (byte)(((fn & 0x0F) << 4) | 0x0A);
                if (args != null)
                {
                    Array.Copy(args, 0, pkt, 4, Math.Min(args.Length, 16));
                }

                SafeFileHandle h = GetOrOpenHandle(dev.InterfacePath);
                byte[] resp = (h != null) ? ExchangeOnHandle(h, pkt, 450) : null;
                if (resp == null)
                {
                    SafeFileHandle stale;
                    if (_handles.TryGetValue(dev.InterfacePath, out stale))
                    {
                        _handles.Remove(dev.InterfacePath);
                        if (stale != null) stale.Dispose();
                    }
                    h = GetOrOpenHandle(dev.InterfacePath);
                    if (h != null)
                    {
                        resp = ExchangeOnHandle(h, pkt, 450);
                    }
                }
                return resp;
            }
        }

        private byte[] ExchangeOnHandle(SafeFileHandle h, byte[] req, int timeoutMs)
        {
            byte[] wbuf = new byte[20];
            Array.Copy(req, wbuf, Math.Min(req.Length, 20));
            IntPtr wev = CreateEvent(IntPtr.Zero, true, false, null);
            IntPtr rev = CreateEvent(IntPtr.Zero, true, false, null);
            try
            {
                var wov = new NativeOverlapped();
                wov.EventHandle = wev;
                uint written;
                if (!WriteFile(h, wbuf, 20, out written, ref wov))
                {
                    if (Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                    {
                        if (WaitForSingleObject(wev, 350) != 0)
                        {
                            CancelIoEx(h, IntPtr.Zero);
                            return null;
                        }
                        GetOverlappedResult(h, ref wov, out written, false);
                    }
                    else
                    {
                        return null;
                    }
                }

                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    byte[] rbuf = new byte[20];
                    var rov = new NativeOverlapped();
                    rov.EventHandle = rev;
                    uint read;
                    if (!ReadFile(h, rbuf, 20, out read, ref rov))
                    {
                        if (Marshal.GetLastWin32Error() == ERROR_IO_PENDING)
                        {
                            uint waitMs = (uint)Math.Max(20, timeoutMs - (int)sw.ElapsedMilliseconds);
                            if (WaitForSingleObject(rev, waitMs) == 0)
                            {
                                GetOverlappedResult(h, ref rov, out read, false);
                            }
                            else
                            {
                                CancelIoEx(h, IntPtr.Zero);
                                return null;
                            }
                        }
                        else
                        {
                            return null;
                        }
                    }

                    if (rbuf[1] == req[1] &&
                        ((rbuf[2] == req[2] && (rbuf[3] & 0x0F) == (req[3] & 0x0F)) ||
                         (rbuf[2] == 0xFF && rbuf[3] == req[2]) ||
                         rbuf[2] == 0x8F))
                    {
                        return rbuf;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (wev != IntPtr.Zero) CloseHandle(wev);
                if (rev != IntPtr.Zero) CloseHandle(rev);
            }
        }

        private static bool IsSuccess(byte[] resp)
        {
            return resp != null && resp[2] != 0xFF && resp[2] != 0x8F;
        }

        public int? GetBattery(MxDevice dev)
        {
            if (dev == null || dev.FeatureBattery == 0) return null;
            byte[] resp = SendCommand(dev, dev.FeatureBattery, 1);
            if (!IsSuccess(resp)) return null;
            return (int)resp[4];
        }

        public int? GetDpi()
        {
            if (Mouse == null || Mouse.FeatureDpi == 0) return null;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureDpi, 2, 0x00);
            if (!IsSuccess(resp)) return null;
            return (resp[5] << 8) | resp[6];
        }

        public bool SetDpi(int dpi)
        {
            if (Mouse == null || Mouse.FeatureDpi == 0) return false;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureDpi, 3, 0x00, (byte)(dpi >> 8), (byte)(dpi & 0xFF));
            return IsSuccess(resp);
        }

        public bool GetSmartShift(out byte wheelMode, out byte autoDisengage)
        {
            wheelMode = 0;
            autoDisengage = 0;
            if (Mouse == null || Mouse.FeatureSmartShift == 0) return false;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureSmartShift, 0);
            if (!IsSuccess(resp)) return false;
            wheelMode = resp[4];
            autoDisengage = resp[5];
            return true;
        }

        public bool SetSmartShift(byte wheelMode, byte autoDisengage)
        {
            if (Mouse == null || Mouse.FeatureSmartShift == 0) return false;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureSmartShift, 1, wheelMode, autoDisengage, 0x00);
            return IsSuccess(resp);
        }

        public bool GetHapticLevel(out bool enabled, out int level)
        {
            enabled = true;
            level = 60;
            if (Mouse == null || Mouse.FeatureHaptic == 0) return false;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureHaptic, 1);
            if (!IsSuccess(resp)) return false;
            enabled = resp[4] != 0;
            level = resp[5];
            return true;
        }

        public bool SetHapticLevel(bool enabled, int level)
        {
            if (Mouse == null || Mouse.FeatureHaptic == 0) return false;
            if (level < 0) level = 0;
            if (level > 100) level = 100;
            byte[] resp = SendCommand(Mouse, Mouse.FeatureHaptic, 2, (byte)(enabled ? 1 : 0), (byte)level);
            return IsSuccess(resp);
        }

        public bool PlayWaveform(byte waveformId, out string error)
        {
            error = null;
            if (Mouse == null || Mouse.FeatureHaptic == 0)
            {
                error = "MX Master 4 haptic feature not available (sleeping or disconnected).";
                return false;
            }
            byte[] resp = SendCommand(Mouse, Mouse.FeatureHaptic, 4, waveformId);
            if (resp == null)
            {
                error = "No response from mouse (may be asleep).";
                return false;
            }
            if (resp[2] == 0xFF || resp[2] == 0x8F)
            {
                error = string.Format("HID++ error 0x{0:X2} playing waveform 0x{1:X2}.", resp[5], waveformId);
                return false;
            }
            return true;
        }

        public bool PlayWaveformByName(string nameOrHex, out string resolvedName, out string error)
        {
            resolvedName = nameOrHex;
            error = null;
            if (string.IsNullOrEmpty(nameOrHex))
            {
                error = "Missing waveform name.";
                return false;
            }
            string needle = nameOrHex.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
            foreach (HapticWaveform wf in Waveforms)
            {
                if (wf.Key == needle || wf.DisplayName.ToLowerInvariant().Replace(" ", "_") == needle)
                {
                    resolvedName = wf.Key;
                    return PlayWaveform(wf.Id, out error);
                }
            }

            byte hexId;
            string hexStr = needle.StartsWith("0x") ? needle.Substring(2) : needle;
            if (byte.TryParse(hexStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hexId))
            {
                resolvedName = string.Format("0x{0:X2}", hexId);
                return PlayWaveform(hexId, out error);
            }

            error = string.Format("Unknown waveform '{0}'.", nameOrHex);
            return false;
        }

        public bool GetFnInversion(out bool standardFKeys)
        {
            standardFKeys = false;
            if (Keyboard == null || Keyboard.FeatureFnInversion == 0) return false;
            byte[] resp;
            if (Keyboard.FnInversionFeatureId == 0x40A3)
            {
                resp = SendCommand(Keyboard, Keyboard.FeatureFnInversion, 0, 0xFF);
                if (!IsSuccess(resp)) return false;
                standardFKeys = resp[5] != 0;
                return true;
            }
            resp = SendCommand(Keyboard, Keyboard.FeatureFnInversion, 0);
            if (!IsSuccess(resp)) return false;
            standardFKeys = resp[4] != 0;
            return true;
        }

        public bool SetFnInversion(bool standardFKeys)
        {
            if (Keyboard == null || Keyboard.FeatureFnInversion == 0) return false;
            byte val = (byte)(standardFKeys ? 1 : 0);
            byte[] resp = (Keyboard.FnInversionFeatureId == 0x40A3)
                ? SendCommand(Keyboard, Keyboard.FeatureFnInversion, 1, 0xFF, val)
                : SendCommand(Keyboard, Keyboard.FeatureFnInversion, 1, val);
            return IsSuccess(resp);
        }

        public bool GetBacklight(out bool enabled)
        {
            enabled = true;
            if (Keyboard == null || Keyboard.FeatureBacklight == 0) return false;
            byte[] resp = SendCommand(Keyboard, Keyboard.FeatureBacklight, 0);
            if (!IsSuccess(resp)) return false;
            enabled = (resp[4] & 0x01) != 0;
            return true;
        }

        public bool SetBacklight(bool enabled)
        {
            if (Keyboard == null || Keyboard.FeatureBacklight == 0) return false;
            byte[] cur = SendCommand(Keyboard, Keyboard.FeatureBacklight, 0);
            byte opt = IsSuccess(cur) ? cur[5] : (byte)0x00;
            byte enByte = IsSuccess(cur)
                ? (enabled ? (byte)(cur[4] | 0x01) : (byte)(cur[4] & 0xFE))
                : (byte)(enabled ? 0x01 : 0x00);
            byte[] resp = SendCommand(Keyboard, Keyboard.FeatureBacklight, 1, enByte, opt);
            return IsSuccess(resp);
        }

        public bool SwitchHost(MxDevice dev, int channelOneBased)
        {
            if (dev == null || dev.FeatureChangeHost == 0) return false;
            if (channelOneBased < 1 || channelOneBased > 3) return false;
            byte[] resp = SendCommand(dev, dev.FeatureChangeHost, 1, (byte)(channelOneBased - 1));
            return IsSuccess(resp);
        }

        private void CloseHandlesInternal()
        {
            foreach (SafeFileHandle h in _handles.Values)
            {
                if (h != null && !h.IsClosed)
                {
                    h.Dispose();
                }
            }
            _handles.Clear();
        }

        public void Dispose()
        {
            lock (_sync)
            {
                CloseHandlesInternal();
            }
        }
    }
}
