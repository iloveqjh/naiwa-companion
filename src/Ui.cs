// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal static class Ui
    {
        internal static readonly Color Surface = Color.White;
        internal static readonly Color Background = Color.FromArgb(245, 247, 243);
        internal static readonly Color Text = Color.FromArgb(32, 45, 39);
        internal static readonly Color Muted = Color.FromArgb(86, 101, 93);
        internal static readonly Color Border = Color.FromArgb(218, 228, 219);
        internal static readonly Color Accent = Color.FromArgb(35, 99, 69);
        internal static readonly Color Soft = Color.FromArgb(232, 242, 235);
        internal static readonly Color Error = Color.FromArgb(162, 50, 54);

        internal static readonly Font Body = new Font("Microsoft YaHei UI", 10);
        internal static readonly Font Small = new Font("Microsoft YaHei UI", 9);
        internal static readonly Font Heading = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        internal static readonly Font Title = new Font("Microsoft YaHei UI", 20, FontStyle.Bold);

        internal static void Setup(Form form, bool autoScale = true)
        {
            if (autoScale)
            {
                form.AutoScaleDimensions = new SizeF(96, 96);
                form.AutoScaleMode = AutoScaleMode.Dpi;
            }
            form.Font = Body;
            form.BackColor = Background;
            form.ForeColor = Text;
        }

        internal static Button Button(string text, bool primary = false)
        {
            Button button = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, 36),
                Padding = new Padding(12, 0, 12, 0)
            };
            StyleButton(button, text, primary);
            return button;
        }

        internal static void StyleButton(Button button, string text, bool primary)
        {
            button.Text = text;
            button.Font = Body;
            button.UseVisualStyleBackColor = false;
            button.FlatStyle = FlatStyle.Flat;
            button.Cursor = Cursors.Hand;
            button.BackColor = primary ? Accent : Surface;
            button.ForeColor = primary ? Color.White : Accent;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(29, 85, 60) : Soft;
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(22, 73, 49) : Border;
            if (!button.Enabled) button.BackColor = Background;
            button.EnabledChanged += delegate
            {
                Color background = primary ? Accent : Surface;
                button.BackColor = button.Enabled ? background : Background;
            };
        }

        internal static Label Label(string text, Font font = null, Color? color = null)
        {
            return new Label
            {
                Text = text,
                Font = font ?? Body,
                ForeColor = color ?? Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                UseMnemonic = false
            };
        }

        internal static void StyleList(ListView list)
        {
            list.Font = Body;
            list.BackColor = Surface;
            list.ForeColor = Text;
            list.BorderStyle = BorderStyle.None;
            list.FullRowSelect = true;
            list.HideSelection = false;
        }

        internal static Panel Card()
        {
            return new Panel { BackColor = Surface };
        }

        internal static void FitDialogToWorkingArea(Form form)
        {
            Size desired = form.ClientSize;
            Size frame = form.Size - desired;
            Size area = Screen.FromPoint(Cursor.Position).WorkingArea.Size - frame;
            if (desired.Width <= area.Width && desired.Height <= area.Height) return;

            int verticalBar = desired.Height > area.Height ? SystemInformation.VerticalScrollBarWidth : 0;
            form.AutoScroll = true;
            form.AutoScrollMinSize = desired;
            form.ClientSize = new Size(Math.Max(1, Math.Min(area.Width, desired.Width + verticalBar)),
                Math.Max(1, Math.Min(area.Height, desired.Height)));
        }
    }
}

