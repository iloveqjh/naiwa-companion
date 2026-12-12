// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class ConversionForm : UtilityForm
    {
        private sealed class Entry
        {
            internal string Source, Format, Output;
            internal string Blocker = "", Error = "", Warning = "";
            internal bool Cancelled, ManualFormat;
        }

        private sealed class FormatOption
        {
            internal readonly string Format;
            private readonly string label;

            internal FormatOption(string format, string label)
            {
                Format = format;
                this.label = label;
            }

            public override string ToString() { return label; }
        }

        private readonly ListView files = new FileList();
        private readonly ComboBox formats = new ComboBox();
        private readonly ComboBox presets = new ComboBox();
        private readonly TextBox destination = new TextBox();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly List<string> deferred = new List<string>();
        private readonly LocalData<ConverterTools> tools;
        private readonly ConversionPresetStore presetStore;
        private readonly Label count, summary, note, scope, empty, presetDetails;
        private readonly Button start, add, remove, chooseDirectory, configure, cancel, reveal, applyPreset, managePresets;
        private readonly Panel dropZone;
        private readonly Button requeue, clearCompleted;
        private CancellationTokenSource cancellation;
        private Task<ConversionReceipt> workTask;
        private bool updatingFormats, updatingQueue, running, stopping;
        internal event EventHandler Finished;
        internal string CompletionMessage;

        internal ConversionForm(bool ephemeral, ConversionPresetStore presetStore = null) : base("奶蛙 · 文件转换", 728, 598)
        {
            tools = ConverterTools.Load(ephemeral);
            this.presetStore = presetStore ?? ConversionPresetStore.Load(ephemeral);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            Rectangle screen = Screen.FromPoint(MousePosition).WorkingArea;
            ClientSize = new Size(Math.Min(U(728), screen.Width - U(22)), Math.Min(U(598), screen.Height - U(54)));
            MinimumSize = new Size(Math.Min(U(624), screen.Width), Math.Min(U(510), screen.Height));

            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
                Padding = new Padding(U(22), U(17), U(22), U(13))
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int minimumContentHeight = layout.Padding.Vertical + U(106);
            foreach (int height in new[] { 55, 74, 49, 0, 12, 165, 57 })
            {
                if (height == 0) layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                else
                {
                    int pixels = U(height);
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, pixels));
                    minimumContentHeight += pixels;
                }
            }
            Controls.Add(layout);
            AutoScrollMinSize = new Size(0, minimumContentHeight);

            Panel header = AddSection(layout, 0, new Panel());
            Ui.Header(Place(header, Ui.Label("文件转换"), 0, 0, 240, 40), Symbol.Convert);
            configure = Place(header, Ui.Button("转换工具"), 0, 1, 102, 36, true);
            configure.Click += delegate { ConfigureTools(); };

            dropZone = AddSection(layout, 1, Ui.Card());
            dropZone.BackColor = Ui.Soft;
            Label dropTitle = Place(dropZone, Ui.Label("拖入文件", Ui.Heading, Ui.Deep), 18, 10, 260, 26);
            Label extensions = Place(dropZone, Ui.Label("文档、PDF、图片和音视频", Ui.Small, Ui.Muted), 18, 40, 300, 22);
            add = Place(dropZone, Ui.Button("选择文件…"), 18, 18, 115, 38, true);
            add.Click += delegate { BrowseFiles(); };

            Panel queue = AddSection(layout, 2, new Panel());
            count = Place(queue, Ui.Label("转换队列", Ui.Heading), 0, 12, 190, 30);
            requeue = Place(queue, Ui.Button("再转所选"), 226, 8, 102, 33, true);
            requeue.Click += delegate { RequeueSelected(); };
            clearCompleted = Place(queue, Ui.Button("移出已完成"), 111, 8, 106, 33, true);
            clearCompleted.Click += delegate { RemoveSelected(true); };
            remove = Place(queue, Ui.Button("移除所选"), 0, 8, 102, 33, true);
            remove.Click += delegate { RemoveSelected(); };

            files.View = View.Details;
            files.FullRowSelect = true;
            files.HideSelection = false;
            files.MultiSelect = true;
            files.ShowItemToolTips = true;
            files.AccessibleName = "转换文件列表";
            Ui.StyleList(files);
            foreach (string title in new[] { "文件", "目标格式", "状态", "结果" }) files.Columns.Add(title);
            Panel queueSurface = AddSection(layout, 3, Ui.Card());
            files.Dock = DockStyle.Fill;
            queueSurface.Controls.Add(files);
            empty = Ui.Label("还没有要转换的文件", Ui.Body, Ui.Muted);
            empty.AutoSize = false;
            empty.Dock = DockStyle.Fill;
            empty.ForeColor = Ui.Muted;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            queueSurface.Controls.Add(empty);
            files.SizeChanged += delegate { ResizeColumns(); };
            files.SelectedIndexChanged += delegate { if (!updatingQueue) UpdateSelection(); };
            files.DoubleClick += delegate { ShowRowDetails(); };
            files.KeyDown += FilesKeyDown;

            Panel options = AddSection(layout, 5, Ui.Card());
            Place(options, Ui.Label("转成", Ui.Caption), 16, 13, 74, 25);
            formats.DropDownStyle = ComboBoxStyle.DropDownList;
            formats.AccessibleName = "目标格式";
            Place(options, formats, 87, 8, 185, 30);
            scope = Place(options, Ui.Label("", Ui.Small, Ui.Muted), 287, 11, 310, 23, stretch: true);
            formats.SelectedIndexChanged += delegate { ApplyFormat(); };

            Place(options, Ui.Label("预设", Ui.Caption), 16, 51, 74, 25);
            presets.DropDownStyle = ComboBoxStyle.DropDownList;
            presets.DropDownWidth = U(310);
            presets.AccessibleName = "转换预设";
            Place(options, presets, 87, 46, 185, 28);
            applyPreset = Place(options, Ui.Button("应用"), 284, 42, 78, 36);
            applyPreset.AccessibleName = "应用预设";
            applyPreset.Click += delegate { ApplyPreset(); };
            managePresets = Place(options, Ui.Button("管理…"), 373, 42, 90, 36);
            managePresets.AccessibleName = "管理预设";
            managePresets.Click += delegate { ManagePresets(); };
            presetDetails = Place(options, Ui.Label("", Ui.Small, Ui.Muted), 477, 51, 192, 24, stretch: true, rightInset: 12);
            presetDetails.AutoEllipsis = true;
            presets.SelectedIndexChanged += delegate { UpdatePresetActions(); };
            ReloadPresets(null);

            Place(options, Ui.Label("保存到", Ui.Caption), 16, 91, 74, 25);
            destination.Text = StoragePaths.Current.ConversionDirectory;
            destination.AccessibleName = "转换输出文件夹";
            Place(options, destination, 87, 86, 475, 30, stretch: true, rightInset: 120);
            chooseDirectory = Place(options, Ui.Button("浏览…"), 12, 83, 98, 35, true);
            chooseDirectory.Click += delegate { BrowseFolder(); };
            note = Place(options, Ui.Label("", Ui.Small, Ui.Muted), 16, 126, 640, 39, stretch: true, rightInset: 12);
            note.AccessibleName = "转换说明";

            Panel footer = AddSection(layout, 6, new Panel());
            summary = Place(footer, Ui.Label("原文件保留，结果校验后另存。", Ui.Small, Ui.Muted), 0, 7, 425, 35, stretch: true, rightInset: 258);
            summary.AccessibleName = "转换状态";
            progress.Style = ProgressBarStyle.Continuous;
            progress.AccessibleName = "转换进度";
            progress.Visible = false;
            Place(footer, progress, 0, 44, 425, 6, stretch: true, rightInset: 258);
            start = Place(footer, Ui.Button("开始转换", true), 0, 10, 124, 37, true);
            start.AccessibleName = "开始转换";
            start.Click += async delegate { await StartConversion(); };
            cancel = Place(footer, Ui.Button("取消转换"), 0, 10, 124, 37, true);
            cancel.Click += delegate { CancelConversion(); };
            reveal = Place(footer, Ui.Button("定位结果"), 134, 10, 112, 37, true);
            reveal.Click += delegate { RevealResult(ResultEntry()); };

            AttachDrop(this);
            AttachDrop(files);
            AttachDrop(empty);
            AttachDrop(dropZone);
            AttachDrop(dropTitle);
            AttachDrop(extensions);
            ResizeColumns();
            SetBusy(false);
        }

        private T AddSection<T>(TableLayoutPanel layout, int row, T section) where T : Control
        {
            section.Dock = DockStyle.Fill;
            section.Margin = Padding.Empty;
            section.Size = new Size(Math.Max(U(420), ClientSize.Width - U(44)), U(48));
            layout.Controls.Add(section, 0, row);
            return section;
        }

        private T Place<T>(Control parent, T control, int x, int y, int width, int height, bool right = false, bool stretch = false, int rightInset = 0) where T : Control
        {
            control.AutoSize = false;
            control.SetBounds(right ? parent.ClientSize.Width - U(x + width) : U(x), U(y),
                stretch ? Math.Max(1, parent.ClientSize.Width - U(x + rightInset)) : U(width), U(height));
            parent.Controls.Add(control);
            control.Anchor = AnchorStyles.Top | (right ? AnchorStyles.Right : AnchorStyles.Left);
            if (stretch) control.Anchor |= AnchorStyles.Right;
            Label label = control as Label;
            if (label != null) label.UseMnemonic = false;
            return control;
        }

        private void ResizeColumns()
        {
            int width = files.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - U(3);
            if (width < U(344)) return;
            files.Columns[1].Width = U(90);
            files.Columns[2].Width = U(96);
            int free = width - files.Columns[1].Width - files.Columns[2].Width;
            files.Columns[0].Width = free * 58 / 100;
            files.Columns[3].Width = free - files.Columns[0].Width;
        }

        private void AttachDrop(Control surface)
        {
            surface.AllowDrop = true;
            surface.DragEnter += DragFeedback;
            surface.DragOver += DragFeedback;
            surface.DragLeave += delegate { dropZone.BackColor = Ui.Soft; };
            surface.DragDrop += delegate(object sender, DragEventArgs e)
            {
                dropZone.BackColor = Ui.Soft;
                AddFiles(e.Data.GetData(DataFormats.FileDrop) as string[]);
            };
        }

        private void DragFeedback(object sender, DragEventArgs e)
        {
            bool accepts = e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffect & DragDropEffects.Copy) != 0;
            e.Effect = accepts ? DragDropEffects.Copy : DragDropEffects.None;
            dropZone.BackColor = accepts ? Ui.Border : Ui.Soft;
        }

        private void BrowseFiles()
        {
            using (OpenFileDialog dialog = new OpenFileDialog { Multiselect = true, Title = "选择要转换的文件", Filter = "所有文件|*.*" })
                if (dialog.ShowDialog(this) == DialogResult.OK) AddFiles(dialog.FileNames);
        }

        private void BrowseFolder()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "选择转换结果的保存位置", SelectedPath = destination.Text })
                if (dialog.ShowDialog(this) == DialogResult.OK) destination.Text = dialog.SelectedPath;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.O))
            {
                BrowseFiles();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void FilesKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                ShowRowDetails();
                e.Handled = true;
            }
            if (e.KeyCode == Keys.Delete && !running)
            {
                RemoveSelected();
                e.Handled = true;
            }
            if (e.Control && e.KeyCode == Keys.A)
            {
                updatingQueue = true;
                foreach (ListViewItem row in files.Items) row.Selected = true;
                updatingQueue = false;
                UpdateSelection();
                e.Handled = true;
            }
        }

        internal void AddFiles(string[] paths)
        {
            if (paths == null || paths.Length == 0 || stopping) return;
            if (running)
            {
                deferred.AddRange(paths);
                SetSummary("本批结束后加入 " + deferred.Count + " 项。", false);
                return;
            }

            HashSet<string> existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ListViewItem row in files.Items) existing.Add(((Entry)row.Tag).Source);

            List<Entry> incoming = new List<Entry>();
            int skipped = 0, duplicates = 0;
            foreach (string path in paths)
            {
                if (!File.Exists(path) || Conversion.Targets(path).Count == 0)
                {
                    skipped++;
                    continue;
                }
                string fullPath = Path.GetFullPath(path);
                if (!existing.Add(fullPath))
                {
                    duplicates++;
                    continue;
                }
                incoming.Add(new Entry { Source = fullPath });
            }

            Dictionary<string, string> availability = new Dictionary<string, string>();
            List<Entry> pending = new List<Entry>();
            foreach (ListViewItem row in PendingRows()) pending.Add((Entry)row.Tag);
            string preferred = SameFormat(pending);
            List<string> common = CommonFormats(incoming);
            string defaultFormat = FirstAvailable(common, incoming, availability);
            if (preferred != null && common.Contains(preferred) && AllAvailable(incoming, preferred, availability)) defaultFormat = preferred;

            files.BeginUpdate();
            try
            {
                foreach (Entry entry in incoming)
                {
                    List<string> choices = Conversion.Targets(entry.Source);
                    entry.Format = defaultFormat ?? FirstAvailable(choices, new[] { entry }, availability) ?? choices[0];
                    entry.Blocker = Availability(entry, entry.Format, availability);
                    ListViewItem row = new ListViewItem(new[] { Path.GetFileName(entry.Source), "", "", "" }) { Tag = entry };
                    PaintRow(row);
                    files.Items.Add(row);
                }
            }
            finally { files.EndUpdate(); }

            if (skipped + duplicates > 0)
            {
                List<string> parts = new List<string> { "加入 " + incoming.Count + " 个文件" };
                if (duplicates > 0) parts.Add(duplicates + " 个已在队列中");
                if (skipped > 0) parts.Add(skipped + " 项不支持或已移走");
                SetSummary(String.Join("，", parts.ToArray()) + "。", skipped > 0);
            }
            else SetSummary("原文件保留，结果校验后另存。", false);
            UpdateSelection();
        }

        private static string SameFormat(List<Entry> entries)
        {
            if (entries.Count == 0) return null;
            string first = entries[0].Format;
            foreach (Entry entry in entries) if (entry.Format != first) return null;
            return first;
        }

        private static List<string> CommonFormats(List<Entry> entries)
        {
            if (entries.Count == 0) return new List<string>();
            List<string> common = Conversion.Targets(entries[0].Source);
            for (int i = 1; i < entries.Count && common.Count > 0; i++)
            {
                List<string> choices = Conversion.Targets(entries[i].Source);
                common.RemoveAll(delegate(string format) { return !choices.Contains(format); });
            }
            return common;
        }

        private string FirstAvailable(List<string> choices, IEnumerable<Entry> entries, Dictionary<string, string> availability)
        {
            foreach (string choice in choices) if (AllAvailable(entries, choice, availability)) return choice;
            return null;
        }

        private bool AllAvailable(IEnumerable<Entry> entries, string format, Dictionary<string, string> availability)
        {
            foreach (Entry entry in entries) if (Availability(entry, format, availability).Length > 0) return false;
            return true;
        }

        private string Availability(Entry entry, string format, Dictionary<string, string> cache)
        {
            string key = Path.GetExtension(entry.Source).ToLowerInvariant() + ":" + format;
            string result;
            if (!cache.TryGetValue(key, out result)) cache.Add(key, result = Conversion.Availability(entry.Source, format, tools.Value));
            return result;
        }

        private List<ListViewItem> PendingRows()
        {
            List<ListViewItem> rows = new List<ListViewItem>();
            foreach (ListViewItem row in files.Items)
                if (((Entry)row.Tag).Output == null) rows.Add(row);
            return rows;
        }

        private List<ListViewItem> FormatRows()
        {
            List<ListViewItem> pending = PendingRows();
            if (files.SelectedItems.Count > 0) pending.RemoveAll(delegate(ListViewItem row) { return !row.Selected; });
            return pending;
        }

        private void UpdateSelection()
        {
            bool hasFiles = files.Items.Count > 0;
            files.Visible = hasFiles;
            empty.Visible = !hasFiles;
            count.Text = hasFiles ? "转换队列  ·  " + files.Items.Count + " 项" : "转换队列";
            remove.Enabled = !running && files.SelectedItems.Count > 0;
            bool hasResult = ResultEntry() != null;
            reveal.Enabled = hasResult;
            List<ListViewItem> pending = PendingRows();
            clearCompleted.Visible = requeue.Visible = pending.Count != files.Items.Count;
            clearCompleted.Enabled = !running;
            requeue.Enabled = !running && files.SelectedItems.Count > 0 && hasResult;
            int ready = pending.FindAll(delegate(ListViewItem row) { return ((Entry)row.Tag).Blocker.Length == 0; }).Count;
            start.Enabled = !running && ready > 0;
            start.Text = ready > 0 && ready < pending.Count ? "转换可用项" : "开始转换";
            UpdatePresetActions();

            if (running) return;
            List<ListViewItem> formatRows = FormatRows();
            List<Entry> entries = formatRows.ConvertAll(delegate(ListViewItem row) { return (Entry)row.Tag; });
            List<string> common = CommonFormats(entries);
            string current = SameFormat(entries);
            Dictionary<string, string> availability = new Dictionary<string, string>();
            int active = -1;
            updatingFormats = true;
            try
            {
                formats.BeginUpdate();
                formats.Items.Clear();
                if (entries.Count > 0 && current == null)
                {
                    active = 0;
                    formats.Items.Add(new FormatOption(null, "各自的目标格式"));
                }
                foreach (string format in common)
                {
                    if (format == current) active = formats.Items.Count;
                    string label = format.ToUpperInvariant();
                    if (!AllAvailable(entries, format, availability)) label += " · 缺少工具";
                    formats.Items.Add(new FormatOption(format, label));
                }
                formats.SelectedIndex = active;
            }
            finally
            {
                formats.EndUpdate();
                updatingFormats = false;
            }
            formats.Enabled = common.Count > 0;
            if (entries.Count == 0) scope.Text = "";
            else if (common.Count == 0) scope.Text = "选中单个文件可调整";
            else if (files.SelectedItems.Count == 0) scope.Text = "全部待转换文件";
            else scope.Text = "仅修改所选 " + entries.Count + " 项";
            UpdateNote(entries, pending.Count - ready, ready);
        }

        private void UpdateNote(List<Entry> entries, int blocked, int ready)
        {
            note.ForeColor = blocked > 0 ? Ui.Error : Ui.Muted;
            if (entries.Count == 0)
            {
                note.Text = files.Items.Count == 0 ? "" : "双击项目可查看结果或状态详情。";
            }
            else if (blocked > 0)
            {
                Entry blockedEntry = null;
                foreach (ListViewItem row in PendingRows())
                {
                    blockedEntry = (Entry)row.Tag;
                    if (blockedEntry.Blocker.Length > 0) break;
                }
                note.Text = ready == 0 ? blockedEntry.Blocker : "本次可转换 " + ready + " 项，另有 " + blocked + " 项缺少工具。双击项目可查看详情。";
            }
            else
            {
                note.Text = "";
                foreach (Entry entry in entries)
                {
                    string detail = Conversion.Note(entry.Source, entry.Format);
                    if (detail != "转换后重新读取并校验输出；原文件保持不变。") { note.Text = detail; break; }
                }
            }
        }

        private void ApplyFormat()
        {
            FormatOption option = formats.SelectedItem as FormatOption;
            if (updatingFormats || running || option == null || option.Format == null) return;

            Dictionary<string, string> availability = new Dictionary<string, string>();
            foreach (ListViewItem row in FormatRows())
            {
                Entry entry = (Entry)row.Tag;
                entry.ManualFormat = true;
                AssignFormat(row, option.Format, Availability(entry, option.Format, availability));
            }
            UpdateSelection();
        }

        private static void AssignFormat(ListViewItem row, string format, string blocker)
        {
            Entry entry = (Entry)row.Tag;
            if (entry.Format != format)
            {
                entry.Format = format;
                entry.Error = "";
                entry.Cancelled = false;
            }
            entry.Blocker = blocker;
            PaintRow(row);
        }

        private void ReloadPresets(string id)
        {
            presets.BeginUpdate();
            presets.Items.Clear();
            presets.Items.Add("选择预设");
            int selected = 0;
            foreach (ConversionPreset preset in presetStore.Choices())
            {
                if (preset.Id == id) selected = presets.Items.Count;
                presets.Items.Add(preset);
            }
            presets.SelectedIndex = selected;
            presets.EndUpdate();
        }

        private void UpdatePresetActions()
        {
            ConversionPreset preset = presets.SelectedItem as ConversionPreset;
            applyPreset.Enabled = !running && preset != null && FormatRows().Count > 0;
            presets.Enabled = managePresets.Enabled = !running;
            presetDetails.Text = preset == null ? "" : preset.Target.ToUpperInvariant() + "  ·  " + ConversionPresetStore.InputName(preset.Input);
        }

        private void ApplyPreset()
        {
            ConversionPreset preset = presets.SelectedItem as ConversionPreset;
            if (running || preset == null) return;

            bool explicitSelection = files.SelectedItems.Count > 0;
            int applied = 0, incompatible = 0, unavailable = 0, manual = 0, completed = 0;
            string toolReason = "";
            Dictionary<string, string> availability = new Dictionary<string, string>();
            foreach (ListViewItem row in files.Items)
            {
                if (explicitSelection && !row.Selected) continue;
                Entry entry = (Entry)row.Tag;
                if (entry.Output != null) { completed++; continue; }
                if (!explicitSelection && entry.ManualFormat) { manual++; continue; }
                if (!preset.Supports(entry.Source)) { incompatible++; continue; }
                string reason = Availability(entry, preset.Target, availability);
                if (reason.Length > 0)
                {
                    if (toolReason.Length == 0) toolReason = reason;
                    unavailable++;
                    continue;
                }
                entry.ManualFormat = false;
                AssignFormat(row, preset.Target, "");
                applied++;
            }
            UpdateSelection();
            List<string> summaryParts = new List<string> { "应用 " + applied + " 项" };
            if (incompatible > 0) summaryParts.Add(incompatible + " 项不适用");
            if (unavailable > 0) summaryParts.Add(unavailable + " 项缺工具");
            if (manual > 0) summaryParts.Add("保留 " + manual + " 项手选");
            if (completed > 0) summaryParts.Add(completed + " 项已完成");
            SetSummary(String.Join("，", summaryParts.ToArray()) + "。", applied == 0);
            if (toolReason.Length > 0)
            {
                note.Text = toolReason;
                note.ForeColor = Ui.Error;
            }
        }

        private void ManagePresets()
        {
            FormatOption format = formats.SelectedItem as FormatOption;
            ConversionPreset active = presets.SelectedItem as ConversionPreset;
            List<ListViewItem> rows = FormatRows();
            PresetInput input = rows.Count == 0 ? PresetInput.Any : ConversionPresetStore.InputOf(((Entry)rows[0].Tag).Source);
            foreach (ListViewItem row in rows)
                if (ConversionPresetStore.InputOf(((Entry)row.Tag).Source) != input) { input = PresetInput.Any; break; }
            string target = format == null ? null : format.Format;
            if (rows.Count == 0 && active != null) { input = active.Input; target = active.Target; }
            using (ConversionPresetDialog dialog = new ConversionPresetDialog(presetStore, active == null ? null : active.Id, input, target, UiScale))
            {
                dialog.ShowDialog(this);
                ReloadPresets(dialog.SelectedId ?? (active == null ? null : active.Id));
            }
        }

        private void RequeueSelected()
        {
            if (running) return;
            int reset = 0;
            var availability = new Dictionary<string, string>();
            foreach (ListViewItem row in files.SelectedItems)
            {
                Entry entry = (Entry)row.Tag;
                if (entry.Output == null) continue;
                entry.Output = null;
                entry.Warning = "";
                entry.ManualFormat = false;
                AssignFormat(row, entry.Format, Availability(entry, entry.Format, availability));
                reset++;
            }
            UpdateSelection();
            SetSummary(reset + " 项回到待转换，可重新选格式。原结果已保留。", false);
        }

        private void RemoveSelected(bool completedOnly = false)
        {
            if (running) return;
            updatingQueue = true;
            try
            {
                for (int i = files.Items.Count - 1; i >= 0; i--)
                    if (completedOnly ? ((Entry)files.Items[i].Tag).Output != null : files.Items[i].Selected)
                        files.Items.RemoveAt(i);
            }
            finally { updatingQueue = false; }
            SetSummary(completedOnly ? "已完成项目已移出队列，结果文件保留。" : "已移出队列，磁盘上的文件仍保留。", false);
            UpdateSelection();
        }

        private static void PaintRow(ListViewItem row, string active = null)
        {
            Entry entry = (Entry)row.Tag;
            string state = active, detail = "";
            Color color = Ui.Accent;
            if (state == null)
            {
                if (entry.Output != null)
                {
                    state = entry.Warning.Length == 0 ? "已完成" : "需核对";
                    detail = entry.Warning.Length == 0 ? Path.GetFileName(entry.Output) : entry.Warning;
                    if (entry.Warning.Length != 0) color = Ui.Error;
                }
                else if (entry.Blocker.Length > 0) { state = "缺少工具"; detail = entry.Blocker; color = Ui.Error; }
                else if (entry.Cancelled) { state = "已取消"; detail = entry.Error; color = Ui.Muted; }
                else if (entry.Error.Length > 0) { state = "未完成"; detail = entry.Error; color = Ui.Error; }
                else { state = "待转换"; color = Ui.Muted; }
            }
            row.UseItemStyleForSubItems = false;
            row.SubItems[1].Text = entry.Format.ToUpperInvariant();
            row.SubItems[2].Text = state;
            row.SubItems[2].ForeColor = color;
            row.SubItems[3].Text = detail;
            row.ToolTipText = entry.Source + (detail.Length == 0 ? "" : Environment.NewLine + (entry.Output ?? detail)) +
                (entry.Warning.Length == 0 ? "" : Environment.NewLine + entry.Warning);
        }

        private async Task StartConversion()
        {
            if (running) return;
            List<ListViewItem> ready = PendingRows();
            int blocked = ready.RemoveAll(delegate(ListViewItem row) { return ((Entry)row.Tag).Blocker.Length > 0; });
            if (ready.Count == 0) return;

            string root;
            try
            {
                root = Path.GetFullPath(destination.Text.Trim());
                Directory.CreateDirectory(root);
            }
            catch (Exception e)
            {
                SetSummary("无法使用该保存目录：" + e.Message, true);
                destination.Focus();
                return;
            }

            cancellation = new CancellationTokenSource();
            CancellationToken token = cancellation.Token;
            ConverterTools currentTools = tools.Value;
            int completed = 0, failed = 0, warnings = 0, index = 0;
            SetBusy(true);
            progress.Maximum = ready.Count;
            progress.Value = 0;
            try
            {
                foreach (ListViewItem row in ready)
                {
                    if (token.IsCancellationRequested) break;
                    index++;
                    int current = index;
                    Entry entry = (Entry)row.Tag;
                    PaintRow(row, "转换中");
                    string prefix = current + " / " + ready.Count + " · ";
                    SetSummary(prefix + "正在处理 " + Path.GetFileName(entry.Source), false);
                    IProgress<string> status = new Progress<string>(delegate(string message)
                    {
                        if (running && !IsDisposed && current == index && !token.IsCancellationRequested)
                            SetSummary(prefix + message, false);
                    });
                    ConversionRequest request = new ConversionRequest { Source = entry.Source, Format = entry.Format, OutputDirectory = root };
                    workTask = Task.Run(delegate { return Conversion.Convert(request, currentTools, token, status.Report); });
                    ConversionReceipt result;
                    try { result = await workTask; }
                    catch (Exception e) { result = new ConversionReceipt { Error = e.Message }; }
                    if (IsDisposed || stopping) return;

                    entry.Output = result.Success ? result.Output : null;
                    entry.Cancelled = !result.Success && token.IsCancellationRequested;
                    entry.Error = result.Error ?? "";
                    entry.Warning = result.Success ? result.Warning ?? "" : "";
                    if (entry.Warning.Length > 0) warnings++;
                    if (result.Success) completed++;
                    else if (!entry.Cancelled) failed++;
                    PaintRow(row);
                    progress.Value = current;
                }

                List<string> parts = new List<string> { "本批完成 " + completed + " 项" };
                if (warnings > 0) parts.Add(warnings + " 项需核对字体");
                if (failed > 0) parts.Add(failed + " 项未完成");
                if (token.IsCancellationRequested) parts.Add("其余已取消");
                if (blocked > 0) parts.Add(blocked + " 项缺少工具");
                CompletionMessage = String.Join("，", parts.ToArray()) + "。";
                SetSummary(CompletionMessage, failed > 0);
            }
            finally
            {
                workTask = null;
                cancellation.Dispose();
                cancellation = null;
                running = false;
                if (!IsDisposed && !Disposing && !stopping)
                {
                    if (deferred.Count > 0)
                    {
                        string[] queued = deferred.ToArray();
                        deferred.Clear();
                        AddFiles(queued);
                        if (summary.Text == "原文件保留，结果校验后另存。") SetSummary(CompletionMessage + " 新文件已加入队列。", failed > 0);
                    }
                    SetBusy(false);
                }
            }
            if (Finished != null) Finished(this, EventArgs.Empty);
        }

        private void SetBusy(bool value)
        {
            running = value;
            configure.Enabled = chooseDirectory.Enabled = !value;
            destination.ReadOnly = value;
            formats.Enabled = !value;
            progress.Visible = cancel.Visible = value;
            cancel.Enabled = true;
            start.Visible = !value;
            UpdateSelection();
        }

        private void SetSummary(string message, bool error)
        {
            summary.Text = message;
            summary.ForeColor = error ? Ui.Error : Ui.Muted;
        }

        private void CancelConversion()
        {
            if (cancellation == null) return;
            cancellation.Cancel();
            cancel.Enabled = false;
            SetSummary("正在取消，已完成的结果会保留…", false);
        }

        internal void CancelAndWait()
        {
            stopping = true;
            if (cancellation != null) cancellation.Cancel();
            if (workTask != null)
                try { workTask.Wait(5000); } catch (AggregateException) { }
        }

        private Entry ResultEntry()
        {
            if (files.SelectedItems.Count > 0)
            {
                foreach (ListViewItem row in files.SelectedItems)
                {
                    Entry selected = (Entry)row.Tag;
                    if (selected.Output != null) return selected;
                }
                return null;
            }
            for (int i = files.Items.Count - 1; i >= 0; i--)
            {
                Entry entry = (Entry)files.Items[i].Tag;
                if (entry.Output != null) return entry;
            }
            return null;
        }

        private void ShowRowDetails()
        {
            if (files.SelectedItems.Count != 1) return;
            Entry entry = (Entry)files.SelectedItems[0].Tag;
            if (entry.Output != null) { RevealResult(entry); return; }
            string detail = entry.Error.Length > 0 ? entry.Error : entry.Blocker;
            if (detail.Length > 0)
                MessageBox.Show(this, detail, Path.GetFileName(entry.Source), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RevealResult(Entry entry)
        {
            if (entry == null) return;
            try
            {
                if (Directory.Exists(entry.Output)) Process.Start("explorer.exe", Conversion.Quote(entry.Output));
                else if (File.Exists(entry.Output)) PocketStore.Reveal(entry.Output);
                else SetSummary("结果已移动或删除。", true);
            }
            catch (Exception e) { SetSummary(e.Message, true); }
        }

        private void ConfigureTools()
        {
            using (Form dialog = new Form
            {
                Text = "转换工具", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new Size(U(544), U(340)),
                MinimizeBox = false, MaximizeBox = false
            })
            {
                Ui.Setup(dialog, false);
                Ui.Header(Place(dialog, Ui.Label("转换工具"), 22, 10, 250, 40), Symbol.Tools);
                Place(dialog, Ui.Label("办公文档使用本机的 Word、Excel 或 PowerPoint。", Ui.Small, Ui.Muted), 22, 53, 500, 28);

                Place(dialog, Ui.Label("FFmpeg · 音视频与 WebP", Ui.Heading), 22, 91, 237, 26);
                Place(dialog, Ui.Label(ToolState("ffmpeg.exe"), Ui.Small, Ui.Muted), 270, 94, 230, 23);
                TextBox ffmpeg = Place(dialog, new TextBox { Text = tools.Value.Ffmpeg, AccessibleName = "FFmpeg 路径" }, 22, 122, 390, 29);
                Button chooseFfmpeg = Place(dialog, Ui.Button("选择…"), 424, 118, 98, 35);
                chooseFfmpeg.Click += delegate
                {
                    using (OpenFileDialog file = new OpenFileDialog { Filter = "FFmpeg|ffmpeg.exe", Title = "选择 ffmpeg.exe" })
                        if (file.ShowDialog(dialog) == DialogResult.OK) ffmpeg.Text = file.FileName;
                };

                Place(dialog, Ui.Label("Poppler · PDF", Ui.Heading), 22, 169, 190, 26);
                Place(dialog, Ui.Label(ToolState("pdfinfo.exe", "pdftoppm.exe"), Ui.Small, Ui.Muted), 270, 172, 230, 25);
                TextBox poppler = Place(dialog, new TextBox { Text = tools.Value.Poppler, AccessibleName = "Poppler 文件夹" }, 22, 200, 390, 29);
                Button choosePoppler = Place(dialog, Ui.Button("浏览…"), 424, 196, 98, 35);
                choosePoppler.Click += delegate
                {
                    using (FolderBrowserDialog folder = new FolderBrowserDialog { Description = "选择包含 Poppler 程序的文件夹", SelectedPath = poppler.Text, ShowNewFolderButton = false })
                        if (folder.ShowDialog(dialog) == DialogResult.OK) poppler.Text = folder.SelectedPath;
                };

                Label info = Place(dialog, Ui.Label(tools.Notice.Length > 0 ? tools.Notice : "路径留空时，自动从程序目录和 PATH 查找。", Ui.Small, Ui.Muted), 22, 243, 500, 40);
                Button close = Place(dialog, Ui.Button("取消"), 310, 283, 98, 37);
                Button save = Place(dialog, Ui.Button("保存", true), 424, 283, 98, 37);
                close.DialogResult = DialogResult.Cancel;
                dialog.CancelButton = close;
                dialog.AcceptButton = save;
                save.Click += delegate
                {
                    ConverterTools value = new ConverterTools { Ffmpeg = ffmpeg.Text.Trim().Trim('"'), Poppler = poppler.Text.Trim().Trim('"') };
                    string error = CheckToolPaths(value);
                    if (error.Length == 0 && tools.Save(value)) { dialog.DialogResult = DialogResult.OK; return; }
                    info.ForeColor = Ui.Error;
                    info.Text = error.Length > 0 ? error : tools.Error;
                };
                Ui.FitDialogToWorkingArea(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }
            Dictionary<string, string> availability = new Dictionary<string, string>();
            foreach (ListViewItem row in PendingRows())
            {
                Entry entry = (Entry)row.Tag;
                entry.Blocker = Availability(entry, entry.Format, availability);
                PaintRow(row);
            }
            UpdateSelection();
            SetSummary("转换工具设置已保存。", false);
        }

        private string ToolState(params string[] names)
        {
            foreach (string name in names) if (tools.Value.Find(name) == null) return "尚未找到可用工具";
            return "已找到工具";
        }

        private static string CheckToolPaths(ConverterTools value)
        {
            if (value.Ffmpeg.Length > 0 && (!File.Exists(value.Ffmpeg) || !Path.GetFileName(value.Ffmpeg).Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)))
                return "请选择有效的 ffmpeg.exe 文件。";
            if (value.Poppler.Length > 0 && (!Directory.Exists(value.Poppler) || !File.Exists(Path.Combine(value.Poppler, "pdfinfo.exe")) || !File.Exists(Path.Combine(value.Poppler, "pdftoppm.exe"))))
                return "Poppler 文件夹至少需要 pdfinfo.exe 和 pdftoppm.exe。";
            return "";
        }
    }
}
