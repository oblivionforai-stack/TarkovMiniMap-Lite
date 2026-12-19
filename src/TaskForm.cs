using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace TarkovMiniMap
{
    public sealed class TaskItem
    {
        public string Id, Name, En, Trader, Map, Level, Loyalty, Objectives, Unlock, Items, Prev;
        public string Hay;
        public string DisplayName => UiText.IsEnglish && !string.IsNullOrWhiteSpace(En) ? En : Name;
        public override string ToString()
        {
            string trader = string.IsNullOrEmpty(Trader) ? "" : " · " + Trader;
            return DisplayName + trader + (string.IsNullOrEmpty(Map) ? "" : "  [" + Map + "]");
        }
    }

    public sealed class TaskDb
    {
        public readonly List<TaskItem> Items = new List<TaskItem>();
        public string SourcePath;

        public static TaskDb Load(string path)
        {
            var db = new TaskDb { SourcePath = path };
            if (!File.Exists(path)) return db;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] f = raw.Split('\t');
                if (f.Length < 8) continue;
                var t = new TaskItem
                {
                    Id = f[0], Name = f[1], En = f[2], Trader = f[3], Map = f[4],
                    Level = f[5], Loyalty = f[6], Objectives = f[7],
                    Unlock = f.Length > 8 ? f[8] : "",
                    Items = f.Length > 9 ? f[9] : "",
                    Prev = f.Length > 10 ? f[10] : "",
                };
                t.Hay = (t.Name + " " + t.En + " " + t.Trader + " " + t.Map + " " + t.Objectives + " " +
                         t.Unlock + " " + t.Items + " " + t.Prev).ToLowerInvariant();
                db.Items.Add(t);
            }
            db.Items.Sort((a, b) =>
            {
                int c = string.Compare(a.Map, b.Map, StringComparison.Ordinal);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });
            return db;
        }
    }

    public sealed class TaskForm : Form
    {
        readonly TaskDb _db;
        readonly Func<string> _currentMapName;
        readonly Action<string, string> _onLocate;
        readonly Func<string, bool> _isFocused;
        readonly TextBox _search;
        readonly CheckBox _onlyMap;
        readonly ListBox _list;
        readonly TextBox _detail;
        readonly Label _status;
        readonly Button _locate;

        public TaskForm(TaskDb db, Func<string> currentMapName, Action<string, string> onLocate, Func<string, bool> isFocused)
        {
            _db = db;
            _currentMapName = currentMapName;
            _onLocate = onLocate;
            _isFocused = isFocused;

            Text = UiText.Get("QuestWindowTitle");
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(980, 640);
            MinimumSize = new Size(680, 420);
            KeyPreview = true;
            Font = new Font("Microsoft YaHei UI", 9f);

            var top = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 6) };
            _search = new TextBox { Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 11f) };
            _onlyMap = new CheckBox { Text = UiText.Get("CurrentMapOnly"), AutoSize = true, Dock = DockStyle.Right, Padding = new Padding(8, 6, 0, 0) };
            top.Controls.Add(_search);
            top.Controls.Add(_onlyMap);

            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 380, FixedPanel = FixedPanel.Panel1 };
            _list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Microsoft YaHei UI", 10f), HorizontalScrollbar = true };
            _detail = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None, Font = new Font("Microsoft YaHei UI", 10f), BackColor = Color.FromArgb(28, 30, 34),
                ForeColor = Color.FromArgb(232, 232, 232),
            };
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
            _locate = new Button
            {
                Text = UiText.Get("LocateQuest"), Dock = DockStyle.Bottom, Height = 38,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold), Enabled = false,
            };
            _locate.Click += (s, e) =>
            {
                var t = _list.SelectedItem as TaskItem;
                if (t != null && _onLocate != null)
                {
                    _onLocate(t.Id, t.DisplayName);
                    UpdateLocateButton();
                }
            };
            right.Controls.Add(_detail);
            right.Controls.Add(_locate);
            split.Panel1.Controls.Add(_list);
            split.Panel2.Controls.Add(right);

            _status = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0), ForeColor = Color.DimGray };

            Controls.Add(split);
            Controls.Add(top);
            Controls.Add(_status);

            _search.TextChanged += (s, e) => ApplyFilter();
            _onlyMap.CheckedChanged += (s, e) => ApplyFilter();
            _list.SelectedIndexChanged += (s, e) => { ShowDetail(); UpdateLocateButton(); };
            Activated += (s, e) => UpdateLocateButton();
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
            Shown += (s, e) => { _search.Focus(); _search.SelectAll(); ApplyFilter(); };

            ApplyFilter();
        }

        public void FocusSearch(string preset = null)
        {
            if (!string.IsNullOrEmpty(preset)) _search.Text = preset;
            _search.Focus();
            _search.SelectAll();
        }

        void ApplyFilter()
        {
            string q = _search.Text.Trim().ToLowerInvariant();
            string cur = _onlyMap.Checked ? (_currentMapName == null ? "" : _currentMapName()) : null;

            var shown = new List<TaskItem>();
            foreach (TaskItem t in _db.Items)
            {
                if (cur != null && !string.IsNullOrEmpty(cur) && t.Map.IndexOf(cur, StringComparison.Ordinal) < 0) continue;
                if (q.Length > 0)
                {
                    bool ok = true;
                    foreach (string token in q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (t.Hay.IndexOf(token, StringComparison.Ordinal) < 0) { ok = false; break; }
                    }
                    if (!ok) continue;
                }
                shown.Add(t);
            }

            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (TaskItem t in shown) _list.Items.Add(t);
            _list.EndUpdate();

            _status.Text = string.Format(UiText.Get("QuestSummary"), _db.Items.Count, shown.Count);
            _locate.Enabled = _list.Items.Count > 0;
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            else _detail.Text = _db.Items.Count == 0 ? UiText.Get("MissingQuestData") : UiText.Get("NoMatchingQuests");
        }

        void UpdateLocateButton()
        {
            var t = _list.SelectedItem as TaskItem;
            bool focused = t != null && _isFocused != null && _isFocused(t.Id);
            _locate.Enabled = t != null;
            _locate.Text = focused ? UiText.Get("ClearQuestLocation") : UiText.Get("LocateQuest");
        }

        void ShowDetail()
        {
            var t = _list.SelectedItem as TaskItem;
            if (t == null) return;
            var sb = new StringBuilder();
            string alternateName = UiText.IsEnglish ? t.Name : t.En;
            sb.AppendLine(t.DisplayName + (string.IsNullOrWhiteSpace(alternateName) || alternateName == t.DisplayName ? "" : "   " + alternateName));
            sb.AppendLine();
            sb.AppendLine(UiText.Get("TraderLabel") + t.Trader + UiText.Get("MapLabel") + t.Map + UiText.Get("LevelLabel") + t.Level +
                          (string.IsNullOrEmpty(t.Loyalty) ? "" : UiText.Get("LoyaltyLabel") + t.Loyalty));
            if (!string.IsNullOrEmpty(t.Unlock))
            {
                sb.AppendLine((t.Unlock.IndexOf("解锁", StringComparison.Ordinal) >= 0 ? UiText.Get("UnlockLabel") : UiText.Get("NoteLabel")) + t.Unlock);
            }
            if (!string.IsNullOrEmpty(t.Items))
            {
                sb.AppendLine();
                sb.AppendLine(UiText.Get("RequiredItems"));
                foreach (string part in t.Items.Split(new[] { " ; " }, StringSplitOptions.RemoveEmptyEntries))
                    sb.AppendLine("  · " + part.Trim());
            }
            sb.AppendLine();
            sb.AppendLine(UiText.Get("QuestObjectives"));
            if (string.IsNullOrEmpty(t.Objectives)) sb.AppendLine(UiText.Get("NoObjectives"));
            else
            {
                foreach (string part in t.Objectives.Split(new[] { " \u2022 " }, StringSplitOptions.RemoveEmptyEntries))
                    sb.AppendLine("  · " + part.Trim());
            }
            if (!string.IsNullOrEmpty(t.Prev))
            {
                sb.AppendLine();
                sb.AppendLine(UiText.Get("PrerequisiteQuests"));
                sb.AppendLine("  " + t.Prev);
            }
            _detail.Text = sb.ToString().Replace("\n", "\r\n");
            _detail.SelectionStart = 0;
            _detail.ScrollToCaret();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
