// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    // Native controls retain keyboard navigation, tooltips and accessibility names.
    internal sealed class ActionButton : Button
    {
        internal bool Primary;
        private bool hover, down;
        internal ActionButton() { DoubleBuffered = true; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); down = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            Graphics g = e.Graphics;
            float scale = g.DpiX / 96f;
            bool more = Text == "⋯" || Text == "×";
            Color parent = Parent == null ? Ui.Background : Parent.BackColor;
            Color fill = !Enabled ? Ui.Disabled : Primary ? (down ? Ui.Deep : hover ? Color.FromArgb(12, 88, 67) : Ui.Accent)
                : (down ? Ui.Border : hover ? Ui.Soft : more ? parent : Ui.Surface);
            Color ink = !Enabled ? Ui.Muted : Primary ? Color.White : Ui.Accent;
            g.Clear(parent);
            Ui.Round(g, ClientRectangle, scale * 8, fill, Primary || more || !Enabled ? fill : hover ? Ui.Accent : Ui.Border);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            Rectangle bounds = ClientRectangle;
            if (TextAlign == ContentAlignment.MiddleLeft) bounds.Inflate(-(int)(9 * scale), 0);
            else flags |= TextFormatFlags.HorizontalCenter;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            else if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(g, Text, Font, bounds, ink, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
        }
    }

    internal sealed class SurfacePanel : Panel
    {
        internal bool Highlight;
        internal SurfacePanel() { DoubleBuffered = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Parent == null) { base.OnPaintBackground(e); return; }
            e.Graphics.Clear(Parent.BackColor);
            Ui.Round(e.Graphics, ClientRectangle, e.Graphics.DpiX / 96f * 12, BackColor,
                Highlight ? Ui.Accent : BackColor == Ui.Surface ? Ui.Line : BackColor);
        }
    }

    internal sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Ui.Surface; } }
        public override Color ImageMarginGradientBegin { get { return Ui.Background; } }
        public override Color ImageMarginGradientMiddle { get { return Ui.Background; } }
        public override Color ImageMarginGradientEnd { get { return Ui.Background; } }
        public override Color MenuItemSelected { get { return Ui.Soft; } }
        public override Color MenuItemBorder { get { return Ui.Soft; } }
        public override Color MenuBorder { get { return Ui.Border; } }
        public override Color SeparatorDark { get { return Ui.Line; } }
        public override Color CheckBackground { get { return Ui.Soft; } }
        public override Color CheckSelectedBackground { get { return Ui.Border; } }
    }

    internal sealed class FileList : ListView
    {
        internal FileList() { DoubleBuffered = true; }
    }

    internal enum Symbol { Todo, Focus, Convert, Folder, Notes, Theme, Chat, Tools, Upload }

    internal static partial class Ui
    {
        internal static readonly Color Deep = Color.FromArgb(16, 73, 60);
        internal static readonly Color Disabled = Color.FromArgb(232, 238, 235);
        internal static readonly Color Line = Color.FromArgb(225, 233, 229);
        internal static readonly Color Gold = Color.FromArgb(255, 217, 114);
        internal static readonly Font Caption = new Font("Microsoft YaHei UI", 9, FontStyle.Bold);

        internal static void Round(Graphics g, Rectangle rect, float radius, Color fill, Color edge)
        {
            if (rect.Width < 3 || rect.Height < 3) return;
            float d = Math.Min(2 * radius, Math.Min(rect.Width - 2, rect.Height - 2));
            float x = rect.Left + .5f, y = rect.Top + .5f, right = rect.Right - d - 1, bottom = rect.Bottom - d - 1;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(edge))
            {
                shape.AddArc(x, y, d, d, 180, 90);
                shape.AddArc(right, y, d, d, 270, 90);
                shape.AddArc(right, bottom, d, d, 0, 90);
                shape.AddArc(x, bottom, d, d, 90, 90);
                shape.CloseFigure();
                g.FillPath(brush, shape);
                g.DrawPath(pen, shape);
            }
            g.SmoothingMode = smoothing;
        }

        internal static void Header(Label label, Symbol symbol)
        {
            label.Font = Title;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.BackColor = Color.Transparent;
            label.ForeColor = Text;
            int tile = (int)Math.Round(Title.GetHeight() * 1.23);
            label.Padding = new Padding(tile + (int)Math.Round(tile * .28), 0, 0, 0);
            label.MinimumSize = new Size(0, tile);
            label.Paint += delegate(object sender, PaintEventArgs e)
            {
                int side = Math.Min(tile, label.Height);
                DrawSymbol(e.Graphics, symbol, new Rectangle(0, (label.Height - side) / 2, side, side));
            };
        }

        internal static void DrawSymbol(Graphics g, Symbol symbol, Rectangle square)
        {
            var saved = g.Save();
            g.TranslateTransform(square.X, square.Y);
            g.ScaleTransform(square.Width / 36f, square.Height / 36f);
            Round(g, new Rectangle(0, 0, 36, 36), 10, Deep, Deep);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.White, 1.8f))
            using (var mark = new Pen(Gold, 2))
            {
                pen.StartCap = pen.EndCap = mark.StartCap = mark.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                switch (symbol)
                {
                    case Symbol.Focus:
                        g.DrawEllipse(pen, 9, 10, 18, 18);
                        g.DrawLine(pen, 15, 7, 21, 7);
                        g.DrawLine(mark, 18, 19, 22, 14); break;
                    case Symbol.Convert:
                        g.DrawLine(pen, 9, 13, 26, 13); g.DrawLine(pen, 22, 9, 26, 13); g.DrawLine(pen, 22, 17, 26, 13);
                        g.DrawLine(mark, 10, 23, 27, 23); g.DrawLine(mark, 10, 23, 14, 19); g.DrawLine(mark, 10, 23, 14, 27); break;
                    case Symbol.Folder:
                        g.DrawPolygon(pen, new[] { new Point(8, 11), new Point(15, 11), new Point(18, 14), new Point(28, 14), new Point(28, 26), new Point(8, 26) });
                        g.DrawLine(mark, 12, 18, 24, 18); break;
                    case Symbol.Chat:
                        g.DrawArc(pen, 8, 9, 20, 16, 140, 320);
                        g.DrawLine(pen, 10, 22, 10, 27); g.DrawLine(pen, 10, 27, 16, 25);
                        g.DrawLine(mark, 14, 17, 22, 17); break;
                    case Symbol.Theme:
                        g.DrawEllipse(pen, 8, 8, 20, 20);
                        g.DrawEllipse(mark, 13, 12, 2, 2); g.DrawEllipse(mark, 21, 12, 2, 2);
                        g.DrawArc(pen, 13, 15, 10, 8, 20, 140); break;
                    case Symbol.Tools:
                        g.DrawLine(pen, 9, 13, 27, 13); g.DrawLine(pen, 9, 23, 27, 23);
                        g.DrawLine(mark, 14, 10, 14, 16); g.DrawLine(mark, 22, 20, 22, 26); break;
                    case Symbol.Upload:
                        g.DrawLine(pen, 18, 9, 18, 21); g.DrawLine(pen, 13, 14, 18, 9); g.DrawLine(pen, 23, 14, 18, 9);
                        g.DrawLine(mark, 10, 25, 26, 25); break;
                    case Symbol.Todo:
                        g.DrawEllipse(pen, 8, 8, 20, 20); g.DrawLine(mark, 13, 18, 17, 22); g.DrawLine(mark, 17, 22, 24, 14); break;
                    default:
                        g.DrawRectangle(pen, 10, 8, 16, 20); g.DrawLine(mark, 14, 14, 22, 14); g.DrawLine(pen, 14, 19, 20, 19); break;
                }
            }
            g.Restore(saved);
        }

        internal static void FormatRows(ListView list)
        {
            if (SystemInformation.HighContrast) return;
            float scale;
            using (var g = list.CreateGraphics()) scale = g.DpiX / 96f;
            var spacing = new ImageList { ImageSize = new Size(1, (int)Math.Round(36 * scale)) };
            list.SmallImageList = spacing;
            list.Disposed += delegate { spacing.Dispose(); };
            list.OwnerDraw = true;
            list.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
            {
                using (var brush = new SolidBrush(Disabled)) e.Graphics.FillRectangle(brush, e.Bounds);
                DrawCell(e.Graphics, e.Header.Text, e.Bounds, Small, Muted, scale);
            };
            list.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e)
            {
                bool selected = e.Item.Selected;
                var bounds = e.Bounds;
                if (e.ColumnIndex == 0) bounds.Width = list.Columns[0].Width;
                if (bounds.Width < 1) return;
                Color back = selected ? Soft : Surface;
                using (var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, bounds);
                using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
                if (selected && e.ColumnIndex == 0)
                    using (var brush = new SolidBrush(Accent)) e.Graphics.FillRectangle(brush, bounds.Left, bounds.Top, 3 * scale, bounds.Height);
                bool status = list.Columns[e.ColumnIndex].Text == "状态";
                Color ink = status ? e.SubItem.ForeColor : e.ColumnIndex == 0 ? Text : Muted;
                string value = e.SubItem.Text;
                if (status && value.Length > 0)
                {
                    bool ok = ink == Accent;
                    Color fill = ink == Error ? Color.FromArgb(255, 232, 226) : ok ? Color.FromArgb(204, 235, 220) : Disabled;
                    int w = TextRenderer.MeasureText(value, Small).Width + (int)(10 * scale);
                    Rectangle tag = new Rectangle(bounds.Left + (int)(5 * scale), bounds.Top + (int)(7 * scale),
                        Math.Min(bounds.Width - (int)(8 * scale), w), bounds.Height - (int)(14 * scale));
                    if (tag.Width <= 0 || tag.Height <= 0) return;
                    Round(e.Graphics, tag, 6 * scale, fill, fill);
                    TextRenderer.DrawText(e.Graphics, value, Small, tag, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                else DrawCell(e.Graphics, value, bounds, e.ColumnIndex == 0 ? Body : Small, ink, scale);
                if (e.Item.Focused && list.Focused && e.ColumnIndex == 0)
                    ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -3));
            };
        }

        private static void DrawCell(Graphics g, string value, Rectangle area, Font font, Color ink, float scale)
        {
            area.Inflate(-(int)(6 * scale), 0);
            if (area.Width <= 0) return;
            TextRenderer.DrawText(g, value, font, area, ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
