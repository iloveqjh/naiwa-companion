// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Globalization;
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

        private static readonly int[] presets = { 25, 50, 5 };
        private readonly FocusSession session;
        private readonly TodoStore todos;
        private readonly Font clockFont = new Font("Consolas", 49);
        private readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox tasks = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label clock, state, status;
        private readonly Panel progress;
        private readonly Button action, end, finishTask;
        private readonly ToolTip tips = new ToolTip();
        private bool refreshing;

        internal FocusForm(FocusSession focus, TodoStore todos) : base("奶蛙 · 专注计时", 405, 418)
        {
            session = focus;
            this.todos = todos;
            Ui.Setup(this, false);
            PlaceLabel(this, "专注计时", Ui.Title, 20, 13, 363, 38);

            var hero = Ui.Card();
            hero.SetBounds(U(20), U(61), U(365), U(149));
            hero.BackColor = Ui.Soft;
            Controls.Add(hero);
            clock = PlaceLabel(hero, "", clockFont, 16, 4, 333, 91);
            clock.ForeColor = Ui.Accent;
            clock.TextAlign = ContentAlignment.MiddleCenter;
            state = PlaceLabel(hero, "", Ui.Body, 12, 94, 341, 27);
            state.ForeColor = Ui.Accent;
            state.TextAlign = ContentAlignment.MiddleCenter;
            progress = new Panel();
            progress.SetBounds(U(18), U(130), U(329), U(4));
            progress.Paint += PaintProgress;
            hero.Controls.Add(progress);

            PlaceLabel(this, "计时模式", Ui.Small, 20, 222, 365, 21);
            mode.SetBounds(U(20), U(245), U(365), U(29));
            mode.AccessibleName = "计时模式";
            mode.Items.AddRange(new object[] { "专注 · 25 分钟", "专注 · 50 分钟", "休息 · 5 分钟" });
            mode.SelectedIndex = Array.IndexOf(presets, session.Minutes);
            mode.SelectedIndexChanged += delegate { if (mode.SelectedIndex >= 0) session.SelectMinutes(presets[mode.SelectedIndex]); };
            Controls.Add(mode);

            PlaceLabel(this, "关联待办（可选）", Ui.Small, 20, 287, 365, 21);
            tasks.SetBounds(U(20), U(311), U(263), U(29));
            tasks.AccessibleName = "关联未完成待办";
            tasks.MaxDropDownItems = 8;
            tasks.SelectedIndexChanged += delegate
            {
                if (refreshing) return;
                UpdateTaskButton();
                ShowStatus("");
            };
            Controls.Add(tasks);
            finishTask = PlaceButton("完成待办", false, 294, 307, 91, MarkTaskComplete);
            status = PlaceLabel(this, "", Ui.Small, 20, 349, 365, 22);
            status.AutoEllipsis = true;
            status.AccessibleName = "待办处理状态";

            action = PlaceButton("开始", true, 273, 374, 112, ToggleTimer);
            end = PlaceButton("结束本轮", false, 165, 374, 97, session.End);
            Label close = PlaceLabel(this, "关窗后继续计时", Ui.Small, 20, 380, 139, 24);
            close.ForeColor = Ui.Muted;
            tips.SetToolTip(close, "退出奶蛙时结束本轮。");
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
            e.Graphics.Clear(Ui.Border);
            int width = progress.Width - progress.Width * session.RemainingSeconds / (session.Minutes * 60);
            if (width <= 0) return;
            using (var brush = new SolidBrush(Ui.Accent)) e.Graphics.FillRectangle(brush, 0, 0, width, progress.Height);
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
            int seconds = session.RemainingSeconds;
            string time = String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", seconds / 60, seconds % 60);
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
            mode.Enabled = !session.Active;
            end.Visible = session.Active;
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
