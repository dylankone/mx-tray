using System;
using System.IO;
using System.Web.Script.Serialization;

namespace MXTray
{
    public class MxConfig
    {
        public int GamingDpi { get; set; }
        public int WorkDpi { get; set; }
        public int[] DpiSteps { get; set; }
        public int WorkSmartShiftThreshold { get; set; }
        public bool AutoSwitchFnKeysWithMode { get; set; }
        public bool HapticEnabled { get; set; }
        public int HapticLevel { get; set; }
        public bool ClipboardTickEnabled { get; set; }
        public bool MonitorEdgeTickEnabled { get; set; }
        public bool CapsLockTickEnabled { get; set; }
        public bool PowerChangeCueEnabled { get; set; }
        public bool LowBatteryAlertEnabled { get; set; }

        public MxConfig()
        {
            GamingDpi = 1600;
            WorkDpi = 1000;
            DpiSteps = new int[] { 800, 1000, 1600, 2400, 3200 };
            WorkSmartShiftThreshold = 32;
            AutoSwitchFnKeysWithMode = true;
            HapticEnabled = true;
            HapticLevel = 60;
            ClipboardTickEnabled = true;
            MonitorEdgeTickEnabled = true;
            CapsLockTickEnabled = true;
            PowerChangeCueEnabled = true;
            LowBatteryAlertEnabled = true;
        }

        public static MxConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var ser = new JavaScriptSerializer();
                    MxConfig cfg = ser.Deserialize<MxConfig>(json);
                    if (cfg != null)
                    {
                        if (cfg.DpiSteps == null || cfg.DpiSteps.Length == 0)
                        {
                            cfg.DpiSteps = new int[] { 800, 1000, 1600, 2400, 3200 };
                        }
                        if (cfg.GamingDpi < 200) cfg.GamingDpi = 1600;
                        if (cfg.WorkDpi < 200) cfg.WorkDpi = 1000;
                        if (cfg.HapticLevel < 0 || cfg.HapticLevel > 100) cfg.HapticLevel = 60;
                        if (cfg.WorkSmartShiftThreshold <= 0 || cfg.WorkSmartShiftThreshold > 255) cfg.WorkSmartShiftThreshold = 32;
                        return cfg;
                    }
                }
            }
            catch
            {
            }
            MxConfig def = new MxConfig();
            def.Save(path);
            return def;
        }

        public void Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var ser = new JavaScriptSerializer();
                File.WriteAllText(path, ser.Serialize(this));
            }
            catch
            {
            }
        }
    }
}
