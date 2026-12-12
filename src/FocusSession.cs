// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;

namespace NaiwaCompanion
{
    internal enum FocusState
    {
        Ready, Running, Paused, Completed, Ended
    }

    internal sealed class FocusSession
    {
        private const int LateNoticeMilliseconds = 3000;
        private readonly Func<long> clock;
        private long deadline, pausedMilliseconds;
        internal int Minutes { get; private set; }
        internal int RemainingSeconds { get; private set; }
        internal FocusState State { get; private set; }
        internal const int MaxMinutes = 120;
        internal bool IsBreak { get; private set; }
        internal string TimeText
        {
            get { return String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:00}:{1:00}", RemainingSeconds / 60, RemainingSeconds % 60); }
        }
        internal string Summary
        {
            get { return (IsBreak ? "休息" : "专注") + (State == FocusState.Paused ? "已暂停" : "中") + " · " + TimeText; }
        }
        internal bool Active { get { return State == FocusState.Running || State == FocusState.Paused; } }
        internal bool Quiet { get { return Active && !IsBreak; } }
        internal string CompletionText { get { return IsBreak ? "休息结束" : "专注完成"; } }
        internal event EventHandler Changed;
        internal event Action<bool> Completed;

        internal FocusSession(Func<long> clock)
        {
            this.clock = clock;
            Minutes = 25;
            RemainingSeconds = Minutes * 60;
        }

        [DllImport("kernel32.dll")]
        internal static extern long GetTickCount64();

        internal void SelectMinutes(int minutes, bool isBreak = false)
        {
            if (minutes < 1 || minutes > MaxMinutes || (isBreak && minutes != 5)) throw new ArgumentOutOfRangeException("minutes");
            if (Active || (Minutes == minutes && IsBreak == isBreak)) return;
            Minutes = minutes;
            IsBreak = isBreak;
            State = FocusState.Ready;
            RemainingSeconds = Minutes * 60;
            Notify();
        }

        internal void Start()
        {
            if (Active) return;
            RemainingSeconds = Minutes * 60;
            deadline = clock() + RemainingSeconds * 1000L;
            State = FocusState.Running;
            Notify();
        }

        internal void Pause()
        {
            if (State != FocusState.Running) return;
            long now = clock();
            Advance(now);
            if (State != FocusState.Running) return;
            pausedMilliseconds = deadline - now;
            State = FocusState.Paused;
            Notify();
        }

        internal void Resume()
        {
            if (State != FocusState.Paused) return;
            deadline = clock() + pausedMilliseconds;
            State = FocusState.Running;
            Notify();
        }

        internal void End()
        {
            Refresh();
            if (!Active) return;
            State = FocusState.Ended;
            RemainingSeconds = Minutes * 60;
            Notify();
        }

        internal void Refresh()
        {
            if (State == FocusState.Running) Advance(clock());
        }

        private void Advance(long now)
        {
            long remaining = deadline - now;
            if (remaining <= 0)
            {
                State = FocusState.Completed;
                RemainingSeconds = 0;
                Notify();
                if (Completed != null) Completed(remaining >= -LateNoticeMilliseconds);
                return;
            }
            int seconds = (int)((remaining + 999) / 1000);
            if (seconds == RemainingSeconds) return;
            RemainingSeconds = seconds;
            Notify();
        }

        private void Notify()
        {
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
}
