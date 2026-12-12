// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class FocusForm : UtilityForm
    {
        private sealed class TaskChoice
        {
            internal readonly string Id, Text;
            internal TaskChoice(string id, string text) { Id = id; Text = text; }
            public override string ToString() { return Text; }
        }

        private readonly NumericUpDown minutes = new NumericUpDown { Minimum = 1, Maximum = FocusSession.MaxMinutes, Value = 15 };
        private readonly Label unit;
        private readonly FocusSession session;
        private readonly TodoStore todos;
        private readonly Font clockFont = new Font("Consolas", 44, FontStyle.Bold);
        private readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox tasks = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label clock, state, status;
        private readonly Panel progress;
        private readonly Button action, end, finishTask;
        private readonly ToolTip tips = new ToolTip();
        private bool refreshing;

        internal FocusForm(FocusSession focus, TodoStore todos) : base("奶蛙 · 专注计时", 405, 444)
        {
            session = focus;
            this.todos = todos;
            Ui.Header(PlaceLabel(this, "专注计时", Ui.Title, 20, 16, 214, 40), Symbol.Focus);
            Label close = PlaceLabel(this, "关窗后继续计时", Ui.Small, 238, 23, 145, 26);
            close.ForeColor = Ui.Muted;
            close.TextAlign = ContentAlignment.MiddleRight;
            tips.SetToolTip(close, "退出奶蛙时结束本轮。");

            var hero = Ui.Card();
            hero.SetBounds(U(20), U(72), U(365), U(142));
            hero.BackColor = Ui.Deep;
            Controls.Add(hero);
            clock = PlaceLabel(hero, "", clockFont, 10, 12, 244, 81);
            clock.ForeColor = Color.White;
            clock.TextAlign = ContentAlignment.MiddleLeft;
            state = PlaceLabel(hero, "", Ui.Body, 21, 91, 231, 30);
            state.ForeColor = Color.FromArgb(203, 239, 221);
            state.TextAlign = ContentAlignment.MiddleLeft;
            progress = new Panel { BackColor = Ui.Deep, AccessibleName = "计时剩余比例" };
            progress.SetBounds(U(248), U(24), U(94), U(94));
            progress.Paint += PaintProgress;
            hero.Controls.Add(progress);

            PlaceLabel(this, "计时模式", Ui.Caption, 20, 232, 365, 21);
            mode.SetBounds(U(20), U(258), U(365), U(29));
            mode.AccessibleName = "计时模式";
            mode.Items.AddRange(new object[] { "专注 · 25 分钟", "专注 · 50 分钟", "休息 · 5 分钟", "自定义专注" });
            Controls.Add(mode);
            minutes.SetBounds(U(256), U(258), U(83), U(29));
            minutes.AccessibleName = "自定义专注分钟数";
            tips.SetToolTip(minutes, "可选 1 到 120 分钟");
            Controls.Add(minutes);
            unit = PlaceLabel(this, "分钟", Ui.Body, 346, 259, 40, 28);
            int initial = session.IsBreak ? 2 : session.Minutes == 25 ? 0 : session.Minutes == 50 ? 1 : 3;
            if (initial == 3) minutes.Value = session.Minutes;
            mode.SelectedIndexChanged += delegate
            {
                bool custom = mode.SelectedIndex == 3;
                mode.Width = U(custom ? 224 : 365);
                minutes.Visible = unit.Visible = custom;
                if (mode.SelectedIndex >= 0)
                    session.SelectMinutes(custom ? (int)minutes.Value : mode.SelectedIndex == 0 ? 25 : mode.SelectedIndex == 1 ? 50 : 5, mode.SelectedIndex == 2);
            };
            minutes.ValueChanged += delegate { if (mode.SelectedIndex == 3) session.SelectMinutes((int)minutes.Value); };
            mode.SelectedIndex = initial;

            PlaceLabel(this, "关联待办（可选）", Ui.Caption, 20, 298, 365, 21);
            tasks.SetBounds(U(20), U(325), U(263), U(29));
            tasks.AccessibleName = "关联未完成待办";
            tasks.MaxDropDownItems = 8;
            tasks.SelectedIndexChanged += delegate
            {
                if (refreshing) return;
                UpdateTaskButton();
                ShowStatus("");
            };
            Controls.Add(tasks);
            finishTask = PlaceButton("完成待办", false, 294, 320, 91, MarkTaskComplete);
            status = PlaceLabel(this, "", Ui.Small, 20, 361, 365, 22);
            status.AutoEllipsis = true;
            status.AccessibleName = "待办处理状态";

            action = PlaceButton("开始", true, 20, 390, 365, ToggleTimer);
            end = PlaceButton("结束本轮", false, 20, 390, 112, session.End);
            Ui.FitDialogToWorkingArea(this);

            session.Changed += TimerChanged;
            todos.Changed += TodosChanged;
            RefreshTasks();
            UpdateTimer();
        }

        private Label PlaceLabel(Control parent, string text, Font font, int x, int y, int width, int height)
        {
            Label label = Ui.Label(text, font);
            label.AutoSize = false;
            label.SetBounds(U(x), U(y), U(width), U(height));
            parent.Controls.Add(label);
            return label;
        }

        private Button PlaceButton(string name, bool primary, int x, int y, int width, Action operation)
        {
            Button button = Ui.Button(name, primary);
            button.AutoSize = false;
            button.MinimumSize = Size.Empty;
            button.Padding = Padding.Empty;
            button.SetBounds(U(x), U(y), U(width), U(36));
            button.Click += delegate { operation(); };
            Controls.Add(button);
            return button;
        }

        private void PaintProgress(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle circle = Rectangle.Inflate(progress.ClientRectangle, -U(6), -U(6));
            float fraction = (float)session.RemainingSeconds / (session.Minutes * 60);
            using (Pen track = new Pen(Color.FromArgb(49, 105, 90), U(7)))
            using (Pen arc = new Pen(Ui.Gold, U(7)))
            using (Pen hand = new Pen(Color.White, U(3)))
            {
                g.DrawEllipse(track, circle);
                arc.StartCap = arc.EndCap = hand.StartCap = hand.EndCap = LineCap.Round;
                if (fraction > 0) g.DrawArc(arc, circle, -90, 360 * fraction);
                if (session.State == FocusState.Paused)
                {
                    g.DrawLine(hand, U(40), U(37), U(40), U(57)); g.DrawLine(hand, U(54), U(37), U(54), U(57));
                }
                else if (session.State == FocusState.Completed)
                {
                    g.DrawLine(hand, U(34), U(47), U(43), U(56)); g.DrawLine(hand, U(43), U(56), U(61), U(38));
                }
                else
                {
                    g.DrawLine(hand, U(47), U(30), U(47), U(47)); g.DrawLine(hand, U(47), U(47), U(59), U(53));
                }
            }
        }

        private void ToggleTimer()
        {
            if (session.State == FocusState.Running) session.Pause();
            else if (session.State == FocusState.Paused) session.Resume();
            else session.Start();
        }

        private void TimerChanged(object sender, EventArgs e) { UpdateTimer(); }
        private void TodosChanged(object sender, EventArgs e) { RefreshTasks(); }

        private void UpdateTimer()
        {
            string time = session.TimeText;
            if (clock.Text != time) clock.Text = time;

            string message;
            switch (session.State)
            {
                case FocusState.Running: message = session.IsBreak ? "休息中" : "专注中 · 自动气泡已暂停"; break;
                case FocusState.Paused: message = session.IsBreak ? "已暂停" : "已暂停 · 自动气泡保持安静"; break;
                case FocusState.Completed: message = session.CompletionText; break;
                case FocusState.Ended: message = "已结束本轮"; break;
                default: message = session.IsBreak ? "准备休息" : "准备专注"; break;
            }
            if (state.Text != message) state.Text = message;
            action.Text = session.State == FocusState.Running ? "暂停" : session.State == FocusState.Paused ? "继续" : "开始";
            minutes.Enabled = mode.Enabled = !session.Active;
            end.Visible = session.Active;
            action.SetBounds(U(session.Active ? 144 : 20), U(390), U(session.Active ? 241 : 365), U(36));
            progress.Invalidate();
        }

        private void RefreshTasks()
        {
            TaskChoice current = tasks.SelectedItem as TaskChoice;
            string id = current == null ? null : current.Id;
            var pending = todos.View.Items.Where(item => !item.Completed).ToList();
            refreshing = true;
            tasks.BeginUpdate();
            try
            {
                tasks.Items.Clear();
                tasks.Items.Add(new TaskChoice(null, pending.Count > 0 ? "不关联待办" : "没有待完成事项"));
                int selected = 0;
                foreach (TodoItem item in pending)
                {
                    tasks.Items.Add(new TaskChoice(item.Id, item.Text.Replace('\r', ' ').Replace('\n', ' ')));
                    if (item.Id == id) selected = tasks.Items.Count - 1;
                }
                tasks.SelectedIndex = selected;
                tasks.Enabled = pending.Count > 0;
            }
            finally
            {
                tasks.EndUpdate();
                refreshing = false;
            }
            UpdateTaskButton();
        }

        internal void LinkTask(string id)
        {
            for (int i = 1; i < tasks.Items.Count; i++)
            {
                if (((TaskChoice)tasks.Items[i]).Id != id) continue;
                tasks.SelectedIndex = i;
                ShowStatus("");
                return;
            }
            ShowStatus("待办已变更，请重新选择。", true);
        }

        private void UpdateTaskButton()
        {
            TaskChoice choice = tasks.SelectedItem as TaskChoice;
            finishTask.Enabled = choice != null && choice.Id != null && !todos.ReadOnly;
            tips.SetToolTip(finishTask, todos.ReadOnly ? todos.Notice : "");
        }

        private void MarkTaskComplete()
        {
            TaskChoice choice = tasks.SelectedItem as TaskChoice;
            if (choice == null || choice.Id == null) return;
            // Inspect the current store immediately before toggling. A completed item must never be reopened here.
            TodoItem task = todos.View.Items.Find(item => item.Id == choice.Id);
            if (task == null || task.Completed)
            {
                RefreshTasks();
                ShowStatus("这项待办已变更，请重新选择。", true);
                return;
            }
            if (todos.Toggle(task.Id)) ShowStatus("待办已完成，可在小待办撤销。");
            else ShowStatus(todos.LastError, true);
        }

        private void ShowStatus(string text, bool error = false)
        {
            status.Text = text;
            status.ForeColor = error ? Ui.Error : Ui.Muted;
            tips.SetToolTip(status, text);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                session.Changed -= TimerChanged;
                todos.Changed -= TodosChanged;
                tips.Dispose();
                clockFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
