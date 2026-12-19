using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TarkovMiniMap
{
    /// <summary>Watches the screenshot folder and reports the newest position-bearing file.</summary>
    public sealed class ScreenshotWatcher : IDisposable
    {
        FileSystemWatcher _fsw;
        readonly System.ComponentModel.ISynchronizeInvoke _sync;
        readonly object _gate = new object();
        readonly HashSet<string> _pendingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Timer _pumpTimer;
        readonly Timer _retryTimer;
        string _dir;
        bool _dispatchPending;
        bool _rescanRequested;
        bool _watcherFailed;
        bool _disposed;
        bool _directoryMissingLogged;
        DateTime _lastReportedWriteUtc = DateTime.MinValue;
        string _lastReportedPath;
        public event Action<ShotName.Shot, string> ShotArrived;

        public ScreenshotWatcher(string dir, System.ComponentModel.ISynchronizeInvoke sync)
        {
            _sync = sync;
            _pumpTimer = new Timer { Interval = 25 };
            _pumpTimer.Tick += OnPumpTimer;
            _retryTimer = new Timer { Interval = 3000 };
            _retryTimer.Tick += OnRetryTimer;
            _retryTimer.Start();
            Start(dir);
        }

        public DateTime LastShotTime { get { return _lastReportedWriteUtc.ToLocalTime(); } }

        public void Start(string dir)
        {
            StopWatcher();
            _pumpTimer.Stop();
            _dispatchPending = false;
            _retryTimer.Interval = 3000;
            _dir = dir;
            lock (_gate)
            {
                _pendingPaths.Clear();
                _rescanRequested = false;
                _watcherFailed = false;
                _lastReportedWriteUtc = DateTime.MinValue;
                _lastReportedPath = null;
                _directoryMissingLogged = false;
            }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                Log.Write("watch dir missing: " + dir);
                return;
            }
            CreateWatcher();
        }

        void CreateWatcher()
        {
            StopWatcher();
            if (string.IsNullOrEmpty(_dir) || !Directory.Exists(_dir)) return;
            try
            {
                var watcher = new FileSystemWatcher(_dir)
                {
                    Filter = "*.png",
                    NotifyFilter = NotifyFilters.FileName,
                    IncludeSubdirectories = false,
                    InternalBufferSize = 16 * 1024,
                    EnableRaisingEvents = false,
                };
                watcher.Created += OnChanged;
                watcher.Renamed += OnRenamed;
                watcher.Error += OnError;
                _fsw = watcher;
                watcher.EnableRaisingEvents = true;
                _retryTimer.Interval = 30000;
                Log.Write("watching: " + _dir);
            }
            catch (Exception ex)
            {
                StopWatcher();
                Log.Write("watcher fail: " + ex.Message);
            }
        }

        void OnChanged(object sender, FileSystemEventArgs e) { if (sender == _fsw) RequestPump(e.FullPath, false); }
        void OnRenamed(object sender, RenamedEventArgs e) { if (sender == _fsw) RequestPump(e.FullPath, false); }

        void OnError(object sender, ErrorEventArgs e)
        {
            if (sender != _fsw) return;
            Exception ex = e.GetException();
            lock (_gate) _watcherFailed = true;
            Log.Write("watcher error; rescan/recovery scheduled: " + (ex == null ? "unknown" : ex.Message));
            RequestPump(null, true);
        }

        /// <summary>Coalesces filesystem notifications and schedules work on the UI thread.</summary>
        void RequestPump(string path, bool rescan)
        {
            bool post;
            lock (_gate)
            {
                if (_disposed) return;
                if (!string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
                    _pendingPaths.Add(path);
                if (rescan) _rescanRequested = true;
                post = !_dispatchPending;
                if (post) _dispatchPending = true;
            }
            if (!post) return;
            try
            {
                Control control = _sync as Control;
                if (control != null && !control.IsHandleCreated)
                {
                    // Early filesystem notifications can arrive before the form creates its handle.
                    // Leave the coalesced work queued; the UI retry timer will dispatch it safely.
                    lock (_gate) _dispatchPending = false;
                    return;
                }
                if (_sync != null && _sync.InvokeRequired)
                    _sync.BeginInvoke(new Action(ArmPumpTimer), null);
                else
                    ArmPumpTimer();
            }
            catch (Exception ex)
            {
                lock (_gate) _dispatchPending = false;
                Log.Write("watch dispatch fail: " + ex.Message);
            }
        }

        void ArmPumpTimer()
        {
            if (_disposed) return;
            _pumpTimer.Stop();
            _pumpTimer.Start();
        }

        void OnPumpTimer(object sender, EventArgs e)
        {
            _pumpTimer.Stop();
            string[] paths;
            bool rescan;
            bool recover;
            lock (_gate)
            {
                paths = new string[_pendingPaths.Count];
                _pendingPaths.CopyTo(paths);
                _pendingPaths.Clear();
                rescan = _rescanRequested;
                _rescanRequested = false;
                recover = _watcherFailed;
                _watcherFailed = false;
                _dispatchPending = false;
            }
            if (recover) { _retryTimer.Interval = 3000; CreateWatcher(); }
            if (rescan) Pump();
            else ProcessChangedPaths(paths);
        }

        void OnRetryTimer(object sender, EventArgs e)
        {
            if (_disposed) return;
            if (string.IsNullOrEmpty(_dir)) return;
            if (!Directory.Exists(_dir))
            {
                _retryTimer.Interval = 3000;
                StopWatcher();
                lock (_gate) _watcherFailed = false;
                if (!_directoryMissingLogged)
                {
                    Log.Write("watch dir unavailable; retrying: " + _dir);
                    _directoryMissingLogged = true;
                }
                return;
            }
            if (_directoryMissingLogged)
            {
                _directoryMissingLogged = false;
                Log.Write("watch dir restored: " + _dir);
                CreateWatcher();
                RequestPump(null, true);
                return;
            }
            bool needsRecovery;
            bool hasPending;
            lock (_gate)
            {
                needsRecovery = _watcherFailed || _fsw == null;
                hasPending = _pendingPaths.Count > 0 || _rescanRequested;
            }
            if (needsRecovery)
            {
                lock (_gate) _watcherFailed = false;
                CreateWatcher();
                RequestPump(null, true);
            }
            else if (hasPending)
                RequestPump(null, false);
        }

        void ProcessChangedPaths(string[] paths)
        {
            var candidates = new List<FileInfo>();
            foreach (string path in paths)
            {
                try { if (File.Exists(path)) candidates.Add(new FileInfo(path)); }
                catch { }
            }
            candidates.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            foreach (FileInfo file in candidates)
            {
                if (file.Exists && Report(file.Name, file.FullName, file.LastWriteTimeUtc)) return;
            }
        }

        /// <summary>Report the most recent screenshot that has coordinates (also used on startup/resync).</summary>
        public void Pump()
        {
            if (string.IsNullOrEmpty(_dir) || !Directory.Exists(_dir)) return;
            try
            {
                FileInfo newest = null;
                foreach (FileInfo file in new DirectoryInfo(_dir).EnumerateFiles("*.png"))
                {
                    if (newest != null && file.LastWriteTimeUtc <= newest.LastWriteTimeUtc) continue;
                    ShotName.Shot shot;
                    if (ShotName.TryParse(file.Name, out shot)) newest = file;
                }
                if (newest != null) Report(newest.Name, newest.FullName, newest.LastWriteTimeUtc);
            }
            catch (Exception ex) { Log.Write("screenshot rescan fail: " + ex.Message); }
        }

        bool Report(string name, string path, DateTime writeUtc)
        {
            ShotName.Shot shot;
            if (!ShotName.TryParse(name, out shot)) return false;
            if (writeUtc < _lastReportedWriteUtc ||
                (writeUtc == _lastReportedWriteUtc && string.Equals(path, _lastReportedPath, StringComparison.OrdinalIgnoreCase)))
                return false;
            _lastReportedWriteUtc = writeUtc;
            _lastReportedPath = path;
            Action<ShotName.Shot, string> h = ShotArrived;
            if (h != null) h(shot, path);
            return true;
        }

        void StopWatcher()
        {
            if (_fsw != null)
            {
                try { _fsw.EnableRaisingEvents = false; _fsw.Dispose(); } catch { }
                _fsw = null;
            }
        }

        public void Dispose()
        {
            lock (_gate) _disposed = true;
            _retryTimer.Stop();
            _pumpTimer.Stop();
            StopWatcher();
            _retryTimer.Dispose();
            _pumpTimer.Dispose();
        }
    }

    /// <summary>Tails the newest EFT application.log and reports the last loaded map bundle.</summary>
    public sealed class LogTailer : IDisposable
    {
        static readonly Regex SceneRx = new Regex(
            @"scene\s+preset\s+path:\s*maps[/\\](?<bundle>[A-Za-z0-9_-]+)\.bundle",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        static readonly Regex LocationRx = new Regex(@"\bLocation:\s*(?<id>[A-Za-z0-9_-]+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        static readonly Dictionary<string, string> Bundles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // EFT 1.x scene preset names (what the log actually says)
            { "city", "streets-of-tarkov" },
            { "city_1st_iteration", "streets-of-tarkov" },
            { "customs", "customs" },
            { "factory_day", "factory" },
            { "factory_night", "factory" },
            { "factory_event", "factory" },
            { "rezerv_base", "reserve" },
            { "shopping_mall", "interchange" },
            { "sandbox", "ground-zero" },
            { "sandbox_high", "ground-zero" },
            { "sandbox_start", "ground-zero" },
            { "woods", "woods" },
            { "shoreline", "shoreline" },
            { "lighthouse", "lighthouse" },
            { "terminal", "terminal" },
            { "laboratory_event", "" },
            { "laboratory", "" },
            { "labyrinth", "the-labyrinth" },
            // legacy raid codes (older clients / logs)
            { "bigmap", "customs" },
            { "interchange", "interchange" },
            { "factory4_day", "factory" },
            { "factory4_night", "factory" },
            { "rezervbase", "reserve" },
            { "tarkovstreets", "streets-of-tarkov" },
        };

        string _root;
        string _file;
        long _offset;
        readonly byte[] _buffer = new byte[16384], _line = new byte[16384];
        int _count;
        bool _discardFirstPartialLine;
        DateTime _fileCreatedUtc;
        public string LastBundle { get; private set; }
        public DateTime SceneTime { get; private set; }
        public long SceneNumber { get; private set; }
        public bool FoundFile { get { return _file != null; } }
        public bool Watching { get { return _watcher != null; } }
        public bool ReadFailed { get; private set; }
        readonly Timer _wake = new Timer { Interval = 110 };
        readonly Timer _fallback = new Timer { Interval = 2000 };
        Control _owner;
        Action _refresh;
        FileSystemWatcher _watcher;
        bool _rescan;
        DateTime _nextDiscovery;

        public LogTailer(string logsDir)
        {
            _root = logsDir;
            _wake.Tick += (s,e) => { _wake.Stop(); _refresh?.Invoke(); };
            _fallback.Tick += (s,e) =>
            {
                if (_watcher == null) Attach();
                _refresh?.Invoke();
            };
        }

        // All callbacks and file reads are serialized by the WinForms message pump.
        public void Monitor(string root, Control owner, Action refresh)
        {
            Stop();
            _root = root;
            Reset();
            if (refresh == null) return;
            _owner = owner;
            _refresh = refresh;
            Attach();
            _fallback.Start();
        }

        void Attach()
        {
            if (!Directory.Exists(_root)) return;
            try
            {
                _watcher = new FileSystemWatcher(_root, "*application*.log")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    SynchronizingObject = _owner,
                    InternalBufferSize = 16384
                };
                _watcher.Created += Changed;
                _watcher.Changed += Changed;
                _watcher.Renamed += Changed;
                _watcher.Deleted += Changed;
                _watcher.Error += (s,e) =>
                {
                    if (s != _watcher) return;
                    _watcher.Dispose();
                    _watcher = null;
                    _rescan = true;
                    _wake.Start();
                };
                _watcher.EnableRaisingEvents = true;
                _rescan = true;
            }
            catch (Exception ex)
            {
                _watcher?.Dispose();
                _watcher = null;
                Log.Write("log monitor: " + ex.Message);
            }
        }

        void Changed(object sender, FileSystemEventArgs e)
        {
            if (sender != _watcher) return;
            if (e.ChangeType != WatcherChangeTypes.Changed ||
                !string.Equals(e.FullPath, _file, StringComparison.OrdinalIgnoreCase)) _rescan = true;
            if (!_wake.Enabled) _wake.Start();
        }

        void Stop()
        {
            _refresh = null;
            _watcher?.Dispose();
            _watcher = null;
            _wake.Stop();
            _fallback.Stop();
        }

        public void Dispose()
        {
            Stop();
            _wake.Dispose();
            _fallback.Dispose();
        }

        public void Reset()
        {
            LastBundle = null;
            SceneTime = DateTime.MinValue;
            ReadFailed = false;
            _rescan = true;
            _file = null;
            _offset = 0;
            _count = 0;
            _discardFirstPartialLine = false;
            _fileCreatedUtc = DateTime.MinValue;
        }

        public static string MapKeyForBundle(string bundle)
        {
            if (string.IsNullOrEmpty(bundle)) return null;
            string key;
            if (Bundles.TryGetValue(bundle, out key)) return key;
            // preset names like "customs_preset"
            string trimmed = bundle;
            if (trimmed.EndsWith("_preset", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(0, trimmed.Length - 7);
            if (Bundles.TryGetValue(trimmed, out key)) return key;
            return null;
        }

        /// <summary>Reads appended bytes; returns a map key when a complete scene-load line is seen.</summary>
        public string Poll()
        {
            // Open writers may delay LastWrite notifications. Check only the active
            // file on timer ticks. Rediscover the session on rotation or every 30 s.
            string file = _file;
            if (_rescan || DateTime.UtcNow >= _nextDiscovery || (file != null && !File.Exists(file)))
            {
                if (!Directory.Exists(_root))
                {
                    _watcher?.Dispose();
                    _watcher = null;
                    Reset();
                    return null;
                }
                file = FindNewestLog();
                if (file == null) Reset();
                _rescan = false;
                _nextDiscovery = DateTime.UtcNow.AddSeconds(file == null ? 5 : 30);
            }
            if (file == null) return null;
            try
            {
                var info = new FileInfo(file);
                bool changedFile = !string.Equals(file, _file, StringComparison.OrdinalIgnoreCase) ||
                                   info.CreationTimeUtc != _fileCreatedUtc;
                if (changedFile)
                {
                    LastBundle = null;
                    SceneTime = DateTime.MinValue;
                    _file = file;
                    _offset = Math.Max(0, info.Length - 4 * 1024 * 1024);
                    _count = 0;
                    _discardFirstPartialLine = _offset > 0;
                    _fileCreatedUtc = info.CreationTimeUtc;
                }

                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    ReadFailed = false;
                    if (fs.Length < _offset)
                    {
                        Log.Write("application log truncated/rotated: " + file);
                        LastBundle = null;
                        SceneTime = DateTime.MinValue;
                        _offset = 0;
                        _count = 0;
                        _discardFirstPartialLine = false;
                    }
                    if (fs.Length == _offset) return null;
                    fs.Seek(_offset, SeekOrigin.Begin);
                    // Carry only one bounded line across reads, even for very large logs.
                    long end = fs.Length;
                    string result = null;
                    while (_offset < end)
                    {
                        int read = fs.Read(_buffer, 0, (int)Math.Min(_buffer.Length, end - _offset));
                        if (read == 0) break;
                        _offset += read;
                        for (int i = 0; i < read; i++)
                        {
                            byte b = _buffer[i];
                            if (b != 10)
                            {
                                if (_count == _line.Length) _discardFirstPartialLine = true;
                                if (!_discardFirstPartialLine) _line[_count++] = b;
                                continue;
                            }
                            if (!_discardFirstPartialLine && _count > 0)
                            {
                                string line = Encoding.UTF8.GetString(_line, 0, _count);
                                string id = null;
                                if (line.IndexOf("scene", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    Match match = SceneRx.Match(line);
                                    if (match.Success) id = match.Groups["bundle"].Value;
                                }
                                if (id == null && line.IndexOf("profileStatus:", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                    line.IndexOf("Status: Busy", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    Match match = LocationRx.Match(line);
                                    string location = match.Groups["id"].Value;
                                    string candidate = MapKeyForBundle(location);
                                    // A confirmation of the scene already loaded is not another raid.
                                    if (!string.IsNullOrEmpty(candidate) && candidate != MapKeyForBundle(LastBundle))
                                        id = location;
                                }
                                if (id != null)
                                {
                                    LastBundle = id;
                                    result = MapKeyForBundle(id);
                                    SceneNumber++;
                                    DateTime stamp;
                                    SceneTime = line.Length >= 23 && DateTime.TryParseExact(line.Substring(0,23),
                                        "yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture,
                                        System.Globalization.DateTimeStyles.AssumeLocal, out stamp) ? stamp : DateTime.MinValue;
                                }
                            }
                            _count = 0;
                            _discardFirstPartialLine = false;
                        }
                    }
                    return result;
                }
            }
            catch (Exception ex)
            {
                ReadFailed = true;
                Log.Write("log tail read fail: " + ex.Message);
                return null;
            }
        }

        string FindNewestLog()
        {
            try
            {
                DirectoryInfo bestDir = null, undated = null;
                DateTime newest = DateTime.MinValue;
                foreach (DirectoryInfo d in new DirectoryInfo(_root).EnumerateDirectories("log_*"))
                {
                    // Directory mtimes change when older sessions are cleaned up.
                    DateTime started;
                    int end = d.Name.Length > 15 ? d.Name.IndexOf('_', 15) : -1;
                    if (end < 0 || !DateTime.TryParseExact(d.Name.Substring(4,end-4),
                        "yyyy.MM.dd_H-mm-ss", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out started))
                    {
                        if (undated == null || d.CreationTimeUtc > undated.CreationTimeUtc) undated = d;
                        continue;
                    }
                    if (bestDir == null || started > newest) { bestDir = d; newest = started; }
                }
                if (bestDir == null) bestDir = undated;
                if (bestDir == null) return null;
                // EFT 1.3+ names files "<stamp> application_000.log"; older builds used application.log
                FileInfo best = null;
                foreach (FileInfo f in bestDir.GetFiles("*.log"))
                {
                    if (f.Name.IndexOf("application", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (best == null || f.LastWriteTimeUtc > best.LastWriteTimeUtc) best = f;
                }
                return best == null ? null : best.FullName;
            }
            catch { return null; }
        }
    }
}
