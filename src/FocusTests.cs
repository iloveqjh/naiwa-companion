// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal static class FocusTests
    {
        internal static void Run(string output, Action<bool, string> check)
        {
            TestTimer(check);
            TestQuietPolicy(check);
            TestWindow(output, check);
        }

        private static void TestTimer(Action<bool, string> check)
        {
            long now = 72000;
            var focus = new FocusSession(() => now);
            int notifications = 0;
            bool recent = false;
            focus.Completed += eligible => { notifications++; recent = eligible; };
            check(focus.Minutes == 25 && focus.RemainingSeconds == 1500 && !focus.Quiet, "focus defaults to a 25-minute session");
            focus.Start();
            focus.SelectMinutes(50);
            now += 1501;
            focus.Refresh();
            check(focus.Quiet && focus.RemainingSeconds == 1499 && focus.Minutes == 25, "focus decrements by elapsed time and holds the current preset");
            focus.Pause();
            now += 60001;
            focus.Refresh();
            check(focus.State == FocusState.Paused && focus.RemainingSeconds == 1499 && focus.Quiet, "paused focus preserves exact remainder and stays quiet");
            focus.Resume();
            now += 1498498;
            focus.Refresh();
            check(focus.State == FocusState.Running && focus.RemainingSeconds == 1, "resumed focus uses its fractional-second remainder");
            now++;
            focus.End();
            focus.Refresh();
            focus.Pause();
            check(focus.State == FocusState.Completed && notifications == 1 && recent && !focus.Quiet, "ending on the deadline reports one completion and releases quiet mode");

            focus.Start();
            now += 500;
            focus.End();
            now += 2000000;
            focus.Refresh();
            check(focus.State == FocusState.Ended && notifications == 1 && !focus.Quiet, "ending early clears the timer without a completion");

            focus.SelectMinutes(5, true);
            focus.Start();
            check(!focus.Quiet && focus.IsBreak && focus.RemainingSeconds == 300, "five-minute break leaves ordinary reminders enabled");
            now += 305000;
            focus.Refresh();
            focus.Refresh();
            check(focus.State == FocusState.Completed && notifications == 2 && !recent, "a delayed refresh records completion without an overdue popup");

            focus.SelectMinutes(5);
            focus.Start();
            check(focus.Quiet && !focus.IsBreak && focus.Summary.Contains("05:00"), "custom five-minute focus remains distinct from a break");
            focus.Pause();
            focus.SelectMinutes(5, true);
            check(!focus.IsBreak && focus.Summary.Contains("已暂停"), "paused timer cannot be reclassified as a break");
            focus.End();
            focus.SelectMinutes(120);
            check(focus.TimeText == "120:00", "long custom timers display all minute digits");
            foreach (int invalid in new[] { 0, 121 })
            {
                bool rejected = false;
                try { focus.SelectMinutes(invalid); } catch (ArgumentOutOfRangeException) { rejected = true; }
                check(rejected && focus.Minutes == 120, "invalid duration leaves the timer unchanged: " + invalid);
            }
        }

        private static void TestQuietPolicy(Action<bool, string> check)
        {
            var position = new Rectangle(550, 340, 156, 200);
            using (var speech = new SpeechController(new TodoStore(null), null))
            {
                speech.SetFocusQuiet(true, 0);
                speech.Interaction("laugh", 2);
                speech.TaskChanged("add", "测试待办", position, false);
                speech.UtilityMessage("转换完成", position, false);
                speech.Tick(1000, false, false, position, false);
                check(speech.Bubble == null, "focus suppresses interaction, task, utility, and idle speech");

                SpeechOptions options = speech.Settings.Copy();
                options.QuietHours = true;
                options.QuietFrom = options.QuietTo = "00:00";
                speech.Settings.Save(options);
                speech.SetFocusQuiet(false, 1000);
                speech.UtilityMessage("专注完成", position, false);
                check(speech.Bubble == null && speech.Settings.Value.QuietHours, "leaving focus preserves existing quiet hours");

                options = speech.Settings.Copy();
                options.QuietHours = false;
                options.MutedUntilUtc = DateTime.UtcNow.AddHours(1);
                speech.Settings.Save(options);
                speech.SetFocusQuiet(true, 1001);
                speech.SetFocusQuiet(false, 1002);
                speech.UtilityMessage("专注完成", position, false);
                check(speech.Bubble == null && speech.Settings.Value.MutedUntilUtc > DateTime.UtcNow, "focus leaves one-hour mute intact");

                options = speech.Settings.Copy();
                options.MutedUntilUtc = DateTime.MinValue;
                speech.Settings.Save(options);
                speech.HideForFullscreen(true, 1002);
                speech.UtilityMessage("专注完成", position, false);
                check(speech.Bubble == null, "fullscreen speech suppression applies to focus completion");
                speech.HideForFullscreen(false, 1003);
                speech.UtilityMessage("专注完成", position, false);
                check(speech.Bubble != null && speech.Bubble.Visible, "ordinary utility feedback can resume after focus and fullscreen");
            }
        }

        private static void TestWindow(string output, Action<bool, string> check)
        {
            var todos = new TodoStore(null);
            todos.Add("整理资料");
            todos.Add("核对进度");
            long now = 0;
            var focus = new FocusSession(() => now);
            using (var form = new FocusForm(focus, todos))
            {
                form.Reveal(false, true);
                check(!form.Visible && form.IsSuspended, "requests made during fullscreen wait without flashing the timer");
                form.SuspendForFullscreen(false);
                check(form.Visible && !form.IsSuspended, "deferred focus window appears once fullscreen ends");
                Application.DoEvents();
                var tasks = form.Controls.OfType<ComboBox>().Single(control => control.AccessibleName == "关联未完成待办");
                var finish = form.Controls.OfType<Button>().Single(control => control.Text == "完成待办");
                var start = form.Controls.OfType<Button>().Single(control => control.Text == "开始");
                string first = todos.Items[0].Id, second = todos.Items[1].Id;
                var mode = form.Controls.OfType<ComboBox>().Single(control => control.AccessibleName == "计时模式");
                var custom = form.Controls.OfType<NumericUpDown>().Single();
                mode.SelectedIndex = 3;
                custom.Value = 35;
                form.LinkTask(first);
                check(tasks.SelectedIndex == 1 && focus.TimeText == "35:00" && custom.Visible && !focus.Active,
                    "linking from the todo panel selects by ID without starting the configured timer");
                todos.Toggle(first);
                check(!finish.Enabled && tasks.SelectedIndex == 0 && todos.Items[0].Completed, "external todo completion clears the linked choice and cannot reopen it");

                tasks.SelectedIndex = 1;
                todos.Edit(second, "核对今天的进度");
                check(finish.Enabled && tasks.SelectedItem.ToString() == "核对今天的进度", "linked todo survives a title edit through its original ID");
                start.PerformClick();
                form.LinkTask(second);
                check(!custom.Enabled && !mode.Enabled && focus.TimeText == "35:00" && focus.Active,
                    "active timer locks duration and keeps the deadline when relinking a task");
                now = 748000;
                focus.Refresh();
                Application.DoEvents();
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(output, "focus.png"), ImageFormat.Png);
                }
                finish.PerformClick();
                check(focus.State == FocusState.Running && todos.Items[1].Completed && todos.PendingCount == 0 && todos.CanUndo,
                    "explicit completion updates the shared todo and leaves the timer running");

                form.Close();
                check(!form.Visible && focus.State == FocusState.Running, "closing the timer window leaves the active session running");
                form.Reveal(false);
                check(form.Visible && start.Text == "暂停", "reopening the timer restores the active controls");
            }
        }
    }
}
