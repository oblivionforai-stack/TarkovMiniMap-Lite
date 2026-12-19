using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace TarkovMiniMap
{
    /// <summary>Simple ini-style settings stored next to the exe.</summary>
    public sealed class Config
    {
        public string ScreenshotsDir = "";
        public string LogsDir = "";
        public int SizePercent = 18;
        public int Opacity = 80;
        public float Zoom = 0.35f;
        public bool RotateWithHeading = false;
        public bool ShowOnlyInGame = false;
        public bool AutoDetectMap = true;
        public string Language = UiText.SystemDefault;
        public bool Locked = false;
        public bool ShowQuests = false;
        public bool ShowLabels = true;
        public bool ShowExtractNames = true;
        public bool Debug = false;
        public string ForcedMap = "";
        public string LastMap = "";
        public int X = int.MinValue;
        public int Y = int.MinValue;

        public static string DefaultScreenshotDir
        {
            get
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(docs, "Escape from Tarkov", "Screenshots");
            }
        }

        /// <summary>
        /// Find the folder that actually holds EFT session logs. The install can move (Steam library),
        /// and both EFT and EFT:Arena register under "Escape from Tarkov", so candidates are scored:
        /// newest log_* folder that contains *application*.log wins, most recent first.
        /// </summary>
        public static string DetectLogsDir()
        {
            var roots = new List<string>();

            string procDir = GameDirFromProcess();
            if (procDir != null) roots.Add(procDir);

            string[] uninstallRoots =
            {
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (string root in uninstallRoots)
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(root))
                    {
                        if (k == null) continue;
                        foreach (string sub in k.GetSubKeyNames())
                        {
                            using (RegistryKey p = k.OpenSubKey(sub))
                            {
                                if (p == null) continue;
                                string name = (p.GetValue("DisplayName") as string) ?? "";
                                string loc = (p.GetValue("InstallLocation") as string) ?? "";
                                if (name.IndexOf("Tarkov", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    loc.IndexOf("Tarkov", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                if (name.IndexOf("Arena", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    loc.IndexOf("jjc", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                if (loc.Length > 0 && !roots.Contains(loc)) roots.Add(loc);
                            }
                        }
                    }
                }
                catch { }
            }

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf))
            {
                string s = Path.Combine(pf, "Steam", "steamapps", "common", "Escape from Tarkov");
                if (!roots.Contains(s)) roots.Add(s);
            }
            foreach (char dr in "CDEFGH")
            {
                string drive = dr + ":\\";
                if (!Directory.Exists(drive)) continue;
                foreach (string sub in new[] { "steam", "Steam", "SteamLibrary", "SteamGames", "Games" })
                {
                    string s = Path.Combine(drive, sub, "steamapps", "common", "Escape from Tarkov");
                    if (!roots.Contains(s)) roots.Add(s);
                }
            }

            string best = null;
            long bestScore = long.MinValue;
            foreach (string g in roots)
            {
                foreach (string cand in CandidateLogDirs(g))
                {
                    long score = ScoreLogDir(cand);
                    if (score > bestScore) { bestScore = score; best = cand; }
                }
            }
            if (bestScore <= 0) return null;
            return best;
        }

        static string GameDirFromProcess()
        {
            try
            {
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("EscapeFromTarkov"))
                {
                    try
                    {
                        string f = p.MainModule.FileName;
                        if (!string.IsNullOrEmpty(f)) return Path.GetDirectoryName(f);
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        static List<string> CandidateLogDirs(string gameDir)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(gameDir)) return list;
            list.Add(Path.Combine(gameDir, "Logs"));
            list.Add(Path.Combine(gameDir, "build", "Logs"));
            try
            {
                foreach (string sub in Directory.GetDirectories(gameDir))
                {
                    if (string.Equals(Path.GetFileName(sub), "build", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(Path.Combine(sub, "Logs"));
                }
            }
            catch { }
            return list;
        }

        static long ScoreLogDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return long.MinValue;
                DirectoryInfo best = null;
                foreach (DirectoryInfo d in new DirectoryInfo(dir).GetDirectories("log_*"))
                    if (best == null || d.LastWriteTimeUtc > best.LastWriteTimeUtc) best = d;
                if (best == null) return 0;
                bool hasApp = false;
                string appFile = null;
                foreach (FileInfo f in best.GetFiles("*.log"))
                    if (f.Name.IndexOf("application", StringComparison.OrdinalIgnoreCase) >= 0) { hasApp = true; appFile = f.FullName; break; }
                long score = best.LastWriteTimeUtc.Ticks;
                if (!hasApp) score -= TimeSpan.TicksPerDay * 400;   // EFT:Arena logs / foreign folders
                else if (HasMapLines(appFile)) score += TimeSpan.TicksPerDay * 200;  // definitely the main game
                string parent = Path.GetDirectoryName(dir.TrimEnd('\\'));
                if (parent != null && File.Exists(Path.Combine(parent, "EscapeFromTarkov.exe")))
                    score += TimeSpan.TicksPerDay * 30;
                return score;
            }
            catch { return long.MinValue; }
        }

        /// <summary>Reads the tail of an application log and looks for a map-loading line.</summary>
        static bool HasMapLines(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 262144);
                    fs.Seek(start, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - start];
                    int n = fs.Read(buf, 0, buf.Length);
                    string s = Encoding.UTF8.GetString(buf, 0, n);
                    return s.IndexOf("scene preset path:maps/", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        public static Config Load(string path)
        {
            var c = new Config();
            var lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8) : new string[0];
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                switch (k.ToLowerInvariant())
                {
                    case "screenshotsdir": c.ScreenshotsDir = v; break;
                    case "logsdir": c.LogsDir = v; break;
                    case "sizepercent": c.SizePercent = ParseIntRange(v, c.SizePercent, 5, 100, k); break;
                    case "opacity": c.Opacity = ParseIntRange(v, c.Opacity, 0, 100, k); break;
                    case "zoom": c.Zoom = ParseFloatRange(v, c.Zoom, 0.1f, 10f, k); break;
                    case "rotatewithheading": c.RotateWithHeading = ParseBool(v, c.RotateWithHeading); break;
                    case "showonlyingame": c.ShowOnlyInGame = ParseBool(v, c.ShowOnlyInGame); break;
                    case "language": c.Language = UiText.Normalize(v); break;
                    case "autodetectmap": c.AutoDetectMap = ParseBool(v, c.AutoDetectMap); break;
                    case "locked": c.Locked = ParseBool(v, c.Locked); break;
                    case "showquests": c.ShowQuests = ParseBool(v, c.ShowQuests); break;
                    case "showlabels": c.ShowLabels = ParseBool(v, c.ShowLabels); break;
                    case "showextractnames": c.ShowExtractNames = ParseBool(v, c.ShowExtractNames); break;
                    case "debug": c.Debug = ParseBool(v, c.Debug); break;
                    case "forcedmap": c.ForcedMap = v; break;
                    case "lastmap": c.LastMap = v; break;
                    case "x": c.X = ParseInt(v, c.X); break;
                    case "y": c.Y = ParseInt(v, c.Y); break;
                }
            }
            if (string.IsNullOrEmpty(c.ScreenshotsDir)) c.ScreenshotsDir = DefaultScreenshotDir;
            if (c.AutoDetectMap && (string.IsNullOrEmpty(c.LogsDir) || !Directory.Exists(c.LogsDir)))
            {
                string resolved = DetectLogsDir();
                if (resolved != null) c.LogsDir = resolved;
            }
            return c;
        }

        public void Save(string path)
        {
            string temp = null;
            try
            {
                NormalizeNumbers();
                string fullPath = Path.GetFullPath(path);
                string directory = Path.GetDirectoryName(fullPath);
                temp = Path.Combine(directory, Path.GetFileName(fullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
                var sb = new StringBuilder();
                sb.AppendLine("# TarkovMiniMap settings");
                sb.AppendLine("ScreenshotsDir=" + ScreenshotsDir);
                sb.AppendLine("LogsDir=" + LogsDir);
                sb.AppendLine("Language=" + UiText.Normalize(Language));
                sb.AppendLine("SizePercent=" + SizePercent.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Opacity=" + Opacity.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Zoom=" + Zoom.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RotateWithHeading=" + (RotateWithHeading ? "1" : "0"));
                sb.AppendLine("ShowOnlyInGame=" + (ShowOnlyInGame ? "1" : "0"));
                sb.AppendLine("AutoDetectMap=" + (AutoDetectMap ? "1" : "0"));
                sb.AppendLine("Locked=" + (Locked ? "1" : "0"));
                sb.AppendLine("ShowQuests=" + (ShowQuests ? "1" : "0"));
                sb.AppendLine("ShowLabels=" + (ShowLabels ? "1" : "0"));
                sb.AppendLine("ShowExtractNames=" + (ShowExtractNames ? "1" : "0"));
                sb.AppendLine("Debug=" + (Debug ? "1" : "0"));
                sb.AppendLine("ForcedMap=" + ForcedMap);
                sb.AppendLine("LastMap=" + LastMap);
                sb.AppendLine("X=" + (X == int.MinValue ? "" : X.ToString(CultureInfo.InvariantCulture)));
                sb.AppendLine("Y=" + (Y == int.MinValue ? "" : Y.ToString(CultureInfo.InvariantCulture)));
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(fullPath)) File.Replace(temp, fullPath, null);
                else File.Move(temp, fullPath);
                temp = null;
            }
            catch (Exception ex)
            {
                Log.Write("config save failed: " + ex.Message);
                if (temp != null)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (Exception cleanupEx) { Log.Write("config temp cleanup failed: " + cleanupEx.Message); }
                }
            }
        }

        void NormalizeNumbers()
        {
            if (SizePercent < 5 || SizePercent > 100)
            {
                Log.Write("invalid SizePercent; using default");
                SizePercent = 20;
            }
            if (Opacity < 0 || Opacity > 100)
            {
                Log.Write("invalid Opacity; using default");
                Opacity = 70;
            }
            if (float.IsNaN(Zoom) || float.IsInfinity(Zoom) || Zoom < 0.1f || Zoom > 10f)
            {
                Log.Write("invalid Zoom; using default");
                Zoom = 1.5f;
            }
        }

        static int ParseInt(string s, int d) { int r; return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : d; }
        static int ParseIntRange(string s, int d, int min, int max, string key)
        {
            int r;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) && r >= min && r <= max) return r;
            Log.Write("invalid config value " + key + "; using default");
            return d;
        }
        static float ParseFloatRange(string s, float d, float min, float max, string key)
        {
            float r;
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out r) &&
                !float.IsNaN(r) && !float.IsInfinity(r) && r >= min && r <= max) return r;
            Log.Write("invalid config value " + key + "; using default");
            return d;
        }
        static bool ParseBool(string s, bool d)
        {
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return d;
        }
    }

    public sealed class MapEntry
    {
        public string Key;
        public string Name;
        public string Png;
        public int W;
        public int H;
        // image = A * (x,z) + offset, in PNG pixels
        public float A11, A12, A13, A21, A22, A23;
        public Bitmap Image;

        public PointF ToImage(double x, double z)
        {
            return new PointF(
                (float)(A11 * x + A12 * z + A13),
                (float)(A21 * x + A22 * z + A23));
        }
    }

    public sealed class MapSet
    {
        public readonly List<MapEntry> Maps = new List<MapEntry>();
        readonly Dictionary<string, MapEntry> _byKey = new Dictionary<string, MapEntry>(StringComparer.OrdinalIgnoreCase);
        public string BaseDir;

        public static MapSet Load(string baseDir)
        {
            string root = Path.GetFullPath(baseDir);
            string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var set = new MapSet { BaseDir = root };
            string file = Path.Combine(root, "maps.txt");
            if (!File.Exists(file)) throw new FileNotFoundException("maps.txt not found next to the exe", file);
            string[] lines;
            try { lines = File.ReadAllLines(file, Encoding.UTF8); }
            catch (Exception ex)
            {
                Log.Write("maps.txt read failed: " + ex.Message);
                return set;
            }
            for (int lineNumber = 0; lineNumber < lines.Length; lineNumber++)
            {
                string line = lines[lineNumber].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('|');
                if (f.Length < 11)
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: expected 11 fields");
                    continue;
                }
                string key = f[0].Trim();
                string name = f[1].Trim();
                string relativePng = f[2].Trim();
                if (key.Length == 0 || name.Length == 0 || relativePng.Length == 0)
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: empty key/name/image");
                    continue;
                }
                if (Path.IsPathRooted(relativePng))
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: rooted image path");
                    continue;
                }

                string png;
                try
                {
                    png = Path.GetFullPath(Path.Combine(root, relativePng.Replace('/', Path.DirectorySeparatorChar)));
                    if (!png.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: image path escapes data directory");
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: invalid image path (" + ex.Message + ")");
                    continue;
                }

                int width, height;
                float a11, a12, a13, a21, a22, a23;
                if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out width) || width <= 0 || width > 100000 ||
                    !int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out height) || height <= 0 || height > 100000 ||
                    !float.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out a11) ||
                    !float.TryParse(f[6], NumberStyles.Float, CultureInfo.InvariantCulture, out a12) ||
                    !float.TryParse(f[7], NumberStyles.Float, CultureInfo.InvariantCulture, out a13) ||
                    !float.TryParse(f[8], NumberStyles.Float, CultureInfo.InvariantCulture, out a21) ||
                    !float.TryParse(f[9], NumberStyles.Float, CultureInfo.InvariantCulture, out a22) ||
                    !float.TryParse(f[10], NumberStyles.Float, CultureInfo.InvariantCulture, out a23) ||
                    float.IsNaN(a11) || float.IsInfinity(a11) || float.IsNaN(a12) || float.IsInfinity(a12) ||
                    float.IsNaN(a13) || float.IsInfinity(a13) || float.IsNaN(a21) || float.IsInfinity(a21) ||
                    float.IsNaN(a22) || float.IsInfinity(a22) || float.IsNaN(a23) || float.IsInfinity(a23))
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: invalid dimensions or matrix values");
                    continue;
                }
                double determinant = (double)a11 * a22 - (double)a12 * a21;
                if (double.IsNaN(determinant) || double.IsInfinity(determinant) || determinant == 0d)
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: singular affine matrix");
                    continue;
                }
                if (set._byKey.ContainsKey(key))
                {
                    Log.Write("maps.txt line " + (lineNumber + 1) + " skipped: duplicate map key " + key);
                    continue;
                }

                var m = new MapEntry
                {
                    Key = key,
                    Name = name,
                    Png = png,
                    W = width,
                    H = height,
                    A11 = a11,
                    A12 = a12,
                    A13 = a13,
                    A21 = a21,
                    A22 = a22,
                    A23 = a23,
                };
                set.Maps.Add(m);
                set._byKey.Add(m.Key, m);
            }
            return set;
        }

        public MapEntry Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            MapEntry m;
            return _byKey.TryGetValue(key, out m) ? m : null;
        }
    }

    /// <summary>Parses an EFT screenshot filename into position + heading.</summary>
    public static class ShotName
    {
        public struct Shot
        {
            public double X, Z;
            public double Qx, Qy, Qz, Qw;
        }

        public static bool TryParse(string fileName, out Shot shot)
        {
            shot = default(Shot);
            if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
            int a = fileName.IndexOf('_', fileName.LastIndexOf(']') + 1);
            if (a < 0) return false;
            int b = fileName.IndexOf('_', a + 1);
            if (b < 0) return false;
            int c = fileName.IndexOf('_', b + 1);
            if (c < 0) return false;
            string[] p = fileName.Substring(a + 1, b - a - 1).Split(',');
            string[] q = fileName.Substring(b + 1, c - b - 1).Split(',');
            double y;
            if (p.Length != 3 || q.Length != 4 ||
                !Number(p[0], out shot.X) || !Number(p[1], out y) || !Number(p[2], out shot.Z) ||
                !Number(q[0], out shot.Qx) || !Number(q[1], out shot.Qy) ||
                !Number(q[2], out shot.Qz) || !Number(q[3], out shot.Qw)) return false;
            double length2 = shot.Qx * shot.Qx + shot.Qy * shot.Qy + shot.Qz * shot.Qz + shot.Qw * shot.Qw;
            return length2 > 0.8 && length2 < 1.2;
        }

        static bool Number(string s, out double value)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && Math.Abs(value) < 1000000;
        }

        /// <summary>Unity-style yaw (degrees) from a quaternion: 0 = +Z, 90 = +X.</summary>
        public static double YawDeg(Shot shot)
        {
            double w = shot.Qw, x = shot.Qx, y = shot.Qy, z = shot.Qz;
            double siny = 2.0 * (w * y + x * z);
            // Project the rotated +Z vector onto the horizontal XZ plane.
            double cosy = w * w + z * z - x * x - y * y;
            return Math.Atan2(siny, cosy) * 180.0 / Math.PI;
        }
    }

    public sealed class Marker
    {
        public string MapKey;
        public string Kind;
        public float X, Z;
        public string Label;
        public Color Color;
    }

    public static class MarkerFile
    {
        /// <summary>markers.txt lines: map|kind|x|z|label   (kind: extract / quest / loot / other)</summary>
        public static List<Marker> Load(string path)
        {
            var list = new List<Marker>();
            if (!File.Exists(path)) return list;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('|');
                if (f.Length < 4) continue;
                float x, z;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) continue;
                if (!float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                string kind = f[1].Trim().ToLowerInvariant();
                Color color;
                switch (kind)
                {
                    case "extract": color = Color.FromArgb(255, 110, 240, 150); break;
                    case "transit": color = Color.FromArgb(255, 190, 140, 255); break;
                    case "quest": color = Color.FromArgb(255, 255, 209, 102); break;
                    case "loot": color = Color.FromArgb(255, 150, 180, 255); break;
                    default: color = Color.FromArgb(255, 220, 220, 220); break;
                }
                list.Add(new Marker
                {
                    MapKey = f[0].Trim(),
                    Kind = kind,
                    X = x,
                    Z = z,
                    Label = f.Length > 4 ? f[4].Trim() : "",
                    Color = color,
                });
            }
            return list;
        }
    }

    public sealed class LabelItem
    {
        public string MapKey;
        public float X, Z;
        public string Text;
    }

    public sealed class QuestPoint
    {
        public string TaskId;
        public string MapKey;
        public float X, Z;
    }

    public static class LabelFile
    {
        /// <summary>labels.txt lines: map|x|z|name</summary>
        public static List<LabelItem> Load(string path)
        {
            var list = new List<LabelItem>();
            if (!File.Exists(path)) return list;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('|');
                if (f.Length < 4) continue;
                float x, z;
                if (!float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                list.Add(new LabelItem { MapKey = f[0].Trim(), X = x, Z = z, Text = f[3].Trim() });
            }
            return list;
        }
    }

    public static class QuestFile
    {
        /// <summary>quests.txt lines: taskId|map|x|z</summary>
        public static List<QuestPoint> Load(string path)
        {
            var list = new List<QuestPoint>();
            if (!File.Exists(path)) return list;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('|');
                if (f.Length < 4) continue;
                float x, z;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) continue;
                if (!float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                list.Add(new QuestPoint { TaskId = f[0].Trim(), MapKey = f[1].Trim(), X = x, Z = z });
            }
            return list;
        }
    }

    public static class Native
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }
}
