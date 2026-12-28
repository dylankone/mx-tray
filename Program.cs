using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MXTray
{
    public static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        private const int ATTACH_PARENT_PROCESS = -1;

        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                return RunCli(string.Join(" ", args));
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\MXTraySingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                try
                {
                    Application.Run(new TrayApp(appDir));
                }
                catch (Exception ex)
                {
                    try
                    {
                        File.WriteAllText(Path.Combine(appDir, "mxtray_crash.log"), ex.ToString());
                    }
                    catch
                    {
                    }
                    return 1;
                }
            }
            return 0;
        }

        private static int RunCli(string cmdLine)
        {
            if (cmdLine.Trim().Equals("help", StringComparison.OrdinalIgnoreCase) ||
                cmdLine.Trim().Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                cmdLine.Trim().Equals("-h", StringComparison.OrdinalIgnoreCase))
            {
                PrintHelp();
                return 0;
            }

            try
            {
                using (var client = new NamedPipeClientStream(".", TrayApp.PipeName, PipeDirection.InOut))
                {
                    client.Connect(500);
                    using (var writer = new StreamWriter(client, Encoding.UTF8, 1024, true))
                    using (var reader = new StreamReader(client, Encoding.UTF8, false, 1024, true))
                    {
                        writer.WriteLine(cmdLine);
                        writer.Flush();
                        string resp = reader.ReadLine();
                        Console.WriteLine(resp ?? "OK");
                        return (resp != null && resp.StartsWith("ERR")) ? 1 : 0;
                    }
                }
            }
            catch
            {
            }

            using (var hid = new HidppClient())
            {
                hid.Discover();
                string[] parts = cmdLine.Trim().Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                string cmd = parts[0].ToLowerInvariant();
                string arg = parts.Length > 1 ? parts[1].Trim() : "";

                if (cmd == "status")
                {
                    string m = hid.Mouse != null
                        ? string.Format("{0} ({1}%, {2} DPI)", hid.Mouse.Name ?? "Mouse", hid.GetBattery(hid.Mouse), hid.GetDpi())
                        : "Not detected";
                    string k = hid.Keyboard != null
                        ? string.Format("{0} ({1}%)", hid.Keyboard.Name ?? "Keyboard", hid.GetBattery(hid.Keyboard))
                        : "Not detected";
                    Console.WriteLine(string.Format("Tray=NotRunning | Mouse={0} | Keyboard={1}", m, k));
                    return 0;
                }
                if (cmd == "buzz")
                {
                    string resolved, err;
                    if (hid.PlayWaveformByName(arg, out resolved, out err))
                    {
                        Console.WriteLine("OK Played " + resolved);
                        return 0;
                    }
                    Console.WriteLine("ERR " + err);
                    return 1;
                }
                if (cmd == "dpi")
                {
                    int dpi;
                    if (int.TryParse(arg, out dpi) && hid.SetDpi(dpi))
                    {
                        Console.WriteLine("OK DPI=" + dpi);
                        return 0;
                    }
                    Console.WriteLine("ERR Failed to set DPI");
                    return 1;
                }
                if (cmd == "fn")
                {
                    bool std = arg.Equals("standard", StringComparison.OrdinalIgnoreCase);
                    if (hid.SetFnInversion(std))
                    {
                        Console.WriteLine("OK FnKeys=" + (std ? "Standard" : "Media"));
                        return 0;
                    }
                    Console.WriteLine("ERR Keyboard not detected or failed");
                    return 1;
                }
                if (cmd == "backlight")
                {
                    bool on = arg.Equals("on", StringComparison.OrdinalIgnoreCase);
                    if (hid.SetBacklight(on))
                    {
                        Console.WriteLine("OK Backlight=" + (on ? "On" : "Off"));
                        return 0;
                    }
                    Console.WriteLine("ERR Keyboard not detected or failed");
                    return 1;
                }

                Console.WriteLine("ERR Start MXTray.exe first or use: status | buzz <name> | dpi <val> | fn <standard|media> | backlight <on|off>");
                return 1;
            }
        }

        private static void PrintHelp()
        {
            Console.WriteLine("MXTray — Lightweight HID++ tray & CLI for MX Master 4 + MX Keys");
            Console.WriteLine("  MXTray.exe                      Launch tray app");
            Console.WriteLine("  MXTray.exe status               Show live mouse & keyboard status");
            Console.WriteLine("  MXTray.exe buzz <name|0xID>     Play haptic waveform (e.g. subtle_collision, completed, knock)");
            Console.WriteLine("  MXTray.exe gaming | work        Switch Gaming <-> Workstation profile");
            Console.WriteLine("  MXTray.exe toggle               Toggle Gaming <-> Workstation profile");
            Console.WriteLine("  MXTray.exe dpi <value>          Set mouse DPI (200..8000)");
            Console.WriteLine("  MXTray.exe fn <standard|media>  Switch MX Keys F1-F12 vs Media keys");
            Console.WriteLine("  MXTray.exe backlight <on|off>   Toggle MX Keys backlight");
            Console.WriteLine("  MXTray.exe haptic <off|low|med|high|0..100>");
            Console.WriteLine("  MXTray.exe reconnect            Rescan Logi Bolt devices");
        }
    }
}
