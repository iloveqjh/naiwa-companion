// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal enum PresetInput { Any, Picture, Pdf, Document, Sheet, Slide, Video, Audio }

    internal sealed class ConversionPreset
    {
        public string Id, Name, Target;
        public PresetInput Input;

        internal bool Supports(string path)
        {
            return (Input == PresetInput.Any || Input == ConversionPresetStore.InputOf(path))
                && Conversion.Targets(path).Contains(Target);
        }

        public override string ToString() { return Name; }
    }

    internal sealed class ConversionPresetData
    {
        public int Version = 1;
        public List<ConversionPreset> Items = new List<ConversionPreset>();
    }

    internal sealed class ConversionPresetStore
    {
        private const int Limit = 32;
        internal const int MaxNameLength = 32;
        private static readonly string[] InputNames = { "所有兼容文件", "图片", "PDF", "文档", "表格", "幻灯片", "视频", "音频" };
        private static readonly string[][] Extensions = { null, Conversion.Pictures, new[] { ".pdf" }, Conversion.Documents,
            Conversion.Sheets, Conversion.Slides, Conversion.Videos, Conversion.Audio };
        private static readonly string[][] Formats = BuildFormats();
        private static readonly ConversionPreset[] BuiltIns =
        {
            new ConversionPreset { Id = "image-jpg", Name = "图片转 JPG", Input = PresetInput.Picture, Target = "jpg" },
            new ConversionPreset { Id = "pdf-png", Name = "PDF 转 PNG", Input = PresetInput.Pdf, Target = "png" },
            new ConversionPreset { Id = "video-mp3", Name = "视频提取 MP3", Input = PresetInput.Video, Target = "mp3" }
        };
        internal readonly LocalData<ConversionPresetData> Data;
        internal string Error { get; private set; }

        internal ConversionPresetStore(string file)
        {
            Data = new LocalData<ConversionPresetData>(file, Valid, "Items");
        }

        internal static ConversionPresetStore Load(bool ephemeral)
        {
            return new ConversionPresetStore(ephemeral ? null : Path.Combine(Preferences.DirectoryPath, "conversion-presets.json"));
        }

        internal IEnumerable<ConversionPreset> Choices()
        {
            foreach (ConversionPreset preset in BuiltIns) yield return preset;
            foreach (ConversionPreset preset in Data.Value.Items) yield return preset;
        }

        internal static string InputName(PresetInput input) { return InputNames[(int)input]; }
        internal static string[] TargetsFor(PresetInput input) { return Formats[(int)input]; }

        private static string[][] BuildFormats()
        {
            string[][] result = new string[Extensions.Length][];
            HashSet<string> all = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < Extensions.Length; i++)
            {
                HashSet<string> targets = new HashSet<string>(StringComparer.Ordinal);
                foreach (string ext in Extensions[i]) targets.UnionWith(Conversion.Targets("input" + ext));
                all.UnionWith(targets);
                result[i] = Sorted(targets);
            }
            result[0] = Sorted(all);
            return result;
        }

        private static string[] Sorted(HashSet<string> values)
        {
            string[] sorted = new string[values.Count];
            values.CopyTo(sorted);
            Array.Sort(sorted, StringComparer.Ordinal);
            return sorted;
        }

        internal static PresetInput InputOf(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 1; i < Extensions.Length; i++)
                if (Conversion.In(ext, Extensions[i])) return (PresetInput)i;
            return PresetInput.Any;
        }

        internal ConversionPreset Save(string id, string name, PresetInput input, string target)
        {
            Error = "";
            if (Data.ReadOnly) { Error = Data.Notice; return null; }
            name = (name ?? "").Trim();
            if (!ValidName(name)) { Error = "请填写 1 至 32 字的预设名称。"; return null; }
            if (!IsTarget(input, target)) { Error = "请选择可用于该输入类型的目标格式。"; return null; }
            foreach (ConversionPreset choice in Choices())
            {
                if (choice.Id != id && String.Equals(choice.Name, name, StringComparison.OrdinalIgnoreCase))
                { Error = "已有同名预设。可以改名，或选择已有预设修改。"; return null; }
            }

            ConversionPresetData next = Data.Copy();
            ConversionPreset item = new ConversionPreset { Id = id ?? Guid.NewGuid().ToString("N"), Name = name, Input = input, Target = target };
            if (id == null)
            {
                if (next.Items.Count >= Limit) { Error = "已保存 32 个自定义预设，请先删除不用的预设。"; return null; }
                next.Items.Add(item);
            }
            else
            {
                int index = next.Items.FindIndex(delegate(ConversionPreset p) { return p.Id == id; });
                if (index < 0) { Error = "这个预设已找不到。"; return null; }
                next.Items[index] = item;
            }
            if (Data.Save(next)) return item;
            Error = Data.Error;
            return null;
        }

        internal bool Delete(string id)
        {
            Error = "";
            if (Data.ReadOnly) { Error = Data.Notice; return false; }
            ConversionPresetData next = Data.Copy();
            if (next.Items.RemoveAll(delegate(ConversionPreset p) { return p.Id == id; }) == 0)
            { Error = "这个预设已找不到。"; return false; }
            if (Data.Save(next)) return true;
            Error = Data.Error;
            return false;
        }

        private static bool Valid(ConversionPresetData data)
        {
            if (data.Version != 1 || data.Items == null || data.Items.Count > Limit) return false;
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ConversionPreset preset in BuiltIns) names.Add(preset.Name);
            foreach (ConversionPreset preset in data.Items)
            {
                Guid id;
                if (preset == null || !Guid.TryParseExact(preset.Id, "N", out id) || !ids.Add(preset.Id)
                    || !ValidName(preset.Name) || !names.Add(preset.Name) || !IsTarget(preset.Input, preset.Target))
                    return false;
            }
            return true;
        }

        private static bool ValidName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name != name.Trim()) return false;
            foreach (char c in name) if (Char.IsControl(c)) return false;
            return true;
        }

        private static bool IsTarget(PresetInput input, string target)
        {
            int index = (int)input;
            return index >= 0 && index < Formats.Length && Array.IndexOf(Formats[index], target) >= 0;
        }
    }

    internal sealed class ConversionPresetDialog : Form
    {
        private readonly ConversionPresetStore store;
        private readonly PresetInput defaultInput;
        private readonly string defaultTarget;
        private readonly float scale;
        private readonly ListBox items = new ListBox();
        private readonly TextBox name = new TextBox();
        private readonly ComboBox input = new ComboBox(), target = new ComboBox();
        private readonly Button remove;
        private readonly Label notice, empty;
        private bool loading, dirty;
        internal string SelectedId { get; private set; }

        internal ConversionPresetDialog(ConversionPresetStore store, string selectedId, PresetInput inputType, string outputFormat, float scale)
        {
            this.store = store;
            defaultInput = inputType;
            defaultTarget = outputFormat;
            this.scale = scale;
            Text = "管理转换预设";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ClientSize = new Size(U(586), U(350));
            Ui.Setup(this, false);

            Ui.Header(Add(Ui.Label("转换预设"), 22, 13, 470, 43), Symbol.Tools);
            Add(Ui.Label("自定义预设", Ui.Heading), 22, 70, 180, 25);
            Add(Ui.Label("名称"), 230, 70, 333, 25);
            name.AccessibleName = "预设名称";
            name.MaxLength = ConversionPresetStore.MaxNameLength;
            Add(name, 230, 99, 332, 27);

            items.BorderStyle = BorderStyle.None;
            items.IntegralHeight = false;
            items.DrawMode = DrawMode.OwnerDrawFixed;
            items.ItemHeight = U(34);
            items.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= items.Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                e.Graphics.FillRectangle(Brushes.White, e.Bounds);
                if (selected) Ui.Round(e.Graphics, Rectangle.Inflate(e.Bounds, -U(2), -U(2)), U(6), Ui.Soft, Ui.Soft);
                TextRenderer.DrawText(e.Graphics, items.Items[e.Index].ToString(), Ui.Body,
                    Rectangle.Inflate(e.Bounds, -U(8), 0), selected ? Ui.Accent : Ui.Text,
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                e.DrawFocusRectangle();
            };
            items.AccessibleName = "自定义预设列表";
            Add(items, 22, 99, 185, 145);
            empty = Add(Ui.Label("暂无自定义预设", Ui.Small, Ui.Muted), 22, 99, 185, 145);
            empty.BackColor = Ui.Surface;
            empty.TextAlign = ContentAlignment.MiddleCenter;

            Button create = Add(Ui.Button("新建预设"), 22, 252, 185, 36);
            create.Click += delegate
            {
                if (!DiscardDraft()) return;
                LoadEditor(null);
                name.Focus();
            };

            Add(Ui.Label("输入类型"), 230, 144, 156, 25);
            Add(Ui.Label("转成"), 411, 144, 155, 25);
            input.DropDownStyle = target.DropDownStyle = ComboBoxStyle.DropDownList;
            input.AccessibleName = "预设输入类型";
            target.AccessibleName = "预设目标格式";
            foreach (PresetInput value in Enum.GetValues(typeof(PresetInput))) input.Items.Add(ConversionPresetStore.InputName(value));
            Add(input, 230, 172, 152, 28);
            Add(target, 411, 172, 151, 28);

            notice = Add(Ui.Label(store.Data.Notice, Ui.Small, Ui.Muted), 230, 222, 332, 66);
            notice.AccessibleName = "预设状态";
            Button finish = Add(Ui.Button("完成"), 346, 300, 101, 36);
            Button save = Add(Ui.Button("保存", true), 461, 300, 101, 36);
            remove = Add(Ui.Button("删除预设"), 230, 300, 103, 36);
            save.Click += delegate { SavePreset(); };
            remove.Click += delegate { DeletePreset(); };
            AcceptButton = save;
            finish.DialogResult = DialogResult.Cancel;
            CancelButton = finish;

            input.SelectedIndexChanged += delegate
            {
                if (loading) return;
                string previous = target.SelectedItem as string;
                LoadTargets((PresetInput)input.SelectedIndex, previous == null ? null : previous.ToLowerInvariant());
                dirty = true;
            };
            name.TextChanged += delegate { if (!loading) dirty = true; };
            target.SelectedIndexChanged += delegate { if (!loading) dirty = true; };
            items.SelectedIndexChanged += delegate
            {
                if (loading) return;
                ConversionPreset next = items.SelectedItem as ConversionPreset;
                if (DiscardDraft()) LoadEditor(next);
                else SelectItem(SelectedId);
            };
            name.ReadOnly = store.Data.ReadOnly;
            create.Enabled = save.Enabled = input.Enabled = target.Enabled = !store.Data.ReadOnly;
            RefreshItems(selectedId);
            Shown += delegate { Ui.FitDialogToWorkingArea(this); };
        }

        private int U(int value) { return (int)Math.Round(value * scale); }

        private T Add<T>(T control, int x, int y, int width, int height) where T : Control
        {
            control.AutoSize = false;
            control.SetBounds(U(x), U(y), U(width), U(height));
            Controls.Add(control);
            return control;
        }

        private void LoadTargets(PresetInput scope, string selected)
        {
            string[] formats = ConversionPresetStore.TargetsFor(scope);
            target.Items.Clear();
            foreach (string format in formats) target.Items.Add(format.ToUpperInvariant());
            int index = Array.IndexOf(formats, selected);
            target.SelectedIndex = index >= 0 ? index : 0;
        }

        private ConversionPreset SelectItem(string id)
        {
            loading = true;
            items.ClearSelected();
            foreach (ConversionPreset item in items.Items)
            {
                if (item.Id != id) continue;
                items.SelectedItem = item;
                break;
            }
            loading = false;
            return items.SelectedItem as ConversionPreset;
        }

        private void RefreshItems(string id)
        {
            loading = true;
            items.BeginUpdate();
            items.Items.Clear();
            foreach (ConversionPreset item in store.Data.Value.Items) items.Items.Add(item);
            items.EndUpdate();
            bool hasItems = items.Items.Count > 0;
            empty.Visible = !hasItems;
            items.Visible = hasItems;
            LoadEditor(SelectItem(id));
        }

        private void LoadEditor(ConversionPreset current)
        {
            loading = true;
            SelectedId = current == null ? null : current.Id;
            name.Text = current == null ? "" : current.Name;
            PresetInput scope = current == null ? defaultInput : current.Input;
            input.SelectedIndex = (int)scope;
            LoadTargets(scope, current == null ? (defaultTarget ?? "jpg") : current.Target);
            remove.Enabled = SelectedId != null && !store.Data.ReadOnly;
            if (current == null) items.ClearSelected();
            SetNotice(store.Data.Notice, false);
            dirty = loading = false;
        }

        private void SetNotice(string message, bool error)
        {
            notice.Text = message;
            notice.ForeColor = error ? Ui.Error : Ui.Muted;
        }

        private void SavePreset()
        {
            string format = (string)target.SelectedItem;
            ConversionPreset saved = store.Save(SelectedId, name.Text, (PresetInput)input.SelectedIndex, format.ToLowerInvariant());
            if (saved == null) { SetNotice(store.Error, true); return; }
            RefreshItems(saved.Id);
            SetNotice("预设已保存。", false);
        }

        private void DeletePreset()
        {
            if (SelectedId == null) return;
            if (MessageBox.Show(this, "删除这个预设？", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!store.Delete(SelectedId)) { SetNotice(store.Error, true); return; }
            RefreshItems(null);
            SetNotice("预设已删除。", false);
        }

        private bool DiscardDraft()
        {
            return !dirty || MessageBox.Show(this, "放弃尚未保存的修改？", Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if ((e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.None) && !DiscardDraft()) e.Cancel = true;
            base.OnFormClosing(e);
        }
    }
}
