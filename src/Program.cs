using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TarkovMiniMap
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string cfgPath = Path.Combine(exeDir, "minimap.ini");

            Log.FilePath = Path.Combine(exeDir, "minimap.log");
            Log.Enabled = false;
            Application.ThreadException += (s, e) => Log.Write("UI-EXCEPTION: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("CRASH: " + e.ExceptionObject);

            bool created;
            using (var mutex = new Mutex(true, "TarkovMiniMap.SingleInstance.v1", out created))
            {
                try
                {
                    Config cfg = Config.Load(cfgPath);
                    UiText.Apply(cfg.Language);
                    if (!created)
                    {
                        MessageBox.Show(UiText.Get("AlreadyRunning"), "Tarkov MiniMap Lite");
                        return;
                    }
                    Log.Enabled = cfg.Debug;
                    if (cfg.Debug) Log.Trim();
                    Log.Write("config: shots=" + cfg.ScreenshotsDir + " logs=" + cfg.LogsDir + " auto=" + cfg.AutoDetectMap + " forced=" + cfg.ForcedMap);
                    MapSet maps = MapSet.Load(exeDir);
                    if (maps.Maps.Count == 0) throw new InvalidDataException(UiText.Get("NoValidMaps"));
                    Log.Write("maps loaded: " + maps.Maps.Count);
                    Application.Run(new OverlayForm(cfg, maps, cfgPath));
                    Log.Write("=== exit normal ===");
                }
                catch (Exception ex)
                {
                    Log.Write("FATAL: " + ex);
                    MessageBox.Show(ex.ToString(), "Tarkov MiniMap", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    GC.KeepAlive(mutex);
                }
            }
        }
    }
}
