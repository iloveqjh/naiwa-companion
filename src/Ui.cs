// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal static partial class Ui
    {
        internal static readonly Color Surface = Color.White;
        internal static readonly Color Background = Color.FromArgb(245, 248, 246);
        internal static readonly Color Text = Color.FromArgb(26, 45, 40);
        internal static readonly Color Muted = Color.FromArgb(87, 107, 99);
        internal static readonly Color Border = Color.FromArgb(210, 224, 218);
        internal static readonly Color Accent = Color.FromArgb(17, 105, 80);
        internal static readonly Color Soft = Color.FromArgb(226, 243, 235);
        internal static readonly Color Error = Color.FromArgb(162, 50, 54);

        internal static readonly Font Body = new Font("Microsoft YaHei UI", 10);
        internal static readonly Font Small = new Font("Microsoft YaHei UI", 9);
        internal static readonly Font Heading = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        internal static readonly Font Title = new Font("Microsoft YaHei UI", 18, FontStyle.Bold);

        internal static void Setup(Form form, bool autoScale = true)
        {
            if (autoScale)
            {
                form.AutoScaleDimensions = new SizeF(96, 96);
                form.AutoScaleMode = AutoScaleMode.Dpi;
            }
            form.ShowIcon = false;
            form.Font = Body;
            form.BackColor = Background;
            form.ForeColor = Text;
        }

        internal static Button Button(string text, bool primary = false)
        {
            Button button = new ActionButton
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
            button.FlatAppearance.BorderSize = 0;
            ActionButton custom = button as ActionButton;
            if (custom != null) custom.Primary = primary;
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
            FormatRows(list);
        }

        internal static Panel Card()
        {
            return new SurfacePanel { BackColor = Surface };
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

