using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TarkovMiniMap
{
    public sealed class OverlayForm : Form
    {
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int HOTKEY_ID = 0x4D4D;
        const int HOTKEY_TASKS = 0x4D4E;

        readonly Config _cfg;
        readonly MapSet _maps;
        readonly string _cfgPath;
        readonly ScreenshotWatcher _shots;
        readonly LogTailer _logs;
        bool _restoring;
        bool _showPreviousShot;
        string _shotStamp;
        bool _unsupported;
        bool _temporaryMap;
        string _trackedKey;
        readonly Timer _frontTimer = new Timer();
        readonly NotifyIcon _tray;
        readonly Icon _trayIcon;

        MapEntry _map;
        List<Marker> _markers = new List<Marker>();
        List<Marker> _mapMarkers = new List<Marker>();
        double _x, _z;
        double _headingImg;
        bool _haveShot;
        bool _inGame = true;
        bool _suppressHide;

        bool _dragging;
        Point _dragOrigin;
        Point _formOrigin;

        bool _browse;
        PointF _browseCenter;
        float _browseZoom = 0.5f;
        bool _panning;
        Point _panStartScreen;
        PointF _panStartCenter;

        TaskDb _taskDb;
        TaskForm _taskForm;
        CollectionData _collectionData;
        CollectionForm _collectionForm;
        List<LabelItem> _allLabels = new List<LabelItem>();
        List<LabelItem> _mapLabels = new List<LabelItem>();
        List<QuestPoint> _quests = new List<QuestPoint>();
        TaskFocus _focus;

        sealed class TaskFocus
        {
            public string TaskId;
            public string Name;
            public List<PointF> Points = new List<PointF>();
            public PointF Center;
            public float Zoom = 1.5f;
        }

        /// <summary>UI-thread-owned GDI+ resources reused across paint calls.</summary>
        sealed class PaintResources : IDisposable
        {
            readonly Dictionary<Color, SolidBrush> _brushes = new Dictionary<Color, SolidBrush>();
            readonly Dictionary<string, SizeF> _markerTextSizes = new Dictionary<string, SizeF>(StringComparer.Ordinal);
            readonly Dictionary<string, SizeF> _labelTextSizes = new Dictionary<string, SizeF>(StringComparer.Ordinal);
            Font _markerFont, _browseFont, _labelFont, _focusFont, _bannerFont, _northFont, _captionFont, _hintFont;
            Pen _mapBorderPen, _markerOutlinePen, _focusRingPen, _playerOutlinePen;
            StringFormat _centered, _centeredNear;
            GraphicsPath _playerPath;
            float _measureDpiX = -1f, _measureDpiY = -1f;
            bool _disposed;

            public Font MarkerFont { get { return _markerFont ?? (_markerFont = new Font("Microsoft YaHei UI", 8f)); } }
            public Font BrowseFont { get { return _browseFont ?? (_browseFont = new Font("Microsoft YaHei UI", 8f)); } }
            public Font LabelFont { get { return _labelFont ?? (_labelFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold)); } }
            public Font FocusFont { get { return _focusFont ?? (_focusFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold)); } }
            public Font BannerFont { get { return _bannerFont ?? (_bannerFont = new Font("Microsoft YaHei UI", 8.5f)); } }
            public Font NorthFont { get { return _northFont ?? (_northFont = new Font("Segoe UI", 9f, FontStyle.Bold)); } }
            public Font CaptionFont { get { return _captionFont ?? (_captionFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold)); } }
            public Font HintFont { get { return _hintFont ?? (_hintFont = new Font("Microsoft YaHei UI", 9f)); } }

            public Pen MapBorderPen { get { return _mapBorderPen ?? (_mapBorderPen = new Pen(Color.FromArgb(210, 235, 235, 235), 2f)); } }
            public Pen MarkerOutlinePen { get { return _markerOutlinePen ?? (_markerOutlinePen = new Pen(Color.FromArgb(220, 0, 0, 0), 1.4f)); } }
            public Pen FocusRingPen { get { return _focusRingPen ?? (_focusRingPen = new Pen(Color.FromArgb(245, 90, 220, 255), 2.6f)); } }
            public Pen PlayerOutlinePen { get { return _playerOutlinePen ?? (_playerOutlinePen = new Pen(Color.FromArgb(230, 0, 0, 0), 1.6f)); } }

            public StringFormat Centered
            {
                get
                {
                    if (_centered == null) _centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    return _centered;
                }
            }

            public StringFormat CenteredNear
            {
                get
                {
                    if (_centeredNear == null) _centeredNear = new StringFormat { Alignment = StringAlignment.Center };
                    return _centeredNear;
                }
            }

            public GraphicsPath PlayerPath
            {
                get
                {
                    if (_playerPath == null)
                    {
                        _playerPath = new GraphicsPath();
                        _playerPath.AddPolygon(new[]
                        {
                            new PointF(0f, -11f),
                            new PointF(-7.5f, 8f),
                            new PointF(0f, 4f),
                            new PointF(7.5f, 8f),
                        });
                    }
                    return _playerPath;
                }
            }

            public SolidBrush Brush(Color color)
            {
                if (_disposed) throw new ObjectDisposedException("PaintResources");
                SolidBrush brush;
                if (!_brushes.TryGetValue(color, out brush))
                {
                    brush = new SolidBrush(color);
                    _brushes.Add(color, brush);
                }
                return brush;
            }

            public SizeF MeasureMarkerText(Graphics g, string text)
            {
                return MeasureText(g, text, MarkerFont, _markerTextSizes);
            }

            public SizeF MeasureLabelText(Graphics g, string text)
            {
                return MeasureText(g, text, LabelFont, _labelTextSizes);
            }

            void EnsureMeasurementDpi(Graphics g)
            {
                if (_measureDpiX == g.DpiX && _measureDpiY == g.DpiY) return;
                _measureDpiX = g.DpiX;
                _measureDpiY = g.DpiY;
                _markerTextSizes.Clear();
                _labelTextSizes.Clear();
            }

            SizeF MeasureText(Graphics g, string text, Font font, Dictionary<string, SizeF> cache)
            {
                if (_disposed) throw new ObjectDisposedException("PaintResources");
                EnsureMeasurementDpi(g);
                SizeF size;
                if (!cache.TryGetValue(text, out size))
                {
                    size = g.MeasureString(text, font);
                    cache.Add(text, size);
                }
                return size;
            }

            public void ClearTextSizes()
            {
                _markerTextSizes.Clear();
                _labelTextSizes.Clear();
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                foreach (SolidBrush brush in _brushes.Values) brush.Dispose();
                _brushes.Clear();
                if (_markerFont != null) _markerFont.Dispose();
                if (_browseFont != null) _browseFont.Dispose();
                if (_labelFont != null) _labelFont.Dispose();
                if (_focusFont != null) _focusFont.Dispose();
                if (_bannerFont != null) _bannerFont.Dispose();
                if (_northFont != null) _northFont.Dispose();
                if (_captionFont != null) _captionFont.Dispose();
                if (_hintFont != null) _hintFont.Dispose();
                if (_mapBorderPen != null) _mapBorderPen.Dispose();
                if (_markerOutlinePen != null) _markerOutlinePen.Dispose();
                if (_focusRingPen != null) _focusRingPen.Dispose();
                if (_playerOutlinePen != null) _playerOutlinePen.Dispose();
                if (_centered != null) _centered.Dispose();
                if (_centeredNear != null) _centeredNear.Dispose();
                if (_playerPath != null) _playerPath.Dispose();
                _markerTextSizes.Clear();
                _labelTextSizes.Clear();
            }
        }

        readonly PaintResources _paintResources = new PaintResources();
        readonly List<RectangleF> _markerLabelRects = new List<RectangleF>();

        public OverlayForm(Config cfg, MapSet maps, string cfgPath)
        {
            _cfg = cfg;
            UiText.Apply(_cfg.Language);
            _maps = maps;
            _cfgPath = cfgPath;

            Text = "Tarkov MiniMap Lite";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Opacity = Math.Max(0.2, Math.Min(1.0, _cfg.Opacity / 100.0));

            ApplySize(_cfg.SizePercent);
            ApplyPosition();

            if (_cfg.AutoDetectMap) _cfg.ForcedMap = "";
            string key = !string.IsNullOrEmpty(_cfg.ForcedMap) ? _cfg.ForcedMap
                       : (!string.IsNullOrEmpty(_cfg.LastMap) ? _cfg.LastMap : null);
            if (key == null && _maps.Maps.Count > 0) key = _maps.Maps[0].Key;
            if (_maps.Get(key) == null) key = _maps.Maps[0].Key;
            SetMap(key);
            _trackedKey = key;

            // Bind filesystem callbacks to a live window handle even during startup.
            if (!IsHandleCreated) CreateHandle();
            _shots = new ScreenshotWatcher(_cfg.ScreenshotsDir, this);
            _shots.ShotArrived += OnShot;
            _logs = new LogTailer(_cfg.LogsDir);

            _frontTimer.Interval = 1500;
            _frontTimer.Tick += (s, e) => PollForeground();
            _frontTimer.Enabled = _cfg.ShowOnlyInGame;

            _trayIcon = BuildIcon();
            _tray = new NotifyIcon
            {
                Icon = _trayIcon,
                Visible = true,
                Text = "Tarkov MiniMap Lite",
            };
            _tray.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) ShowMenu(Cursor.Position); };
            _tray.DoubleClick += (s, e) => { Visible = !Visible; };

            RestorePosition();
            SaveConfig();
            Log.Write("form ready: size=" + ClientSize.Width + " pos=" + Location.X + "," + Location.Y +
                      " zoom=" + _cfg.Zoom.ToString("0.00") + " opacity=" + Opacity.ToString("0.00") +
                      " map=" + (_map == null ? "-" : _map.Key) +
                      " shotsExist=" + Directory.Exists(_cfg.ScreenshotsDir));

            Shown += (s, e) =>
            {
                foreach (string a in Environment.GetCommandLineArgs())
                {
                    if (a == "--tasks") { ShowTasks(); break; }
                    if (a == "--browse") { BrowseWholeMap(); break; }
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        // ---------- layout ----------

        const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "TarkovMiniMapLite";

        static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    return k != null && k.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        static void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunValueName, false);
                }
                Log.Write("autostart -> " + on);
            }
            catch (Exception ex) { Log.Write("autostart fail: " + ex.Message); }
        }

        void ApplySize(int percent)
        {
            Rectangle b = Screen.PrimaryScreen.Bounds;
            int px = (int)Math.Round(Math.Min(b.Width, b.Height) * (percent / 100.0));
            px = Math.Max(180, Math.Min(900, px));
            ClientSize = new Size(px, px);
            ApplyShape();
        }

        void ApplyShape()
        {
            Region old = Region;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                Region = new Region(path);
            }
            if (old != null) old.Dispose();
        }

        void ApplyPosition()
        {
            if (_cfg.X != int.MinValue && _cfg.Y != int.MinValue)
            {
                var saved = new Point(_cfg.X, _cfg.Y);
                if (MostlyOnScreen(saved))
                {
                    Location = saved;
                    return;
                }
            }
            Rectangle b = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(b.Right - Width - 32, b.Top + 32);
            _cfg.X = Location.X;
            _cfg.Y = Location.Y;
        }

        bool MostlyOnScreen(Point p)
        {
            try
            {
                var win = new Rectangle(p, Size);
                Rectangle vs = SystemInformation.VirtualScreen;
                Rectangle inter = Rectangle.Intersect(win, vs);
                return inter.Width >= Size.Width * 0.6 && inter.Height >= Size.Height * 0.6;
            }
            catch { return true; }
        }

        // ---------- data ----------

        void SetMap(string key)
        {
            MapEntry m = _maps.Get(key);
            if (m == null) return;
            if (ReferenceEquals(m, _map)) return;
            if (_map != null && _map.Image != null)
            {
                Bitmap old = _map.Image;
                _map.Image = null;
                try { old.Dispose(); } catch { }
            }
            _map = m;
            if (_markers.Count == 0) ReloadMarkers();
            else SelectMarkers();
            if (_haveShot) ComputeHeading(_lastShot);
            Invalidate();
        }

        void ReloadMarkers()
        {
            string dir = _maps.BaseDir;
            _markers = MarkerFile.Load(Path.Combine(dir, "markers.txt"));
            _allLabels = LabelFile.Load(Path.Combine(dir, "labels.txt"));
            _quests.Clear();
            SelectMarkers();
        }

        void SelectMarkers()
        {
            _paintResources.ClearTextSizes();
            _mapMarkers = _markers.FindAll(mk => _map != null && string.Equals(mk.MapKey, _map.Key, StringComparison.OrdinalIgnoreCase));
            _mapLabels = _allLabels.FindAll(lb => _map != null && string.Equals(lb.MapKey, _map.Key, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsTaskFocused(string taskId)
        {
            return _focus != null && string.Equals(_focus.TaskId, taskId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Called from the task window: centre the minimap on that task's points (toggles off).</summary>
        public void LocateTask(string taskId, string taskName)
        {
            if (IsTaskFocused(taskId)) { ClearFocus(); return; }
            if (_quests.Count == 0) _quests = QuestFile.Load(Path.Combine(_maps.BaseDir, "quests.txt"));
            var pts = _quests.FindAll(q => string.Equals(q.TaskId, taskId, StringComparison.OrdinalIgnoreCase));
            if (pts.Count == 0)
            {
                MessageBox.Show(this, UiText.Get("NoQuestLocation"), UiText.Get("TaskLookup"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string mapKey = (_map != null && pts.Exists(q => string.Equals(q.MapKey, _map.Key, StringComparison.OrdinalIgnoreCase)))
                ? _map.Key : pts[0].MapKey;
            if (_maps.Get(mapKey) == null) { MessageBox.Show(UiText.Get("NoMapImage")); return; }
            _browse = _panning = false;
            SetMap(mapKey);
            if (_map == null) return;

            var onMap = pts.FindAll(q => string.Equals(q.MapKey, _map.Key, StringComparison.OrdinalIgnoreCase));
            var png = new List<PointF>();
            float sx = 0, sy = 0;
            foreach (QuestPoint q in onMap)
            {
                PointF p = _map.ToImage(q.X, q.Z);
                png.Add(p); sx += p.X; sy += p.Y;
            }
            var center = new PointF(sx / png.Count, sy / png.Count);
            float maxD = 1f;
            foreach (PointF p in png)
            {
                float dx = p.X - center.X, dy = p.Y - center.Y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d > maxD) maxD = d;
            }
            float fit = (Math.Min(ClientSize.Width, ClientSize.Height) / 2f - 34f) / maxD;
            float z = png.Count == 1 ? 1.9f : fit;
            _focus = new TaskFocus
            {
                TaskId = taskId,
                Name = taskName,
                Points = png,
                Center = center,
                Zoom = Math.Max(0.04f, Math.Min(2.4f, z)),
            };
            Invalidate();
        }

        void ClearFocus()
        {
            if (_focus == null) return;
            _focus = null;
            SetMap(_trackedKey);
            Invalidate();
        }

        void RestorePosition()
        {
            _logs.Monitor(_cfg.LogsDir, this, _cfg.AutoDetectMap ? (Action)PollLogs : null);
            _temporaryMap = false;
            if (_cfg.AutoDetectMap) _cfg.ForcedMap = "";
            _haveShot = false;
            _focus = null;
            _browse = _panning = false;
            _unsupported = false;
            SetMap(_trackedKey);
            PollLogs();
            _restoring = true;
            try { _shots.Pump(); }
            finally { _restoring = false; }
        }

        void OnShot(ShotName.Shot shot, string file)
        {
            if (!_restoring) PollLogs();
            if (_cfg.AutoDetectMap && !_temporaryMap &&
                (_unsupported || _shots.LastShotTime < _logs.SceneTime)) return;
            _browse = _panning = false;
            _focus = null;
            SetMap(_trackedKey);
            _showPreviousShot = _restoring;
            _shotStamp = _shots.LastShotTime.ToString("HH:mm:ss");
            if (Log.Enabled) Log.Write("shot: " + Path.GetFileName(file) + "  -> x=" + shot.X.ToString("0.00") + " z=" + shot.Z.ToString("0.00"));
            _x = shot.X;
            _z = shot.Z;
            _haveShot = true;
            _lastShot = shot;
            ComputeHeading(shot);
            Invalidate();
        }

        void ComputeHeading(ShotName.Shot shot)
        {
            if (_map == null) { _headingImg = 0; return; }
            // Project the Unity forward vector through the linear part of the map transform.
            double yaw = ShotName.YawDeg(shot);
            double r = yaw * Math.PI / 180.0;
            double dx = _map.A11 * Math.Sin(r) + _map.A12 * Math.Cos(r);
            double dy = _map.A21 * Math.Sin(r) + _map.A22 * Math.Cos(r);
            if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) { _headingImg = 0; return; }
            _headingImg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        }

        void PollLogs()
        {
            if (!_cfg.AutoDetectMap) return;
            try
            {
                long previous = _logs.SceneNumber;
                string before = _logs.LastBundle;
                _logs.Poll();
                if (previous == _logs.SceneNumber)
                {
                    if (before != null && _logs.LastBundle == null)
                    {
                        _unsupported = false;
                        _haveShot = false;
                        if (!_temporaryMap && _focus == null) _browse = _panning = false;
                        Invalidate();
                    }
                    return;
                }
                string bundle = _logs.LastBundle;
                string key = LogTailer.MapKeyForBundle(bundle);
                _temporaryMap = false;
                _focus = null;
                _browse = _panning = false;
                _unsupported = _maps.Get(key) == null;
                // A fresh scene resets the previous raid even if the map key is unchanged.
                if (_unsupported || _logs.SceneTime == DateTime.MinValue || _shots.LastShotTime < _logs.SceneTime)
                    _haveShot = false;
                Log.Write("scene: " + bundle + " -> " + (_unsupported ? "no map" : key));
                Invalidate();
                if (_unsupported) return;
                _trackedKey = key;
                if (_cfg.LastMap != key || _cfg.ForcedMap.Length > 0)
                {
                    _cfg.LastMap = key;
                    _cfg.ForcedMap = "";
                    SaveConfig();
                }
                SetMap(key);
                if (!_haveShot) BrowseWholeMap();
            }
            catch (Exception ex) { Log.Write("map lookup failed: " + ex.Message); }
        }

        ShotName.Shot _lastShot;

        void PollForeground()
        {
            bool inGame = true;
            if (_cfg.ShowOnlyInGame)
            {
                try
                {
                    IntPtr h = Native.GetForegroundWindow();
                    uint pid;
                    Native.GetWindowThreadProcessId(h, out pid);
                    if (pid != 0)
                    {
                        using (Process p = Process.GetProcessById((int)pid))
                            inGame = p.ProcessName.IndexOf("EscapeFromTarkov", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                    else inGame = false;
                }
                catch { inGame = false; }
            }
            if (!_suppressHide && inGame != _inGame)
            {
                _inGame = inGame;
                if (_cfg.ShowOnlyInGame && !_suppressHide) Visible = inGame;
            }
        }

        // ---------- painting ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.Black);

            float cx = ClientSize.Width / 2f;
            float cy = ClientSize.Height / 2f;
            float zoom = _cfg.Zoom;
            double rot = _cfg.RotateWithHeading ? -(90.0 + _headingImg) : 0.0;

            PointF anchor = new PointF();
            bool focusMode = _focus != null && _map != null;
            bool browseMode = _browse && _map != null;
            if (browseMode) { anchor = _browseCenter; zoom = _browseZoom; rot = 0; }
            else if (focusMode) { anchor = _focus.Center; zoom = _focus.Zoom; rot = 0; }

            if (_unsupported && !focusMode && !browseMode)
                DrawHint(g, UiText.Get("MapUnavailable") + _logs.LastBundle + UiText.Get("PickMapHint"));
            else if (_map != null && (_haveShot || focusMode || browseMode))
            {
                PointF p0 = (focusMode || browseMode) ? anchor : _map.ToImage(_x, _z);
                bool inRange = p0.X > -_map.W * 0.08f && p0.X < _map.W * 1.08f
                            && p0.Y > -_map.H * 0.08f && p0.Y < _map.H * 1.08f;
                if (inRange || focusMode || browseMode) EnsureImage(zoom);
                if (!inRange && !focusMode && !browseMode)
                {
                    DrawHint(g, UiText.Get("OutsideMap") + _map.Name + UiText.Get("OutsideMapHint"));
                }
                else
                {
                    if (_map.Image == null) { DrawHint(g, UiText.Get("MapImageFailed") + _map.Name); return; }
                    GraphicsState st = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform((float)rot);
                    g.ScaleTransform(zoom, zoom);
                    g.TranslateTransform(-p0.X, -p0.Y);
                    g.DrawImage(_map.Image, 0, 0, _map.W, _map.H);
                    g.Restore(st);

                    if (browseMode)
                    {
                        DrawMarkers(g, cx, cy, rot, zoom, p0);
                        DrawLabels(g, cx, cy, rot, zoom, p0);
                        DrawPlayerDot(g, anchor, cx, cy, zoom);
                        DrawBrowseBanner(g, _map.Name);
                    }
                    else if (focusMode)
                    {
                        DrawFocus(g, cx, cy, zoom);
                        DrawBanner(g, _focus.Name);
                    }
                    else
                    {
                        DrawMarkers(g, cx, cy, rot, zoom, p0);
                        DrawLabels(g, cx, cy, rot, zoom, p0);
                        DrawNorth(g, cx, cy, rot);
                        DrawPlayer(g, cx, cy, rot);
                        DrawCaption(g);
                    }
                }
            }
            else
            {
                string hint = _cfg.AutoDetectMap && !_temporaryMap && _logs.LastBundle == null
                    ? (Directory.Exists(_cfg.LogsDir) ? UiText.Get("WaitingForScene") : UiText.Get("LogsNotFound")) : _map.Name;
                DrawHint(g, Directory.Exists(_cfg.ScreenshotsDir) ? hint + UiText.Get("UpdatePositionHint") : UiText.Get("ShotsNotFoundHint"));
            }

            g.DrawEllipse(_paintResources.MapBorderPen, 1.5f, 1.5f, ClientSize.Width - 4f, ClientSize.Height - 4f);
        }

        void EnsureImage(float zoom)
        {
            // Cache one scale only. Map coordinates always refer to the original dimensions.
            Bitmap old = _map.Image;
            bool wasSmall = old != null && old.Width < _map.W;
            bool small = zoom <= 0.50f || (wasSmall && zoom < 0.58f);
            int w = small ? (_map.W + 1) / 2 : _map.W;
            int h = small ? (_map.H + 1) / 2 : _map.H;
            if (old != null && old.Width == w && old.Height == h) return;
            Bitmap next = null;
            try
            {
                using (var tmp = new Bitmap(_map.Png))
                {
                    next = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(next))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(tmp, new Rectangle(0, 0, w, h), 0, 0, tmp.Width, tmp.Height, GraphicsUnit.Pixel);
                    }
                }
                _map.Image = next;
                if (old != null) old.Dispose();
            }
            catch (Exception ex)
            {
                if (next != null) next.Dispose();
                Log.Write("map image: " + ex.Message);
            }
        }

        bool ReserveText(RectangleF box, float cx, float cy)
        {
            float dx = Math.Max(Math.Abs(box.Left - cx), Math.Abs(box.Right - cx));
            float dy = Math.Max(Math.Abs(box.Top - cy), Math.Abs(box.Bottom - cy));
            float r = Math.Min(cx, cy) - 5;
            if (dx * dx + dy * dy >= r * r) return false;
            foreach (var prev in _markerLabelRects) if (prev.IntersectsWith(box)) return false;
            _markerLabelRects.Add(box);
            return true;
        }

        void DrawMarkers(Graphics g, float cx, float cy, double rot, float zoom, PointF anchor)
        {
            _markerLabelRects.Clear();
            if (!_browse) _markerLabelRects.Add(new RectangleF(cx - 12, cy - 12, 24, 24));
            _markerLabelRects.Add(new RectangleF(cx - 58, cy * 2 - 43, 116, 32));
            if (_map == null || _mapMarkers.Count == 0) return;
            // Keep markers aligned with the same viewport anchor and transform as the map.

            float maxR = Math.Min(cx, cy) - 6f;
            Font f = _paintResources.MarkerFont;
            Brush shadow = _paintResources.Brush(Color.FromArgb(200, 0, 0, 0));
            Brush text = _paintResources.Brush(Color.FromArgb(240, 255, 255, 255));
            Brush plate = _paintResources.Brush(Color.FromArgb(150, 0, 0, 0));
            Pen pen = _paintResources.MarkerOutlinePen;

            foreach (Marker mk in _mapMarkers)
            {
                if (mk.Kind == "quest" && !_cfg.ShowQuests) continue;
                PointF q = _map.ToImage(mk.X, mk.Z);
                PointF screen = ScreenOf(q, anchor, cx, cy, rot, zoom);
                float sx = screen.X, sy = screen.Y;
                float ddx = sx - cx, ddy = sy - cy;
                if (ddx * ddx + ddy * ddy > maxR * maxR) continue;
                float radius = mk.Kind == "quest" && zoom < 1.0f ? 2.6f : 4f;
                var dot = new RectangleF(sx - radius, sy - radius, 2 * radius, 2 * radius);
                g.FillEllipse(_paintResources.Brush(mk.Color), dot);
                g.DrawEllipse(pen, dot);
                _markerLabelRects.Add(dot);
                if (!string.IsNullOrEmpty(mk.Label))
                {
                    bool isQuest = mk.Kind == "quest";
                    bool showName = isQuest ? (_cfg.ShowLabels && zoom >= 1.8f) : _cfg.ShowExtractNames;
                    if (showName)
                    {
                        SizeF sz = _paintResources.MeasureMarkerText(g, mk.Label);
                        var rect = new RectangleF(sx + 7f, sy - 8f, sz.Width, sz.Height);
                        bool fits = ReserveText(rect, cx, cy);
                        if (!fits)
                        {
                            rect.X = sx - sz.Width - 7f;
                            fits = ReserveText(rect, cx, cy);
                        }
                        if (fits)
                        {
                            g.FillRectangle(plate, rect);
                            g.DrawString(mk.Label, f, shadow, rect.X + 1f, rect.Y + 1f);
                            g.DrawString(mk.Label, f, text, rect.X, rect.Y);
                        }
                    }
                }
            }
        }

        void DrawBrowseBanner(Graphics g, string mapName)
        {
            var rect = new RectangleF(0, ClientSize.Height - 40, ClientSize.Width, 22);
            g.FillRectangle(_paintResources.Brush(Color.FromArgb(165, 0, 0, 0)), rect);
            g.DrawString(!_haveShot && !_unsupported ? mapName + (ClientSize.Width < 230 ? UiText.Get("TakeScreenshotShort") : UiText.Get("TakeScreenshot")) : UiText.Get("Browsing") + mapName,
                _paintResources.BrowseFont, _paintResources.Brush(Color.FromArgb(240, 255, 210, 110)),
                rect, _paintResources.Centered);
        }

        void DrawPlayerDot(Graphics g, PointF anchor, float cx, float cy, float zoom)
        {
            if (!_haveShot || _map == null || _map.Key != _trackedKey || _unsupported) return;
            PointF pp = ScreenOf(_map.ToImage(_x, _z), anchor, cx, cy, 0, zoom);
            float dx = pp.X - cx, dy = pp.Y - cy;
            if (dx * dx + dy * dy > (Math.Min(cx, cy) - 8f) * (Math.Min(cx, cy) - 8f)) return;
            g.FillEllipse(_paintResources.Brush(Color.FromArgb(235, 0, 0, 0)), pp.X - 6.5f, pp.Y - 6.5f, 13, 13);
            g.FillEllipse(_paintResources.Brush(Color.FromArgb(245, 255, 255, 255)), pp.X - 4.5f, pp.Y - 4.5f, 9, 9);
        }

        public void EnterBrowse(PointF center, float zoom)
        {
            _browse = true;
            _browseCenter = center;
            _browseZoom = Math.Max(0.04f, Math.Min(3.5f, zoom));
            _focus = null;
            Log.Write("browse: center=" + center.X.ToString("0") + "," + center.Y.ToString("0") + " zoom=" + _browseZoom.ToString("0.00"));
            Invalidate();
        }

        void ExitBrowse()
        {
            if (!_browse) return;
            _browse = _panning = false;
            SetMap(_trackedKey);
            Log.Write("browse off");
            Invalidate();
        }

        public void BrowseWholeMap()
        {
            if (_map == null) return;
            float fit = (Math.Min(ClientSize.Width, ClientSize.Height) - 24f) / (float)Math.Sqrt(_map.W * _map.W + _map.H * _map.H);
            EnterBrowse(new PointF(_map.W / 2f, _map.H / 2f), fit);
        }

        PointF ScreenToPng(Point pt)
        {
            float cx = ClientSize.Width / 2f, cy = ClientSize.Height / 2f;
            double rot; float zoom; PointF anchor;
            if (_browse) { rot = 0; zoom = _browseZoom; anchor = _browseCenter; }
            else if (_focus != null) { rot = 0; zoom = _focus.Zoom; anchor = _focus.Center; }
            else if (_map != null && _haveShot)
            {
                rot = _cfg.RotateWithHeading ? -(90.0 + _headingImg) : 0.0;
                zoom = _cfg.Zoom;
                anchor = _map.ToImage(_x, _z);
            }
            else return new PointF();
            if (zoom <= 0.01f) return anchor;
            double rad = rot * Math.PI / 180.0, c = Math.Cos(rad), s = Math.Sin(rad);
            double dx = pt.X - cx, dy = pt.Y - cy;
            double rx = dx * c + dy * s, ry = -dx * s + dy * c;
            return new PointF(anchor.X + (float)(rx / zoom), anchor.Y + (float)(ry / zoom));
        }

        static PointF ScreenOf(PointF png, PointF anchor, float cx, float cy, double rot, float zoom)
        {
            double rad = rot * Math.PI / 180.0;
            double c = Math.Cos(rad), s = Math.Sin(rad);
            double dx = (png.X - anchor.X) * zoom, dy = (png.Y - anchor.Y) * zoom;
            return new PointF((float)(cx + dx * c - dy * s), (float)(cy + dx * s + dy * c));
        }

        void DrawLabels(Graphics g, float cx, float cy, double rot, float zoom, PointF anchor)
        {
            if (!_cfg.ShowLabels || _map == null || _mapLabels.Count == 0) return;
            float maxR = Math.Min(cx, cy) - 10f;
            Font f = _paintResources.LabelFont;
            Brush shadow = _paintResources.Brush(Color.FromArgb(190, 0, 0, 0));
            Brush text = _paintResources.Brush(Color.FromArgb(240, 245, 245, 245));
            foreach (LabelItem lb in _mapLabels)
            {
                PointF s = ScreenOf(_map.ToImage(lb.X, lb.Z), anchor, cx, cy, rot, zoom);
                float dx = s.X - cx, dy = s.Y - cy;
                if (dx * dx + dy * dy > maxR * maxR) continue;
                SizeF sz = _paintResources.MeasureLabelText(g, lb.Text);
                float tx = s.X - sz.Width / 2f, ty = s.Y - sz.Height / 2f;
                var box = new RectangleF(tx - 1, ty - 1, sz.Width + 2, sz.Height + 2);
                if (!ReserveText(box, cx, cy))
                {
                    box.Y -= sz.Height * 0.85f;
                    if (!ReserveText(box, cx, cy)) continue;
                    ty = box.Y + 1;
                }
                g.DrawString(lb.Text, f, shadow, tx - 1f, ty);
                g.DrawString(lb.Text, f, shadow, tx + 1f, ty);
                g.DrawString(lb.Text, f, shadow, tx, ty - 1f);
                g.DrawString(lb.Text, f, shadow, tx, ty + 1f);
                g.DrawString(lb.Text, f, text, tx, ty);
            }
        }

        void DrawFocus(Graphics g, float cx, float cy, float zoom)
        {
            if (_map == null || _focus == null) return;
            PointF a = _focus.Center;
            Pen ring = _paintResources.FocusRingPen;
            Brush soft = _paintResources.Brush(Color.FromArgb(80, 90, 220, 255));
            Font f = _paintResources.FocusFont;
            Brush shadow = _paintResources.Brush(Color.FromArgb(215, 0, 0, 0));
            Brush txt = _paintResources.Brush(Color.FromArgb(248, 255, 255, 255));
            foreach (PointF p in _focus.Points)
            {
                PointF s = ScreenOf(p, a, cx, cy, 0, zoom);
                g.FillEllipse(soft, s.X - 10, s.Y - 10, 20, 20);
                g.DrawEllipse(ring, s.X - 10, s.Y - 10, 20, 20);
                g.DrawString(_focus.Name, f, shadow, s.X + 13, s.Y - 8);
                g.DrawString(_focus.Name, f, txt, s.X + 12, s.Y - 9);
            }
            if (_haveShot)
            {
                PointF pp = ScreenOf(_map.ToImage(_x, _z), a, cx, cy, 0, zoom);
                float dx = pp.X - cx, dy = pp.Y - cy;
                if (dx * dx + dy * dy < (Math.Min(cx, cy) - 8f) * (Math.Min(cx, cy) - 8f))
                {
                    g.FillEllipse(_paintResources.Brush(Color.FromArgb(235, 0, 0, 0)), pp.X - 6.5f, pp.Y - 6.5f, 13, 13);
                    g.FillEllipse(_paintResources.Brush(Color.FromArgb(245, 255, 255, 255)), pp.X - 4.5f, pp.Y - 4.5f, 9, 9);
                }
            }
        }

        void DrawBanner(Graphics g, string name)
        {
            var rect = new RectangleF(0, ClientSize.Height - 34, ClientSize.Width, 30);
            g.FillRectangle(_paintResources.Brush(Color.FromArgb(150, 0, 0, 0)), rect);
            g.DrawString(UiText.Get("QuestLocation") + name + UiText.Get("BackToPositionHint"),
                _paintResources.BannerFont, _paintResources.Brush(Color.FromArgb(240, 120, 225, 255)), rect, _paintResources.Centered);
        }

        void DrawNorth(Graphics g, float cx, float cy, double rot)
        {
            if (_map == null) return;
            PointF a = _map.ToImage(0, 0);
            PointF b = _map.ToImage(0, -1);
            double ang = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180.0 / Math.PI + rot;
            double rad = ang * Math.PI / 180.0;
            float r = Math.Min(cx, cy) - 16f;
            float nx = cx + (float)(Math.Cos(rad) * r);
            float ny = cy + (float)(Math.Sin(rad) * r);

            var rect = new RectangleF(nx - 10, ny - 10, 20, 20);
            g.FillEllipse(_paintResources.Brush(Color.FromArgb(196, 10, 18, 22)), rect);
            g.DrawString("N", _paintResources.NorthFont, _paintResources.Brush(Color.FromArgb(170, 0, 0, 0)),
                new RectangleF(rect.X + 1, rect.Y + 1, rect.Width, rect.Height), _paintResources.Centered);
            g.DrawString("N", _paintResources.NorthFont, _paintResources.Brush(Color.FromArgb(235, 255, 214, 102)), rect, _paintResources.Centered);
        }

        void DrawPlayer(Graphics g, float cx, float cy, double rot)
        {
            float phi = (float)(_headingImg + rot + 90.0);
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform(cx, cy);
                g.RotateTransform(phi);
                g.FillEllipse(_paintResources.Brush(Color.FromArgb(172, 5, 15, 20)), -14, -14, 28, 28);
                g.FillPath(_paintResources.Brush(Color.FromArgb(255, 101, 242, 255)), _paintResources.PlayerPath);
                g.DrawPath(_paintResources.PlayerOutlinePen, _paintResources.PlayerPath);
            }
            finally { g.Restore(st); }
        }

        void DrawCaption(Graphics g)
        {
            float y = ClientSize.Height - 39;
            string mapName = _map.Name + (_temporaryMap ? "*" : _cfg.AutoDetectMap && _logs.LastBundle == null ? "?" : "");
            string captionPrefix = mapName + "  " + (_showPreviousShot ? UiText.Get("PreviousShot") : "");
            string title = captionPrefix + _shotStamp;
            Font font = _paintResources.MarkerFont;
            float width = g.MeasureString(title, font).Width + 12;
            if (width > ClientSize.Width * 0.71f)
            {
                title = captionPrefix + _shotStamp.Substring(0, _shotStamp.Length - 3);
                width = g.MeasureString(title, font).Width + 12;
            }
            var rect = new RectangleF((ClientSize.Width - width) / 2, y, width, 20);
            g.FillRectangle(_paintResources.Brush(Color.FromArgb(214, 10, 16, 20)), rect);
            g.DrawString(title, font, _paintResources.Brush(Color.FromArgb(245, 235, 243, 238)), rect, _paintResources.Centered);
        }

        void DrawHint(Graphics g, string text)
        {
            g.DrawString(text, _paintResources.HintFont, _paintResources.Brush(Color.FromArgb(220, 220, 220, 220)),
                ClientRectangle, _paintResources.Centered);
        }

        // ---------- input ----------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_browse)
            {
                _panning = true;
                _panStartScreen = Cursor.Position;
                _panStartCenter = _browseCenter;
            }
            else if (!_cfg.Locked)
            {
                _dragging = true;
                _dragOrigin = Cursor.Position;
                _formOrigin = Location;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_panning)
            {
                Point now = Cursor.Position;
                float dx = now.X - _panStartScreen.X, dy = now.Y - _panStartScreen.Y;
                _browseCenter = new PointF(_panStartCenter.X - dx / _browseZoom, _panStartCenter.Y - dy / _browseZoom);
                Invalidate();
                return;
            }
            if (_dragging)
            {
                Point now = Cursor.Position;
                Location = new Point(_formOrigin.X + (now.X - _dragOrigin.X), _formOrigin.Y + (now.Y - _dragOrigin.Y));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_panning && e.Button == MouseButtons.Left) { _panning = false; return; }
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false;
                _cfg.X = Location.X; _cfg.Y = Location.Y;
                SaveConfig();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_browse)
            {
                PointF before = ScreenToPng(e.Location);
                _browseZoom = Math.Max(0.04f, Math.Min(4.0f, _browseZoom * (e.Delta > 0 ? 1.15f : 1f / 1.15f)));
                PointF after = ScreenToPng(e.Location);
                _browseCenter = new PointF(_browseCenter.X + before.X - after.X, _browseCenter.Y + before.Y - after.Y);
                Invalidate();
                return;
            }
            float z = _cfg.Zoom * (e.Delta > 0 ? 1.12f : 1f / 1.12f);
            _cfg.Zoom = Math.Max(0.35f, Math.Min(4.5f, z));
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (_browse) { ExitBrowse(); return; }
            if (_map == null) return;
            if (!_haveShot && _focus == null) { BrowseWholeMap(); return; }
            PointF p = ScreenToPng(e.Location);
            EnterBrowse(p, Math.Max(_cfg.Zoom, 0.6f));
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Right) ShowMenu(Cursor.Position);
        }

        // ---------- menu / tray ----------

        void ShowMenu(Point at)
        {
            _suppressHide = true;
            ContextMenuStrip m = BuildMenu();
            m.Closed += (s, e) =>
            {
                _suppressHide = false;
                // ToolStrip still finishes the current item-click message after Closed fires.
                // Dispose on the next UI turn so it cannot be accessed during that cleanup.
                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (!m.IsDisposed) m.Dispose();
                        }));
                    }
                    catch (InvalidOperationException ex)
                    {
                        Log.Write("menu cleanup scheduling failed: " + ex.Message);
                    }
                }
            };
            m.Show(at);
        }

        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripMenuItem(UiText.Get("ToggleOverlay"), null, (s, e) => { Visible = !Visible; }));

            var maps = new ToolStripMenuItem(_cfg.AutoDetectMap ? UiText.Get("TemporaryMapMenu") : UiText.Get("ManualMapMenu"));
            foreach (MapEntry entry in _maps.Maps)
            {
                MapEntry local = entry;
                var item = new ToolStripMenuItem(local.Name, null, (s, e) =>
                {
                    _temporaryMap = _cfg.AutoDetectMap;
                    _cfg.ForcedMap = _cfg.AutoDetectMap ? "" : local.Key;
                    _trackedKey = local.Key;
                    _unsupported = false;
                    SetMap(local.Key);
                    BrowseWholeMap();
                    SaveConfig();
                });
                item.Checked = _map != null && _map.Key == local.Key;
                maps.DropDownItems.Add(item);
            }
            m.Items.Add(maps);

            var auto = new ToolStripMenuItem(UiText.Get("AutoMap"), null, (s, e) =>
            {
                _cfg.AutoDetectMap = !_cfg.AutoDetectMap;
                _temporaryMap = false;
                _cfg.ForcedMap = _cfg.AutoDetectMap ? "" : _trackedKey;
                _unsupported = _browse = _panning = false;
                _focus = null;
                SetMap(_trackedKey);
                if (_cfg.AutoDetectMap && !Directory.Exists(_cfg.LogsDir)) _cfg.LogsDir = Config.DetectLogsDir() ?? "";
                _logs.Monitor(_cfg.LogsDir, this, _cfg.AutoDetectMap ? (Action)PollLogs : null);
                PollLogs();
                Invalidate();
                SaveConfig();
            }) { Checked = _cfg.AutoDetectMap };
            m.Items.Add(auto);
            if (_cfg.AutoDetectMap)
            {
                string state = !Directory.Exists(_cfg.LogsDir) ? UiText.Get("ChooseLogsHint") :
                    _logs.ReadFailed ? UiText.Get("RetryingLogs") :
                    !_logs.FoundFile ? UiText.Get("WaitingForLog") :
                    _temporaryMap ? UiText.Get("TemporaryMapStatus") + _maps.Get(_trackedKey).Name :
                    _unsupported ? UiText.Get("NoImageStatus") + _logs.LastBundle :
                    _logs.LastBundle == null ? UiText.Get("WaitingForScene") : UiText.Get("DetectedMapStatus") + _maps.Get(_trackedKey).Name;
                m.Items.Add(new ToolStripMenuItem(state) { Enabled = false });
            }

            var rot = new ToolStripMenuItem(UiText.Get("RotateWithHeading"), null, (s, e) =>
            {
                _cfg.RotateWithHeading = !_cfg.RotateWithHeading;
                Invalidate();
                SaveConfig();
            }) { Checked = _cfg.RotateWithHeading };
            m.Items.Add(rot);

            var onlyGame = new ToolStripMenuItem(UiText.Get("OnlyInGame"), null, (s, e) =>
            {
                _cfg.ShowOnlyInGame = !_cfg.ShowOnlyInGame;
                _frontTimer.Enabled = _cfg.ShowOnlyInGame;
                if (!_cfg.ShowOnlyInGame) _inGame = true;
                if (!_cfg.ShowOnlyInGame) Visible = true;
                SaveConfig();
            }) { Checked = _cfg.ShowOnlyInGame };
            m.Items.Add(onlyGame);

            var quests = new ToolStripMenuItem(UiText.Get("ShowQuestMarkers"), null, (s, e) =>
            {
                _cfg.ShowQuests = !_cfg.ShowQuests;
                Invalidate();
                SaveConfig();
            }) { Checked = _cfg.ShowQuests };
            m.Items.Add(quests);

            var labels = new ToolStripMenuItem(UiText.Get("ShowMapLabels"), null, (s, e) =>
            {
                _cfg.ShowLabels = !_cfg.ShowLabels;
                Invalidate();
                SaveConfig();
            }) { Checked = _cfg.ShowLabels };
            m.Items.Add(labels);

            var extractNames = new ToolStripMenuItem(UiText.Get("ShowExtractNames"), null, (s, e) =>
            {
                _cfg.ShowExtractNames = !_cfg.ShowExtractNames;
                Invalidate();
                SaveConfig();
            }) { Checked = _cfg.ShowExtractNames };
            m.Items.Add(extractNames);

            var lockItem = new ToolStripMenuItem(UiText.Get("LockPosition"), null, (s, e) =>
            {
                _cfg.Locked = !_cfg.Locked;
                SaveConfig();
            }) { Checked = _cfg.Locked };
            m.Items.Add(lockItem);

            var autoStart = new ToolStripMenuItem(UiText.Get("StartWithWindows"), null, (s, e) =>
            {
                SetAutoStart(!IsAutoStartEnabled());
            }) { Checked = IsAutoStartEnabled(), CheckOnClick = false };
            m.Items.Add(autoStart);

            var size = new ToolStripMenuItem(UiText.Get("Size"));
            foreach (int p in new[] { 14, 18, 22, 26, 32 })
            {
                int q = p;
                var it = new ToolStripMenuItem(p + "%", null, (s, e) =>
                {
                    _cfg.SizePercent = q;
                    ApplySize(q);
                    ApplyShape();
                    Invalidate();
                    SaveConfig();
                });
                it.Checked = _cfg.SizePercent == q;
                size.DropDownItems.Add(it);
            }
            m.Items.Add(size);

            var op = new ToolStripMenuItem(UiText.Get("Opacity"));
            foreach (int p in new[] { 40, 55, 70, 80, 85, 100 })
            {
                int q = p;
                var it = new ToolStripMenuItem(p + "%", null, (s, e) =>
                {
                    _cfg.Opacity = q;
                    Opacity = q / 100.0;
                    SaveConfig();
                });
                it.Checked = _cfg.Opacity == q;
                op.DropDownItems.Add(it);
            }
            m.Items.Add(op);

            m.Items.Add(new ToolStripSeparator());
            var folders = new ToolStripMenuItem(UiText.Get("FolderSettings"));
            folders.DropDownItems.Add(new ToolStripMenuItem(UiText.Get("ChooseShotsFolder"), null, (s, e) =>
            {
                using (var picker = new FolderBrowserDialog { Description = UiText.Get("ShotsFolderDescription"), SelectedPath = _cfg.ScreenshotsDir })
                {
                    if (picker.ShowDialog() != DialogResult.OK) return;
                    _cfg.ScreenshotsDir = picker.SelectedPath;
                    _shots.Start(_cfg.ScreenshotsDir);
                    RestorePosition();
                    Invalidate();
                    SaveConfig();
                }
            }));
            folders.DropDownItems.Add(new ToolStripMenuItem(UiText.Get("ChooseLogFolder"), null, (s, e) =>
            {
                using (var picker = new FolderBrowserDialog { Description = UiText.Get("LogFolderDescription"), SelectedPath = _cfg.LogsDir })
                {
                    if (picker.ShowDialog() != DialogResult.OK) return;
                    _cfg.LogsDir = picker.SelectedPath;
                    _cfg.AutoDetectMap = true;
                    _shots.Start(_cfg.ScreenshotsDir);
                    RestorePosition();
                    Invalidate();
                    SaveConfig();
                }
            }));
            folders.DropDownItems.Add(new ToolStripMenuItem(UiText.Get("OpenShotsFolder"), null, (s, e) =>
            {
                if (Directory.Exists(_cfg.ScreenshotsDir)) Process.Start("explorer.exe", "\"" + _cfg.ScreenshotsDir + "\"");
            }));
            m.Items.Add(folders);
            m.Items.Add(new ToolStripMenuItem(UiText.Get("ReloadSettings"), null, (s, e) => ReloadFromDisk()));
            m.Items.Add(new ToolStripMenuItem(UiText.Get("ResetPosition"), null, (s, e) =>
            {
                _cfg.X = int.MinValue; _cfg.Y = int.MinValue;
                ApplyPosition();
                SaveConfig();
                Visible = true;
            }));
            m.Items.Add(new ToolStripMenuItem(UiText.Get("ReloadMarkers"), null, (s, e) => { ReloadMarkers(); Invalidate(); }));
            m.Items.Add(new ToolStripMenuItem(UiText.Get("QuestLookupShortcut"), null, (s, e) => ShowTasks()));
            m.Items.Add(new ToolStripMenuItem(UiText.Get("Collection"), null, (s, e) => ShowCollection()));
            m.Items.Add(new ToolStripMenuItem(UiText.Get("BrowseWholeMap"), null, (s, e) => BrowseWholeMap()));
            if (_browse)
                m.Items.Add(new ToolStripMenuItem(UiText.Get("ReturnToPosition"), null, (s, e) => ExitBrowse()));
            else if (_focus != null)
                m.Items.Add(new ToolStripMenuItem(UiText.Get("ReturnToPosition"), null, (s, e) => ClearFocus()));
            if (UiText.CanSwitchLanguage)
            {
                var language = new ToolStripMenuItem(UiText.Get("LanguageMenu"));
                AddLanguageChoice(language, UiText.Get("SystemLanguage"), UiText.SystemDefault);
                AddLanguageChoice(language, "简体中文", UiText.Chinese);
                AddLanguageChoice(language, "English", UiText.English);
                m.Items.Add(language);
            }
            m.Items.Add(new ToolStripMenuItem(UiText.Get("Exit"), null, (s, e) => Close()));
            return m;
        }

        void AddLanguageChoice(ToolStripMenuItem menu, string caption, string preference)
        {
            menu.DropDownItems.Add(new ToolStripMenuItem(caption, null, (s, e) =>
            {
                _cfg.Language = preference;
                SaveConfig();
                ApplyLanguage();
            }) { Checked = _cfg.Language == preference });
        }

        void ApplyLanguage()
        {
            if (!UiText.Apply(_cfg.Language)) return;

            if (_focus != null && _taskDb != null)
            {
                var task = _taskDb.Items.Find(t => IsTaskFocused(t.Id));
                if (task != null) _focus.Name = task.DisplayName;
            }
            if (_taskForm != null)
            {
                bool wasVisible = _taskForm.Visible;
                _taskForm.Dispose();
                _taskForm = null;
                if (wasVisible) ShowTasks();
            }
            if (_collectionForm != null)
            {
                bool wasVisible = _collectionForm.Visible;
                _collectionForm.Dispose();
                _collectionForm = null;
                if (wasVisible) ShowCollection();
            }
            Invalidate();
        }

        void ReloadFromDisk()
        {
            Config fresh = Config.Load(_cfgPath);
            _cfg.ScreenshotsDir = fresh.ScreenshotsDir;
            _cfg.LogsDir = fresh.LogsDir;
            _cfg.Language = fresh.Language;
            ApplyLanguage();
            _cfg.SizePercent = fresh.SizePercent;
            _cfg.Opacity = fresh.Opacity;
            _cfg.Zoom = fresh.Zoom;
            _cfg.RotateWithHeading = fresh.RotateWithHeading;
            _cfg.ShowOnlyInGame = fresh.ShowOnlyInGame;
            _cfg.AutoDetectMap = fresh.AutoDetectMap;
            _cfg.Locked = fresh.Locked;
            _cfg.ShowQuests = fresh.ShowQuests;
            _cfg.ShowLabels = fresh.ShowLabels;
            _cfg.ShowExtractNames = fresh.ShowExtractNames;
            _cfg.Debug = fresh.Debug;
            _cfg.ForcedMap = fresh.ForcedMap;
            _cfg.LastMap = fresh.LastMap;
            _cfg.X = fresh.X;
            _cfg.Y = fresh.Y;
            Log.Enabled = _cfg.Debug;

            ApplySize(_cfg.SizePercent);
            Opacity = Math.Max(0.2, Math.Min(1.0, _cfg.Opacity / 100.0));
            ApplyPosition();
            _shots.Start(_cfg.ScreenshotsDir);
            if (_cfg.AutoDetectMap) _cfg.ForcedMap = "";
            _browse = false;
            _focus = null;
            _panning = false;

            string mapKey = !string.IsNullOrEmpty(_cfg.ForcedMap) ? _cfg.ForcedMap : _cfg.LastMap;
            if (string.IsNullOrEmpty(mapKey) && _map != null) mapKey = _map.Key;
            if (string.IsNullOrEmpty(mapKey) && _maps.Maps.Count > 0) mapKey = _maps.Maps[0].Key;
            if (!string.IsNullOrEmpty(mapKey)) SetMap(mapKey);
            ReloadMarkers();
            _trackedKey = _map.Key;
            RestorePosition();
            _frontTimer.Enabled = _cfg.ShowOnlyInGame;
            PollForeground();
            if (!_cfg.ShowOnlyInGame) Visible = true;
            else if (!_suppressHide) Visible = _inGame;
            Log.Write("configuration reloaded");
            Invalidate();
        }

        void SaveConfig()
        {
            try
            {
                if (MostlyOnScreen(Location)) { _cfg.X = Location.X; _cfg.Y = Location.Y; }
                else { _cfg.X = int.MinValue; _cfg.Y = int.MinValue; }
                _cfg.Save(_cfgPath);
            }
            catch (Exception ex) { Log.Write("config save failed: " + ex.Message); }
        }

        static Icon BuildIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Color.FromArgb(255, 24, 30, 40))) g.FillEllipse(b, 1, 1, 30, 30);
                using (var p = new Pen(Color.FromArgb(255, 255, 214, 102), 2f)) g.DrawEllipse(p, 2.5f, 2.5f, 27f, 27f);
                using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[]
                {
                    new PointF(16f, 7f), new PointF(10f, 21f), new PointF(16f, 17.5f), new PointF(22f, 21f)
                });
                IntPtr h = bmp.GetHicon();
                try
                {
                    Icon borrowed = Icon.FromHandle(h);
                    return (Icon)borrowed.Clone();
                }
                finally { Native.DestroyIcon(h); }
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RegisterHotKey(Handle, HOTKEY_ID, 0x0002 | 0x0001, (uint)Keys.M);      // Ctrl+Alt+M
            Native.RegisterHotKey(Handle, HOTKEY_TASKS, 0x0002 | 0x0001, (uint)Keys.Q);   // Ctrl+Alt+Q
        }

        void ShowTasks()
        {
            if (_taskForm == null)
            {
                if (_taskDb == null)
                {
                    string dir = Path.GetDirectoryName(Application.ExecutablePath);
                    _taskDb = TaskDb.Load(Path.Combine(dir, "tasks.tsv"));
                }
                _taskForm = new TaskForm(_taskDb, () => _map == null ? "" : _map.Name,
                    (id, name) => LocateTask(id, name), id => IsTaskFocused(id));
            }
            if (!_taskForm.Visible) _taskForm.Show();
            if (_taskForm.WindowState == FormWindowState.Minimized) _taskForm.WindowState = FormWindowState.Normal;
            _taskForm.Activate();
            _taskForm.FocusSearch(null);
        }

        void ShowCollection()
        {
            try
            {
                if (_collectionForm == null)
                {
                    if (_collectionData == null)
                    {
                        string dir = Path.GetDirectoryName(Application.ExecutablePath);
                        _collectionData = CollectionData.Load(dir);
                    }
                    _collectionForm = new CollectionForm(_collectionData);
                }
                if (!_collectionForm.Visible) _collectionForm.Show();
                if (_collectionForm.WindowState == FormWindowState.Minimized) _collectionForm.WindowState = FormWindowState.Normal;
                _collectionForm.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, UiText.Get("Collection"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_HOTKEY = 0x0312;
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_ID) Visible = !Visible;
                else if (id == HOTKEY_TASKS) ShowTasks();
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _paintResources != null) _paintResources.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveConfig();
            try { Native.UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
            try { Native.UnregisterHotKey(Handle, HOTKEY_TASKS); } catch { }
            if (_taskForm != null) { try { _taskForm.Dispose(); } catch { } }
            if (_collectionForm != null) { try { _collectionForm.Dispose(); } catch { } }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            if (_trayIcon != null) _trayIcon.Dispose();
            if (_shots != null) _shots.Dispose();
            _logs.Dispose();
            _frontTimer.Dispose();
            if (_map != null && _map.Image != null) { _map.Image.Dispose(); _map.Image = null; }
            base.OnFormClosing(e);
        }
    }
}
