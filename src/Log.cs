using System;
using System.IO;
using System.Text;

namespace TarkovMiniMap
{
    /// <summary>Tiny append-only diagnostic log (minimap.log next to the exe).</summary>
    public static class Log
    {
        static readonly object Sync = new object();
        public static string FilePath;
        public static bool Enabled = true;

        public static void Write(string message)
        {
            if (!Enabled || string.IsNullOrEmpty(FilePath)) return;
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + message + "\r\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        public static void Trim(int keepLines = 400)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                if (lines.Length <= keepLines) return;
                var sb = new StringBuilder();
                for (int i = lines.Length - keepLines; i < lines.Length; i++) sb.AppendLine(lines[i]);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
