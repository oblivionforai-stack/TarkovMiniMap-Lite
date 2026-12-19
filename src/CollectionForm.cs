using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace TarkovMiniMap
{
    internal sealed class CollectionForm : Form
    {
        readonly CollectionData _data;
        readonly TextBox _search;
        readonly ComboBox _sourceFilter;
        readonly CheckBox _onlyFoundInRaid;
        readonly ListView _list;
        readonly TextBox _details;
        readonly NumericUpDown _have;
        readonly Label _status;
        readonly Label _countCaption;
        CollectionRequirement _selected;
        bool _binding;
        string _statusNote;

        public CollectionForm(CollectionData data)
        {
            _data = data ?? throw new ArgumentNullException("data");
            Text = UiText.Get("CollectionWindowTitle");
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1080, 680);
            MinimumSize = new Size(760, 480);
            KeyPreview = true;
            Font = new Font("Microsoft YaHei UI", 9f);

            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 86,
                Padding = new Padding(10, 8, 10, 6),
                ColumnCount = 1,
                RowCount = 3,
            };
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var filterRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            _search = new TextBox { Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 10f) };
            _sourceFilter = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _sourceFilter.Items.AddRange(new object[] { UiText.Get("AllSources"), UiText.Get("QuestSource"), UiText.Get("HideoutSource") });
            _sourceFilter.SelectedIndex = 0;
            filterRow.Controls.Add(_search, 0, 0);
            filterRow.Controls.Add(_sourceFilter, 1, 0);
            top.Controls.Add(filterRow, 0, 0);

            _onlyFoundInRaid = new CheckBox { Text = UiText.Get("FoundInRaidOnly"), AutoSize = true, Anchor = AnchorStyles.Left };
            top.Controls.Add(_onlyFoundInRaid, 0, 1);
            var description = new Label
            {
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                ForeColor = Color.DimGray,
                Text = UiText.Get("CollectionDescription"),
            };
            top.Controls.Add(description, 0, 2);

            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 570, FixedPanel = FixedPanel.Panel1 };
            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                MultiSelect = false,
                UseCompatibleStateImageBehavior = false,
            };
            _list.Columns.Add(UiText.Get("SourceRequirement"), 370);
            _list.Columns.Add(UiText.Get("Type"), 72);
            _list.Columns.Add(UiText.Get("Quantity"), 88, HorizontalAlignment.Right);
            split.Panel1.Controls.Add(_list);

            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
            _details = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                Font = new Font("Microsoft YaHei UI", 10f),
                BackColor = Color.FromArgb(28, 30, 34),
                ForeColor = Color.FromArgb(232, 232, 232),
            };
            var countPanel = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(0, 8, 0, 0) };
            _have = new NumericUpDown
            {
                Dock = DockStyle.Right,
                Width = 118,
                Minimum = 0,
                Maximum = 0,
                ThousandsSeparator = true,
                TextAlign = HorizontalAlignment.Right,
                Enabled = false,
            };
            _countCaption = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = UiText.Get("CollectedCount") };
            countPanel.Controls.Add(_countCaption);
            countPanel.Controls.Add(_have);
            right.Controls.Add(_details);
            right.Controls.Add(countPanel);
            split.Panel2.Controls.Add(right);

            _status = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 25,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0),
                ForeColor = Color.DimGray,
            };
            Controls.Add(split);
            Controls.Add(top);
            Controls.Add(_status);

            _search.TextChanged += (s, e) => RefreshList();
            _sourceFilter.SelectedIndexChanged += (s, e) => RefreshList();
            _onlyFoundInRaid.CheckedChanged += (s, e) => RefreshList();
            _list.SelectedIndexChanged += (s, e) => ShowSelected();
            _have.ValueChanged += OnHaveChanged;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
            Shown += (s, e) => { _search.Focus(); _search.SelectAll(); };

            RefreshList();
        }

        void RefreshList(string preferredKey = null)
        {
            if (_list == null) return;
            string query = _search.Text.Trim().ToLowerInvariant();
            int sourceIndex = _sourceFilter.SelectedIndex;
            var matches = new List<CollectionRequirement>();
            foreach (CollectionRequirement item in _data.Requirements)
            {
                if (sourceIndex == 1 && item.Source != "task") continue;
                if (sourceIndex == 2 && item.Source != "hideout") continue;
                if (_onlyFoundInRaid.Checked && !item.FoundInRaid) continue;
                if (query.Length > 0)
                {
                    bool matched = true;
                    foreach (string token in query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (item.SearchIndex.IndexOf(token, StringComparison.Ordinal) < 0) { matched = false; break; }
                    }
                    if (!matched) continue;
                }
                matches.Add(item);
            }

            _list.BeginUpdate();
            _list.Items.Clear();
            ListViewItem selectedRow = null;
            foreach (CollectionRequirement item in matches)
            {
                string title = string.IsNullOrEmpty(item.CardTitle) ? item.RowTitle : item.CardTitle + " — " + item.RowTitle;
                var row = new ListViewItem(title);
                row.SubItems.Add(item.Source == "task" ? UiText.Get("QuestSource") : UiText.Get("HideoutSource"));
                row.SubItems.Add(item.Have.ToString(CultureInfo.InvariantCulture) + " / " + item.Needed.ToString(CultureInfo.InvariantCulture));
                row.Tag = item;
                _list.Items.Add(row);
                if (!string.IsNullOrEmpty(preferredKey) && item.Key == preferredKey) selectedRow = row;
            }
            if (selectedRow == null && _list.Items.Count > 0) selectedRow = _list.Items[0];
            if (selectedRow != null)
            {
                selectedRow.Selected = true;
                selectedRow.Focused = true;
            }
            _list.EndUpdate();
            if (selectedRow != null) ShowSelected();

            long collected = 0, total = 0;
            foreach (CollectionRequirement item in _data.Requirements)
            {
                collected += item.Have;
                total += item.Needed;
            }
            string summary = string.Format(CultureInfo.InvariantCulture,
                UiText.Get("CollectionSummary"), matches.Count, _data.Requirements.Count, collected, total);
            _status.Text = string.IsNullOrEmpty(_statusNote) ? summary : summary + "　|　" + _statusNote;
            if (_list.Items.Count == 0)
            {
                _selected = null;
                _binding = true;
                _have.Enabled = false;
                _have.Value = 0;
                _have.Maximum = 0;
                _details.Text = UiText.Get("NoMatchingRequirements");
                _countCaption.Text = UiText.Get("CollectedCount");
                _binding = false;
            }
        }

        void ShowSelected()
        {
            ListViewItem row = _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0];
            var item = row == null ? null : row.Tag as CollectionRequirement;
            _selected = item;
            _binding = true;
            try
            {
                if (item == null)
                {
                    _have.Enabled = false;
                    _have.Value = 0;
                    _have.Maximum = 0;
                    _details.Text = UiText.Get("SelectRequirement");
                    _countCaption.Text = UiText.Get("CollectedCount");
                    return;
                }

                _have.Enabled = true;
                _have.Value = 0;
                _have.Maximum = item.Needed;
                _have.Value = Math.Min(item.Have, item.Needed);
                _countCaption.Text = string.Format(CultureInfo.CurrentCulture, UiText.Get("CollectedCountRange"), item.Needed);

                var sb = new StringBuilder();
                sb.AppendLine(item.CardTitle);
                if (!string.IsNullOrEmpty(item.RowTitle)) sb.AppendLine(item.RowTitle);
                sb.AppendLine();
                sb.AppendLine(UiText.Get("SourceLabel") + (item.Source == "task" ? UiText.Get("QuestSource") : UiText.Get("HideoutSource")) + UiText.Get("SeasonCollection"));
                sb.AppendLine(UiText.Get("RequiredQuantityLabel") + item.Needed.ToString("N0", CultureInfo.CurrentCulture));
                sb.AppendLine(UiText.Get("FoundInRaidLabel") + (item.FoundInRaid ? UiText.Get("Yes") : UiText.Get("NotRequired")));
                sb.AppendLine("Collector：" + (item.Collector ? UiText.Get("Yes") : UiText.Get("No")));
                if (!string.IsNullOrEmpty(item.PrestigeLevels)) sb.AppendLine(UiText.Get("PrestigeLevelLabel") + item.PrestigeLevels);
                if (!string.IsNullOrEmpty(item.Level)) sb.AppendLine(UiText.Get("RequirementLevelLabel") + item.Level);
                if (!string.IsNullOrEmpty(item.ItemId)) sb.AppendLine(UiText.Get("ItemIdLabel") + item.ItemId);
                if (!string.IsNullOrEmpty(item.TaskId)) sb.AppendLine(UiText.Get("QuestIdLabel") + item.TaskId);
                if (!string.IsNullOrEmpty(item.StorylineId)) sb.AppendLine("Storyline ID：" + item.StorylineId);
                if (!string.IsNullOrEmpty(item.ObjectiveId)) sb.AppendLine("Objective ID：" + item.ObjectiveId);
                if (!string.IsNullOrEmpty(item.ModuleId)) sb.AppendLine(UiText.Get("ModuleIdLabel") + item.ModuleId);
                if (!string.IsNullOrEmpty(item.GroupId)) sb.AppendLine(UiText.Get("GroupIdLabel") + item.GroupId);
                sb.AppendLine();
                sb.AppendLine(UiText.Get("RelatedSearchText"));
                sb.AppendLine(string.IsNullOrEmpty(item.SearchText) ? UiText.Get("None") : item.SearchText);
                sb.AppendLine();
                sb.AppendLine(UiText.Get("RequirementKeyLabel") + item.Key);
                _details.Text = sb.ToString().Replace("\n", "\r\n");
                _details.SelectionStart = 0;
                _details.ScrollToCaret();
            }
            finally { _binding = false; }
        }

        void OnHaveChanged(object sender, EventArgs e)
        {
            if (_binding || _selected == null) return;
            CollectionRequirement item = _selected;
            item.Have = Decimal.ToInt32(_have.Value);
            try
            {
                _data.SaveProgress();
                _statusNote = UiText.Get("ProgressSaved");
            }
            catch (Exception ex)
            {
                _statusNote = UiText.Get("ProgressSaveFailed");
                MessageBox.Show(this,
                    UiText.Get("ProgressSaveFailedHint") + ex.Message,
                    UiText.Get("SaveFailedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshList(item.Key);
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
