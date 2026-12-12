// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class Snippet
    {
        public string Id, Title, Body;
        public override string ToString() { return Title; }
    }
    internal sealed class SnippetDocument
    {
        public int Version = 1;
        public List<Snippet> Items = new List<Snippet>();
    }
    internal sealed class SnippetStore
    {
        internal readonly LocalData<SnippetDocument> Data;
        private SnippetDocument undo;
        internal SnippetStore(string file)
        {
            Data = new LocalData<SnippetDocument>(file, delegate(SnippetDocument d)
            {
                if (d.Version != 1 || d.Items == null || d.Items.Count > 200) return false;
                HashSet<string> ids = new HashSet<string>();
                foreach (Snippet item in d.Items)
                    if (item == null || String.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) || String.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 80 || String.IsNullOrWhiteSpace(item.Body) || item.Body.Length > 20000) return false;
                return true;
            }, "Items");
        }
        internal bool Save(string id, string title, string body)
        {
            if (String.IsNullOrWhiteSpace(body) || body.Length > 20000) { Data.Error = "请填写收藏内容，最多 20000 个字符。"; return false; }
            title = (title ?? "").Trim();
            if (title.Length == 0) { title = body.Trim().Replace("\r", " ").Replace("\n", " "); title = ShortText.Limit(title, 30); }
            if (title.Length > 80) { Data.Error = "标题最多 80 个字符。"; return false; }
            SnippetDocument next = Data.Copy(), before = Data.Copy();
            Snippet item = next.Items.Find(delegate(Snippet s) { return s.Id == id; });
            if (item == null) { if (next.Items.Count >= 200) { Data.Error = "收藏已满，请先整理现有收藏。"; return false; } item = new Snippet { Id = Guid.NewGuid().ToString("N") }; next.Items.Add(item); }
            item.Title = title; item.Body = body;
            if (!Data.Save(next)) return false; undo = before; return true;
        }
        internal bool Delete(string id)
        {
            SnippetDocument next = Data.Copy(), before = Data.Copy();
            if (next.Items.RemoveAll(delegate(Snippet s) { return s.Id == id; }) == 0) return false;
            if (!Data.Save(next)) return false; undo = before; return true;
        }
        internal bool CanUndo { get { return undo != null; } }
        internal bool Undo() { if (undo == null || !Data.Save(undo)) return false; undo = null; return true; }
    }
    internal sealed class SnippetForm : UtilityForm
    {
        private readonly SnippetStore store;
        private readonly TextBox search = new TextBox(), title = new TextBox(), body = new TextBox();
        private readonly ListBox list = new ListBox();
        private readonly Label empty, editorHeading, status;
        private readonly Button save, copy, remove, undo;
        private readonly ToolTip tips = new ToolTip();
        private string selectedId, lastDeletedId;
        private bool loading, dirty;

        internal SnippetForm(SnippetStore snippets) : base("奶蛙 · 文字收藏", 788, 504)
        {
            store = snippets;
            Ui.Header(LabelAt("文字收藏", 24, 16, 366, 40), Symbol.Notes);

            Panel library = Ui.Card();
            Place(this, library, 24, 72, 248, 358);
            AddLabel(library, "搜索标题和正文", Ui.Small, Ui.Muted, 14, 13, 220, 22);
            search.AccessibleName = "搜索收藏";
            PlaceTextBox(library, search, 14, 38, 220, 30);

            list.IntegralHeight = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Ui.Surface;
            list.AccessibleName = "文字收藏列表";
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = U(58);
            list.DrawItem += DrawCollectionRow;
            Place(library, list, 12, 84, 224, 261);
            empty = AddLabel(library, "", Ui.Body, Ui.Muted, 14, 141, 220, 52);
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.BringToFront();
            Button newItem = AddAction(this, "新建", 660, 17, 104, true, delegate { NewDraft(""); });
            Button fromClipboard = AddAction(this, "收藏剪贴板", 511, 17, 137, false, delegate { CaptureClipboard(); });

            Panel editor = Ui.Card();
            Place(this, editor, 288, 72, 476, 358);
            editorHeading = AddLabel(editor, "", Ui.Heading, Ui.Text, 16, 14, 444, 29);
            AddLabel(editor, "标题（可留空）", Ui.Small, Ui.Muted, 16, 54, 444, 22);
            title.AccessibleName = "收藏标题";
            title.MaxLength = 80;
            PlaceTextBox(editor, title, 16, 78, 444, 30);
            AddLabel(editor, "正文", Ui.Small, Ui.Muted, 16, 118, 444, 22);
            body.AccessibleName = "收藏内容";
            body.Multiline = true;
            body.AcceptsReturn = true;
            body.ScrollBars = ScrollBars.Vertical;
            body.MaxLength = 20000;
            PlaceTextBox(editor, body, 16, 143, 444, 199);

            remove = AddAction(this, "删除", 288, 444, 72, false, delegate { DeleteCurrent(); });
            undo = AddAction(this, "撤销", 368, 444, 72, false, delegate { UndoChange(); });
            copy = AddAction(this, "复制文字", 540, 444, 104, false, delegate { CopyCurrent(); });
            save = AddAction(this, "保存", 652, 444, 112, true, delegate { SaveCurrent(); });
            status = LabelAt("", 24, 446, 248, 45);
            status.Font = Ui.Small;
            status.AutoEllipsis = true;

            title.TextChanged += delegate { UpdateDraft(); };
            body.TextChanged += delegate { UpdateDraft(); };
            search.TextChanged += delegate { Rebuild(); };
            list.SelectedIndexChanged += delegate
            {
                Snippet item = list.SelectedItem as Snippet;
                if (!loading && item != null && item.Id != selectedId)
                {
                    if (ResolveDraft())
                    {
                        LoadItem(Find(item.Id));
                        SetStatus(store.Data.Notice, store.Data.ReadOnly);
                    }
                    Rebuild();
                }
            };

            title.ReadOnly = body.ReadOnly = store.Data.ReadOnly;
            newItem.Enabled = fromClipboard.Enabled = !store.Data.ReadOnly;
            LoadItem(FirstItem());
            Rebuild();
            SetStatus(store.Data.Notice, store.Data.ReadOnly);
            tips.SetToolTip(search, "Ctrl+F 搜索，Esc 清空");
            tips.SetToolTip(newItem, "Ctrl+N 新建");
            tips.SetToolTip(save, "Ctrl+S 保存");
            Ui.FitDialogToWorkingArea(this);
            ActiveControl = store.Data.Value.Items.Count == 0 && !store.Data.ReadOnly ? body : search;
        }

        private Snippet FirstItem()
        {
            return store.Data.Value.Items.Count > 0 ? store.Data.Value.Items[0] : null;
        }

        private Snippet Find(string id)
        {
            return store.Data.Value.Items.Find(delegate(Snippet item) { return item.Id == id; });
        }

        private void Place(Control parent, Control control, int x, int y, int width, int height)
        {
            control.SetBounds(U(x), U(y), U(width), U(height));
            parent.Controls.Add(control);
        }

        private Label AddLabel(Control parent, string text, Font font, Color color, int x, int y, int width, int height)
        {
            Label label = Ui.Label(text, font, color);
            label.AutoSize = false;
            Place(parent, label, x, y, width, height);
            return label;
        }

        private Button AddAction(Control parent, string text, int x, int y, int width, bool primary, EventHandler click)
        {
            Button button = Ui.Button(text, primary);
            button.AutoSize = false;
            Place(parent, button, x, y, width, 38);
            button.Click += click;
            return button;
        }

        private void PlaceTextBox(Control parent, TextBox field, int x, int y, int width, int height)
        {
            Panel frame = Ui.Card();
            frame.BackColor = Ui.Background;
            frame.Click += delegate { field.Focus(); };
            field.Enter += delegate { ((SurfacePanel)frame).Highlight = true; frame.Invalidate(); };
            field.Leave += delegate { ((SurfacePanel)frame).Highlight = false; frame.Invalidate(); };
            field.BorderStyle = BorderStyle.None;
            field.BackColor = frame.BackColor;
            field.ForeColor = Ui.Text;
            Place(frame, field, 8, 6, width - 16, height - 12);
            Place(parent, frame, x, y, width, height);
        }

        private void DrawCollectionRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            Snippet item = (Snippet)list.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color fill = selected ? Ui.Soft : Ui.Surface;
            using (SolidBrush brush = new SolidBrush(Ui.Surface)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (selected) Ui.Round(e.Graphics, Rectangle.Inflate(e.Bounds, 0, -U(2)), U(8), fill, fill);
            Rectangle titleArea = new Rectangle(e.Bounds.X + U(10), e.Bounds.Y + U(6), e.Bounds.Width - U(20), U(22));
            Rectangle previewArea = new Rectangle(titleArea.Left, e.Bounds.Y + U(31), titleArea.Width, U(21));
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, item.Title, Ui.Caption, titleArea, selected ? Ui.Accent : Ui.Text, flags);
            string preview = item.Body.TrimStart();
            int end = preview.IndexOfAny(new char[] { '\r', '\n' });
            if (end >= 0) preview = preview.Substring(0, end);
            TextRenderer.DrawText(e.Graphics, preview, Ui.Small, previewArea, Ui.Muted, flags);
            e.DrawFocusRectangle();
        }

        internal bool ConfirmExit()
        {
            if (!dirty) return true;
            Reveal(TopMost);
            return ResolveDraft();
        }

        private bool ResolveDraft()
        {
            if (!dirty) return true;
            DialogResult result = MessageBox.Show(this, "当前文字还没保存。选择“否”会舍弃这次修改。是否先保存？", "文字收藏",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (result == DialogResult.Cancel) return false;
            return result == DialogResult.No || SaveCurrent();
        }

        private void Rebuild()
        {
            loading = true;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                string query = search.Text.Trim();
                foreach (Snippet item in store.Data.Value.Items)
                {
                    if (item.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0
                        && item.Body.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    list.Items.Add(item);
                    if (item.Id == selectedId) list.SelectedItem = item;
                }
                empty.Text = query.Length > 0 ? "没有匹配的收藏" : "还没有收藏";
                bool showEmpty = list.Items.Count == 0;
                list.Visible = !showEmpty;
                empty.Visible = showEmpty;
            }
            finally
            {
                list.EndUpdate();
                loading = false;
            }
        }

        private void LoadItem(Snippet item)
        {
            loading = true;
            selectedId = item == null ? null : item.Id;
            title.Text = item == null ? "" : item.Title;
            body.Text = item == null ? "" : item.Body;
            editorHeading.Text = item == null ? "新收藏" : "编辑收藏";
            loading = false;
            dirty = false;
            UpdateActions();
        }

        private void NewDraft(string text)
        {
            if (store.Data.ReadOnly || !ResolveDraft()) return;
            LoadItem(null);
            search.Clear();
            Rebuild();
            SetStatus("", false);
            body.Text = text;
            body.Focus();
        }

        internal void CaptureClipboard()
        {
            if (store.Data.ReadOnly) return;
            string text;
            try { text = Clipboard.GetText(); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                SetStatus("剪贴板暂时无法读取，请稍后再试。", true);
                return;
            }

            if (String.IsNullOrWhiteSpace(text)) SetStatus("剪贴板里暂时没有文字。", false);
            else if (text.Length > body.MaxLength) SetStatus("剪贴板文字超过 20000 个字符，请分成几段收藏。", true);
            else NewDraft(text);
        }

        private void UpdateDraft()
        {
            if (loading) return;
            Snippet item = Find(selectedId);
            dirty = item == null
                ? title.TextLength > 0 || body.TextLength > 0
                : title.Text != item.Title || body.Text != item.Body;
            SetStatus(dirty ? "有未保存的修改" : store.Data.Notice, false);
            UpdateActions();
        }

        private void UpdateActions()
        {
            bool editable = !store.Data.ReadOnly;
            save.Enabled = editable && dirty && !String.IsNullOrWhiteSpace(body.Text);
            copy.Enabled = body.TextLength > 0;
            remove.Enabled = editable && selectedId != null && !dirty;
            undo.Enabled = editable && !dirty && store.CanUndo;
        }

        private bool SaveCurrent()
        {
            string previouslySelected = selectedId;
            if (!store.Save(selectedId, title.Text, body.Text))
            {
                SetStatus(store.Data.Error, true);
                return false;
            }

            Snippet saved = previouslySelected == null ? store.Data.Value.Items[store.Data.Value.Items.Count - 1] : Find(previouslySelected);
            lastDeletedId = null;
            LoadItem(saved);
            Rebuild();
            SetStatus("已保存到本机", false);
            return true;
        }

        private void DeleteCurrent()
        {
            string id = selectedId;
            if (id == null || dirty) return;
            if (!store.Delete(id))
            {
                SetStatus(store.Data.Error, true);
                return;
            }

            lastDeletedId = id;
            LoadItem(null);
            Rebuild();
            SetStatus("已删除，可撤销", false);
        }

        private void UndoChange()
        {
            if (dirty) return;
            if (!store.Undo())
            {
                SetStatus(store.Data.Error, true);
                return;
            }

            LoadItem(Find(selectedId ?? lastDeletedId));
            lastDeletedId = null;
            Rebuild();
            SetStatus("已撤销上一步", false);
        }

        private void SetStatus(string message, bool error)
        {
            status.Text = message;
            status.ForeColor = error ? Ui.Error : Ui.Muted;
            tips.SetToolTip(status, message);
        }

        private void CopyCurrent()
        {
            if (body.TextLength == 0) return;
            try
            {
                Clipboard.SetText(body.Text);
                SetStatus("已复制文字", false);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                SetStatus("剪贴板暂时无法写入，请稍后再试。", true);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
            if (keyData == (Keys.Control | Keys.N)) { NewDraft(""); return true; }
            if (keyData == Keys.Escape && search.Focused && search.TextLength > 0) { search.Clear(); return true; }
            if (keyData == (Keys.Control | Keys.S) && save.Enabled)
            {
                SaveCurrent();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
