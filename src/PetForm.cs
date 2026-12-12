// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class PetForm : Form
    {
        private Theme theme;
        private readonly Preferences prefs;
        internal readonly Animation Animation = new Animation();
        private readonly ClickTracker pointer = new ClickTracker();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Timer timer = new Timer();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private const string TrayHint = "奶蛙陪伴 · 双击召回 / 右键设置";
        private readonly NotifyIcon tray = new NotifyIcon();
        internal readonly TodoStore Todos;
        internal TodoForm TodoPanel { get; private set; }
        internal readonly SpeechController Speech;
        internal SnippetForm SnippetPanel { get; private set; }
        internal ConversionForm ConversionPanel { get; private set; }
        internal PocketForm PocketPanel { get; private set; }
        internal DropChoiceForm DropPanel { get; private set; }
        private bool dropHover;
        private readonly string pocketRoot;
        private SpeechSettingsForm speechPanel;
        private ThemeForm themePanel;
        private readonly FocusSession focus = new FocusSession(FocusSession.GetTickCount64);
        private FocusForm focusPanel;
        private IntPtr sessionNotifications;
        private bool sessionLocked, sessionDisconnected, powerSuspended;
        private ActionSound audio, reactionAudio;
        private bool reactionSoundStarted;
        private Icon petIcon;
        private byte[] alphaPixels;
        private Point dragOrigin, lastPointer;
        private double lastMoveAt, checkAt, fullscreenSince;
        private double repeatAt = -1;
        private bool hidden, fullscreenCandidate, menuOpen, ready;
        private bool headCandidate, headPressGesture;
        private string lastFrame = "";
        internal readonly CrawlMotion Crawl = new CrawlMotion();
        internal bool HiddenByFullscreen { get { return hidden; } }
        internal bool HasReactionSound { get { return reactionAudio != null && reactionAudio.Available; } }

        internal PetForm(Theme loaded, Preferences settings, string pocketDirectory = null)
        {
            theme = loaded; prefs = settings;
            pocketRoot = pocketDirectory ?? StoragePaths.Current.PocketDirectory;
            Todos = new TodoStore(prefs.Ephemeral ? null : TodoStore.DefaultPath);
            if (!prefs.Ephemeral)
            {
                Speech = new SpeechController(Todos, Path.Combine(Preferences.DirectoryPath, "speech.json"));
                Speech.OpenTasks += delegate { ShowTodos(true); };
                Todos.Changed += delegate { Speech.TaskChanged(Todos.LastKind, Todos.LastText, SpeakerBounds(), prefs.AlwaysOnTop); };
                focus.Changed += delegate
                {
                    Speech.SetFocusQuiet(focus.Quiet, Now);
                    tray.Text = focus.Active ? "奶蛙陪伴 · " + focus.Summary : TrayHint;
                };
                focus.Completed += FocusCompleted;
            }
            Animation.Head.ReactionDuration = theme.ReactionDuration;
            Text = Desktop.WindowName; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; TopMost = prefs.AlwaysOnTop;
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            ClientSize = Painter.CanvasSize(theme, prefs.Size);
            if (!prefs.Ephemeral && prefs.CanvasVersion == 0 && prefs.X != int.MinValue && prefs.Y != int.MinValue)
            { int pad = Painter.Padding(theme, prefs.Size); prefs.X -= pad; prefs.Y -= pad; }
            prefs.CanvasVersion = 1;
            if (prefs.X == int.MinValue || prefs.Y == int.MinValue) Home(); else Location = Clamp(new Point(prefs.X, prefs.Y), Size);
            Cursor = Cursors.Hand;
            AllowDrop = prefs.AllowFileDrop;
            DragEnter += FileDragOver; DragOver += FileDragOver;
            DragLeave += delegate { dropHover = false; };
            DragDrop += delegate(object sender, DragEventArgs e)
            {
                dropHover = false;
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) ReceiveFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            Crawl.Reset(Location);
            menu.Font = Ui.Body;
            if (!SystemInformation.HighContrast)
            {
                menu.ForeColor = Ui.Text;
                menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
            }
            RefreshIcon();
            Icon = petIcon; LoadAudio(); BuildMenu();
            tray.Icon = petIcon; tray.Text = TrayHint; tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { Home(); if (!hidden) { Show(); Render(true); } Save(); };
            timer.Interval = 16; timer.Tick += delegate { Tick(); };
            Shown += delegate { ready = true; tray.Visible = !prefs.Ephemeral; Render(true); timer.Start(); if (theme.Recorded && prefs.RepeatAction && !theme.CanCrawl) repeatAt = Now + .6; if (!prefs.Ephemeral && Todos.View.PanelOpen) ShowTodos(false); };
            Shown += delegate
            {
                if (!prefs.Ephemeral && prefs.Notice.Length > 0)
                    tray.ShowBalloonTip(6000, "奶蛙设置", prefs.Notice, ToolTipIcon.Warning);
            };
            menu.Opening += delegate { menuOpen = true; BuildMenu(); };
            menu.Closed += delegate { menuOpen = false; };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000; p.ClassStyle |= 8; return p; }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (prefs != null && !prefs.Ephemeral && Desktop.WTSRegisterSessionNotification(Handle, 0))
                sessionNotifications = Handle;
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (sessionNotifications != IntPtr.Zero)
            {
                Desktop.WTSUnRegisterSessionNotification(sessionNotifications);
                sessionNotifications = IntPtr.Zero;
            }
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Desktop.WakeMessage) { Home(); if (!hidden) { Show(); Render(true); } Save(); return; }
            if (m.Msg == Desktop.TodoMessage) { ShowTodos(true); return; }
            if (m.Msg == Desktop.SnippetsMessage) { ShowSnippets(false); return; }
            if (m.Msg == Desktop.ConvertMessage) { ShowConverter(); return; }
            if (m.Msg == Desktop.PocketMessage) { ShowPocket(); return; }
            if (m.Msg == Desktop.ThemesMessage) { ShowThemes(); return; }
            if (m.Msg == Desktop.FocusMessage) { ShowFocus(); return; }
            if (m.Msg == Desktop.SessionChangeMessage) UpdateSessionState(m.WParam.ToInt32());
            if (m.Msg == Desktop.PowerMessage) UpdatePowerState(m.WParam.ToInt32());
            if (m.Msg == Desktop.SayMessage) { if (Speech != null) Speech.ManualLine(SpeakerBounds(), prefs.AlwaysOnTop); return; }
            if (m.Msg == Desktop.StatusMessage) { m.Result = (IntPtr)((hidden ? 1 : 0) | (Animation.Crawling ? 2 : 0) | (Animation.Laughing ? 4 : 0) | (Animation.Head.Held ? 8 : 0) | (Animation.Head.Active ? 16 : 0) | (prefs.Sound ? 32 : 0) | (HasReactionSound ? 64 : 0) | (TodoPanel != null && TodoPanel.Visible ? 128 : 0)); return; }
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
            if (m.Msg == 0x84 && ready && !pointer.Held)
            {
                long packed = m.LParam.ToInt64(); Point p = PointToClient(new Point((short)packed, (short)(packed >> 16)));
                m.Result = (IntPtr)(Hit(p) ? 1 : -1); return;
            }
            base.WndProc(ref m);
            if (m.Msg == 0x7E && ready) { Location = Clamp(Location, Size); Crawl.Reset(Location); Render(true); Save(); }
        }
        internal bool Hit(Point p)
        { return alphaPixels != null && p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height && alphaPixels.Length == Width * Height * 4 && alphaPixels[(p.Y * Width + p.X) * 4 + 3] > 28; }
        internal bool HitHead(Point p)
        {
            if (!Hit(p) || Animation.Laughing || Animation.Resting || Animation.Dragging) return false;
            int pad = Painter.Padding(theme, prefs.Size);
            float x = (p.X - pad) * 100f / prefs.Size, y = (p.Y - pad) * 100f / prefs.Size;
            if (Animation.Head.Active)
            {
                double sy = Math.Max(.70, Math.Min(1.10, 1 - Animation.Head.Amount));
                Rectangle body = theme.BodyBounds;
                double sx = 1 / Math.Sqrt(sy);
                x = (float)(theme.Width * .5 + (x - theme.Width * .5) / sx);
                y = (float)(body.Bottom - 1 + (y - body.Bottom + 1) / sy);
            }
            if (theme.CanCrawl && Animation.FacingLeft) x = theme.Width - x;
            return theme.HeadRegion.Contains(x, y);
        }
        private double Now { get { return clock.Elapsed.TotalSeconds; } }

        private void UpdateSessionState(int reason)
        {
            if (reason == Desktop.SessionLock) sessionLocked = true;
            else if (reason == Desktop.SessionConsoleDisconnect || reason == Desktop.SessionRemoteDisconnect) sessionDisconnected = true;
            else if (reason != Desktop.SessionUnlock && reason != Desktop.SessionConsoleConnect && reason != Desktop.SessionRemoteConnect) return;
            focus.Refresh();
            if (reason == Desktop.SessionUnlock) sessionLocked = false;
            if (reason == Desktop.SessionConsoleConnect || reason == Desktop.SessionRemoteConnect) sessionDisconnected = false;
        }
        private void UpdatePowerState(int reason)
        {
            if (reason != Desktop.PowerSuspend && reason != Desktop.PowerResume && reason != Desktop.PowerResumeAutomatic) return;
            powerSuspended = true;
            focus.Refresh();
            powerSuspended = reason == Desktop.PowerSuspend;
        }
        private void FocusCompleted(bool recentlyDue)
        {
            if (!recentlyDue || sessionNotifications == IntPtr.Zero || sessionLocked || sessionDisconnected || powerSuspended || hidden || fullscreenCandidate ||
                (focusPanel != null && focusPanel.Visible && focusPanel.WindowState != FormWindowState.Minimized)) return;
            IntPtr foreground = Desktop.GetForegroundWindow();
            if (foreground == IntPtr.Zero || Desktop.IsFullscreen(foreground, Handle, Screen.FromHandle(foreground).Bounds)) return;
            Speech.UtilityMessage(focus.CompletionText + "。", SpeakerBounds(), prefs.AlwaysOnTop);
        }

        private void Tick()
        {
            double now = Now;
            if (now >= checkAt && !menuOpen && !pointer.Held)
            {
                checkAt = now + .12;
                bool detected = prefs.HideFullscreen && Desktop.IsFullscreen(Desktop.GetForegroundWindow(), Handle, Screen.FromRectangle(Bounds).Bounds);
                if (detected != fullscreenCandidate) { fullscreenCandidate = detected; fullscreenSince = now; }
                if (hidden != detected && now - fullscreenSince >= (detected ? .18 : .26)) SetHidden(detected);
            }
            focus.Refresh();
            if (hidden) return;
            Point p = PointToClient(Cursor.Position);
            bool hovered = Hit(p) || menuOpen || pointer.Held;
            PointF? gazeOrigin = theme.GazeOrigin(prefs.Size);
            if (gazeOrigin.HasValue) { int pad = Painter.Padding(theme, prefs.Size); gazeOrigin = new PointF(gazeOrigin.Value.X + pad, gazeOrigin.Value.Y + pad); }
            if (theme.CanCrawl && Animation.FacingLeft && gazeOrigin.HasValue) gazeOrigin = new PointF(Width - gazeOrigin.Value.X, gazeOrigin.Value.Y);
            PointF target = NaiwaCompanion.Animation.GazeTarget(p, ClientSize, hovered, prefs.FollowPointer, gazeOrigin);
            if (theme.CanCrawl && Animation.FacingLeft) target.X = -target.X;
            bool wasLaughing = Animation.Laughing;
            Animation.Advance(now, target, theme.Duration, theme.BlinkFrames / theme.BlinkFps, !theme.Recorded);
            if (Animation.Head.Reacting)
            {
                if (!reactionSoundStarted) { reactionSoundStarted = true; if (prefs.Sound && reactionAudio != null) reactionAudio.Play(); }
            }
            else if (reactionSoundStarted) { reactionSoundStarted = false; if (reactionAudio != null) reactionAudio.Stop(); }
            if (wasLaughing && !Animation.Laughing)
            {
                if (audio != null) audio.Stop();
                if (theme.ReturnsToIdle) Animation.Stand(now);
                if (prefs.RepeatAction && !theme.CanCrawl) repeatAt = now + .85;
            }
            Animation.Crawling = theme.CanCrawl && prefs.CrawlEnabled && !Animation.Head.Active;
            if (theme.CanCrawl)
            {
                bool paused = !Animation.Crawling || Animation.Laughing || Animation.StandAt >= 0 || Animation.Dragging || pointer.Held || menuOpen || dropHover || (DropPanel != null && DropPanel.Visible) || prefs.Ephemeral;
                Point next = Crawl.Advance(now, Screen.FromRectangle(Bounds).WorkingArea, Size, theme.Manifest.crawlSpeed * prefs.Size / 100.0, paused);
                if (!paused) Location = next;
                Animation.CrawlTime = Crawl.Time; Animation.FacingLeft = Crawl.Direction < 0;
            }
            if (repeatAt >= 0 && now >= repeatAt && !pointer.Held && !menuOpen) { repeatAt = -1; Laugh(); }
            Render(false);
            if (Speech != null)
            {
                Speech.CheckSnooze(now);
                bool editing = (TodoPanel != null && TodoPanel.ContainsFocus) || (SnippetPanel != null && SnippetPanel.ContainsFocus) || (ConversionPanel != null && ConversionPanel.ContainsFocus) || (PocketPanel != null && PocketPanel.ContainsFocus) || (DropPanel != null && DropPanel.Visible) || (speechPanel != null && speechPanel.ContainsFocus) || (themePanel != null && themePanel.ContainsFocus) || (focusPanel != null && focusPanel.ContainsFocus);
                Speech.Tick(now, pointer.Held || menuOpen || Animation.Head.Active || Animation.Laughing || Animation.Dragging || Animation.DropAt >= 0 || Animation.PokeAt >= 0, editing, SpeakerBounds(), prefs.AlwaysOnTop);
            }
            // When the gaze settles, reduce idle wakeups. Playback still uses its own clock.
            bool changingEyes = !Animation.Resting && Math.Abs(Animation.GazeX - target.X) + Math.Abs(Animation.GazeY - target.Y) > .01;
            timer.Interval = Animation.Active || Animation.Crawling || changingEyes ? 16 : 80;
        }
        internal void SetHidden(bool value)
        {
            if (hidden == value) return;
            hidden = value; bool resting = Animation.Resting;
            headCandidate = headPressGesture = false;
            dropHover = false;
            repeatAt = -1;
            Animation.Crawling = false; Crawl.Reset(Location);
            Animation.Stop(Now); Animation.Resting = resting;
            StopAudio(); pointer.Cancel(); Capture = false;
            if (TodoPanel != null) TodoPanel.SetSuspended(value);
            if (SnippetPanel != null) SnippetPanel.SuspendForFullscreen(value);
            if (ConversionPanel != null) ConversionPanel.SuspendForFullscreen(value);
            if (PocketPanel != null) PocketPanel.SuspendForFullscreen(value);
            if (DropPanel != null) DropPanel.SuspendForFullscreen(value);
            if (speechPanel != null) speechPanel.SuspendForFullscreen(value);
            if (themePanel != null) themePanel.SuspendForFullscreen(value);
            if (focusPanel != null) focusPanel.SuspendForFullscreen(value);
            if (Speech != null) Speech.HideForFullscreen(value, Now);
            if (value) { Hide(); timer.Interval = 150; }
            else { Show(); timer.Interval = 16; Render(true); }
        }
        internal void Render(bool force)
        {
            if (!IsHandleCreated || hidden || IsDisposed) return;
            string key = prefs.Size + "/" + theme.ActionName + "/" + (Animation.Resting ? "rest" : Animation.Laughing ? "laugh" + (int)(Animation.LaughTime * theme.Fps) : Animation.Blinking ? "blink" + (int)((Animation.Time - Animation.BlinkAt) * theme.BlinkFps) : "eye" + Math.Round(Animation.GazeX * 30) + "," + Math.Round(Animation.GazeY * 30));
            if (theme.CanCrawl) key += "/crawl/" + Animation.Crawling + "/" + Animation.FacingLeft + "/" + theme.CrawlFrameIndex(Animation.CrawlTime) + "/" + Left + "/" + Top;
            if (Animation.Head.Reacting) key += "/reaction/" + (int)(Animation.Head.ReactionTime * (theme.ReactionAction != null ? theme.ReactionAction.fps : 60));
            if (Animation.Head.Active || Animation.PokeAt >= 0 || Animation.DropAt >= 0 || Animation.StandAt >= 0 || Animation.Dragging || Math.Abs(Animation.Tilt) > .01) key += "/" + (int)(Now * 60);
            if (!force && key == lastFrame) return;
            using (Bitmap image = Painter.Render(theme, Animation, prefs.Size))
            { alphaPixels = Painter.ReadPixels(image, alphaPixels); Desktop.Present(Handle, image, Location); }
            lastFrame = key;
        }
        private void LoadAudio()
        {
            if (audio != null) { audio.Stop(); audio.Dispose(); audio = null; }
            if (reactionAudio != null) { reactionAudio.Dispose(); reactionAudio = null; }
            reactionSoundStarted = false;
            try { audio = new ActionSound(theme.SoundBytes(false)); }
            catch (Exception e) { Preferences.Log(e); }
            try { reactionAudio = new ActionSound(theme.SoundBytes(true)); }
            catch (Exception e) { Preferences.Log(e); }
        }
        private void StopAudio()
        { if (audio != null) audio.Stop(); if (reactionAudio != null) reactionAudio.Stop(); reactionSoundStarted = false; }
        internal bool Laugh()
        {
            if (theme.CanCrawl && theme.SelectedAction.id == theme.Manifest.locomotionAction)
            { if (hidden) return false; prefs.CrawlEnabled = true; Animation.Stop(Now); Animation.Crawling = true; Save(); Render(true); return true; }
            if (hidden || !Animation.StartLaugh(Now)) return false;
            timer.Interval = 16;
            StopAudio(); repeatAt = -1;
            if (prefs.Sound && audio != null) audio.Play(); if (Speech != null) Speech.Interaction("laugh", Now); Render(true); return true;
        }
        private void StopLaugh() { repeatAt = -1; Animation.Stop(Now); StopAudio(); Render(true); }
        internal void PlayAction(string id)
        { StopLaugh(); theme.SelectAction(id); LoadAudio(); Laugh(); }
        internal void DemoHeadPress()
        { repeatAt = -1; StopAudio(); Animation.DemoHeadPress(Now); if (Speech != null) Speech.Interaction("head", Now); timer.Interval = 16; Render(true); }
        private void ToggleCrawl()
        { prefs.CrawlEnabled = !prefs.CrawlEnabled; StopLaugh(); Animation.Crawling = prefs.CrawlEnabled; Crawl.Reset(Location); Save(); }
        private static ToolStripMenuItem Item(ToolStripItemCollection items, string label, EventHandler action = null, bool selected = false)
        {
            var item = new ToolStripMenuItem(label, null, action) { Checked = selected };
            items.Add(item);
            return item;
        }

        private void BuildMenu()
        {
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            ToolStripItemCollection items = menu.Items;
            string todos = Todos.PendingCount == 0 ? "小待办…" : "小待办 · " + Todos.PendingCount + " 件待完成";
            Item(items, todos, delegate { ShowTodos(true); });
            Item(items, focus.Active ? focus.Summary : "专注计时…", delegate { ShowFocus(); });
            if (focus.Active)
            {
                if (focus.State == FocusState.Paused) Item(items, "继续计时", delegate { focus.Resume(); });
                else Item(items, "暂停计时", delegate { focus.Pause(); });
            }
            Item(items, "文件转换…", delegate { ShowConverter(); });
            Item(items, "文件口袋…", delegate { ShowPocket(); });
            Item(items, "文字收藏…", delegate { ShowSnippets(false); });
            Item(items, "收藏剪贴板文字…", delegate { ShowSnippets(true); });
            items.Add(new ToolStripSeparator());
            Item(items, "主题…", delegate { ShowThemes(); });
            BuildActionsMenu(Item(items, "动作").DropDownItems);
            if (Speech != null)
            {
                ToolStripItemCollection speech = Item(items, "奶蛙说话").DropDownItems;
                Item(speech, "说一句", delegate { Speech.ManualLine(SpeakerBounds(), prefs.AlwaysOnTop); });
                Item(speech, "汇报待办", delegate { Speech.Report(SpeakerBounds(), prefs.AlwaysOnTop); });
                Item(speech, "安静 1 小时", delegate { if (!Speech.MuteHour()) MessageBox.Show(Speech.Settings.Error, "设置未保存"); });
                Item(speech, "说话设置…", delegate { ShowSpeechSettings(); });
            }
            Item(items, "允许拖文件到奶蛙", delegate { SetFileDropEnabled(!prefs.AllowFileDrop); }, prefs.AllowFileDrop);
            BuildDisplayMenu(Item(items, "显示与交互").DropDownItems);
            Item(items, "回到屏幕右下角", delegate { Home(); Render(true); Save(); });
            items.Add(new ToolStripSeparator());
            ToolStripItemCollection help = Item(items, "帮助").DropDownItems;
            Item(help, "使用说明", delegate { OpenGuide(); });
            Item(help, "项目与素材来源", delegate { Process.Start("https://github.com/iloveqjh/naiwa-companion"); });
            Item(items, "退出奶蛙", delegate { Close(); });
        }

        private void BuildActionsMenu(ToolStripItemCollection items)
        {
            if (theme.CanCrawl)
                Item(items, prefs.CrawlEnabled ? "暂停爬行（单击）" : "开始爬行（单击）", delegate { ToggleCrawl(); }, prefs.CrawlEnabled);
            Item(items, theme.ActionName + "（双击）", delegate { Laugh(); });
            Item(items, "按头回弹（演示）", delegate { DemoHeadPress(); });
            if (theme.Recorded)
            {
                ToolStripItemCollection actions = Item(items, "选择动作").DropDownItems;
                foreach (RecordedAction action in theme.Manifest.actions)
                {
                    string id = action.id;
                    Item(actions, action.name, delegate { PlayAction(id); }, id == theme.SelectedAction.id);
                }
            }
            if (!theme.CanCrawl) Item(items, "循环当前动作", delegate { prefs.RepeatAction = !prefs.RepeatAction; if (!prefs.RepeatAction) repeatAt = -1; else if (!Animation.Laughing) repeatAt = Now + .2; Save(); }, prefs.RepeatAction);
            Item(items, "恢复待机", delegate
            {
                if (theme.CanCrawl) { prefs.CrawlEnabled = false; Animation.Crawling = false; Save(); }
                repeatAt = -1;
                if (Animation.Resting) Animation.Stand(Now); else StopLaugh();
                Render(true);
            });
            items.Add(new ToolStripSeparator());
            ToolStripMenuItem sound = Item(items, "动作声音", delegate { prefs.Sound = !prefs.Sound; if (!prefs.Sound) StopAudio(); Save(); }, prefs.Sound);
            sound.Enabled = (audio != null && audio.Available) || (reactionAudio != null && reactionAudio.Available);
        }

        private void BuildDisplayMenu(ToolStripItemCollection items)
        {
            ToolStripItemCollection sizes = Item(items, "大小").DropDownItems;
            int[] values = { 65, 85, 110, 135 };
            foreach (int value in values)
            {
                int size = value;
                Item(sizes, value + "%", delegate { SetSize(size); }, prefs.Size == value);
            }
            Item(items, "眼神跟随鼠标", delegate { prefs.FollowPointer = !prefs.FollowPointer; Save(); }, prefs.FollowPointer);
            Item(items, "总在最上面", delegate
            {
                prefs.AlwaysOnTop = !prefs.AlwaysOnTop;
                TopMost = prefs.AlwaysOnTop;
                Form[] windows = { TodoPanel, SnippetPanel, ConversionPanel, PocketPanel, DropPanel, speechPanel, themePanel, focusPanel };
                foreach (Form window in windows) if (window != null && !window.IsDisposed) window.TopMost = TopMost;
                Save();
            }, prefs.AlwaysOnTop);
            Item(items, "全屏时自动隐藏", delegate { prefs.HideFullscreen = !prefs.HideFullscreen; if (!prefs.HideFullscreen) SetHidden(false); Save(); }, prefs.HideFullscreen);
        }

        internal void ShowThemes()
        {
            if (themePanel == null || themePanel.IsDisposed)
            {
                var library = new ThemeLibrary(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(Preferences.DirectoryPath, "themes"));
                themePanel = new ThemeForm(library, () => theme.Folder, () => prefs.Assets, SwitchTheme);
                if (hidden) themePanel.SuspendForFullscreen(true);
            }
            themePanel.Reveal(prefs.AlwaysOnTop);
        }

        internal void ShowTodos(bool activate)
        {
            if (TodoPanel == null || TodoPanel.IsDisposed)
            {
                TodoPanel = new TodoForm(Todos, prefs.AlwaysOnTop);
                TodoPanel.FocusRequested += delegate(string id)
                {
                    if (hidden) return;
                    ShowFocus();
                    focusPanel.LinkTask(id);
                };
            }
            TodoPanel.OpenNear(Bounds, activate && !hidden);
            if (hidden) TodoPanel.SetSuspended(true);
        }
        internal void ShowFocus()
        {
            if (focusPanel == null || focusPanel.IsDisposed) focusPanel = new FocusForm(focus, Todos);
            focusPanel.Reveal(prefs.AlwaysOnTop, hidden);
        }
        internal void ShowSnippets(bool clipboard)
        {
            if (SnippetPanel == null || SnippetPanel.IsDisposed) SnippetPanel = new SnippetForm(new SnippetStore(prefs.Ephemeral ? null : Path.Combine(Preferences.DirectoryPath, "snippets.json")));
            SnippetPanel.Reveal(prefs.AlwaysOnTop, hidden); if (clipboard) SnippetPanel.CaptureClipboard();
        }
        internal void ShowConverter()
        {
            if (ConversionPanel == null || ConversionPanel.IsDisposed)
            {
                ConversionPanel = new ConversionForm(prefs.Ephemeral);
                ConversionPanel.Finished += delegate { if (Speech != null) Speech.UtilityMessage(ConversionPanel.CompletionMessage, SpeakerBounds(), prefs.AlwaysOnTop); };
            }
            ConversionPanel.Reveal(prefs.AlwaysOnTop, hidden);
        }
        private void FileDragOver(object sender, DragEventArgs e)
        {
            bool accept = prefs.AllowFileDrop && !hidden && e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffect & DragDropEffects.Copy) != 0 && (PocketPanel == null || !PocketPanel.Busy);
            e.Effect = accept ? DragDropEffects.Copy : DragDropEffects.None; dropHover = accept;
        }
        internal void SetFileDropEnabled(bool enabled)
        {
            prefs.AllowFileDrop = enabled; AllowDrop = enabled; dropHover = false;
            if (!enabled && DropPanel != null) { DropPanel.Dispose(); DropPanel = null; }
            Save();
        }
        internal void ReceiveFiles(string[] paths)
        {
            if (!prefs.AllowFileDrop || paths == null || paths.Length == 0 || hidden) return;
            if (DropPanel != null) DropPanel.Dispose();
            DropPanel = new DropChoiceForm(paths, delegate(string[] selected) { ShowPocket(); PocketPanel.StashFiles(selected); }, ConvertFiles, ShowPocket);
            DropPanel.Reveal(prefs.AlwaysOnTop);
        }
        internal void ConvertFiles(string[] paths) { ShowConverter(); ConversionPanel.AddFiles(paths); }
        internal void ShowPocket()
        {
            if (PocketPanel == null || PocketPanel.IsDisposed)
            {
                PocketPanel = new PocketForm(new PocketStore(pocketRoot, prefs.Ephemeral ? null : Preferences.DirectoryPath), ConvertFiles);
                PocketPanel.Finished += delegate { if (Speech != null) Speech.UtilityMessage(PocketPanel.CompletionMessage, SpeakerBounds(), prefs.AlwaysOnTop); };
            }
            PocketPanel.Reveal(prefs.AlwaysOnTop, hidden);
        }
        private void ShowSpeechSettings()
        {
            if (speechPanel != null) speechPanel.Dispose();
            speechPanel = new SpeechSettingsForm(Speech, delegate { Speech.Reset(Now); }); speechPanel.Reveal(prefs.AlwaysOnTop, hidden);
        }
        private Rectangle SpeakerBounds()
        {
            int pad = Painter.Padding(theme, prefs.Size); Rectangle body = theme.BodyBounds;
            return new Rectangle(Left + pad + body.Left * prefs.Size / 100, Top + pad + body.Top * prefs.Size / 100, Math.Max(1, body.Width * prefs.Size / 100), Math.Max(1, body.Height * prefs.Size / 100));
        }
        private void SwitchTheme(string folder)
        {
            Theme replacement = new Theme(folder);
            if (!replacement.Original)
            {
                replacement.Dispose();
                throw new InvalidDataException("找不到可用的主题素材。");
            }
            StopLaugh();
            Theme previous = theme;
            theme = replacement;
            previous.Dispose();
            if (theme.Recorded) prefs.ThemeFolder = folder;
            else { prefs.Assets = folder; prefs.ThemeFolder = ""; }
            Animation.Crawling = false;
            Animation.FacingLeft = false;
            Animation.Head.ReactionDuration = theme.ReactionDuration;
            RefreshIcon();
            LoadAudio();
            SetSize(prefs.Size);
            if (theme.Recorded && prefs.RepeatAction && !theme.CanCrawl) repeatAt = Now + .6;
        }
        private void OpenGuide()
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "使用说明.txt");
            Process.Start(File.Exists(local) ? local : "https://github.com/iloveqjh/naiwa-companion/blob/main/docs/使用指南.md");
        }
        internal void SetSize(int percent)
        {
            int bottom = Bottom, center = Left + Width / 2; prefs.Size = Math.Max(50, Math.Min(150, percent));
            ClientSize = Painter.CanvasSize(theme, prefs.Size);
            Location = prefs.Ephemeral ? new Point(-20000, -20000) : Clamp(new Point(center - Width / 2, bottom - Height), Size); Crawl.Reset(Location); Render(true); Save();
        }
        internal static Point Clamp(Point desired, Size size)
        {
            Rectangle area = Screen.FromRectangle(new Rectangle(desired, size)).WorkingArea;
            return new Point(Math.Max(area.Left, Math.Min(desired.X, area.Right - size.Width)), Math.Max(area.Top, Math.Min(desired.Y, area.Bottom - size.Height)));
        }
        private void Home()
        {
            Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = Clamp(new Point(screen.Right - Width - 24, screen.Bottom - Height), Size);
            Crawl.Reset(Location);
        }
        private void Save()
        {
            prefs.X = Left; prefs.Y = Top;
            string previousError = prefs.Error;
            if (!prefs.Save() && previousError != prefs.Error)
            {
                Preferences.Log(new IOException(prefs.Error));
                tray.ShowBalloonTip(6000, "设置未保存", prefs.Error, ToolTipIcon.Warning);
            }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                // Let capture loss finish a drag or head press before clearing the click tracker.
                Capture = false; pointer.Cancel(); menu.Show(this, e.Location); return;
            }
            if (e.Button != MouseButtons.Left) return;
            timer.Interval = 16;
            if (Speech != null && Speech.Bubble != null) Speech.Bubble.Hide();
            headPressGesture = false;
            headCandidate = HitHead(e.Location);
            pointer.Down(PointToScreen(e.Location)); dragOrigin = Location; lastPointer = pointer.Origin; lastMoveAt = Now; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (!pointer.Held) return;
            Point p = PointToScreen(e.Location); pointer.Move(p);
            if (headPressGesture && Animation.Head.Held)
            { Animation.Head.Pull(p.Y - pointer.Origin.Y, theme.BodyBounds.Height * prefs.Size / 100.0); return; }
            if (headCandidate && HeadPressMotion.DownwardGesture(pointer.Origin, p))
            {
                if (Animation.BeginHeadPress(Now))
                {
                    headPressGesture = true;
                    timer.Interval = 16;
                    repeatAt = -1; StopAudio();
                    Animation.Head.Pull(p.Y - pointer.Origin.Y, theme.BodyBounds.Height * prefs.Size / 100.0);
                    Render(true); return;
                }
            }
            if (!pointer.Moved) return;
            headCandidate = false;
            if (!Animation.Dragging) { repeatAt = -1; Animation.BeginDrag(Now); StopAudio(); }
            Animation.DragVelocity(Now, p.X - lastPointer.X, Now - lastMoveAt); lastMoveAt = Now; lastPointer = p;
            Location = new Point(dragOrigin.X + p.X - pointer.Origin.X, dragOrigin.Y + p.Y - pointer.Origin.Y); Render(true);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); if (e.Button != MouseButtons.Left || !pointer.Held) return;
            headCandidate = false;
            if (headPressGesture && Animation.Head.Held)
            {
                headPressGesture = false;
                Animation.Head.Advance(Now); Animation.Head.Release(Now); pointer.Cancel(); Capture = false;
                if (Speech != null) Speech.Interaction("head", Now);
                Crawl.Reset(Location); Render(true); return;
            }
            bool moved = pointer.Moved;
            bool twice = pointer.Up(PointToScreen(e.Location), Now, SystemInformation.DoubleClickTime, SystemInformation.DoubleClickSize); Capture = false;
            if (moved) { Animation.Release(Now); Location = Clamp(Location, Size); Crawl.Reset(Location); if (Speech != null) Speech.Interaction("drag", Now); Save(); }
            else if (theme.CanCrawl && !twice) ToggleCrawl();
            else if (twice) Laugh();
            else if (Animation.Resting) Animation.Stand(Now);
            else { int pad = Painter.Padding(theme, prefs.Size); bool poked = Animation.Poke(Now, new PointF((e.X - pad) * 100f / prefs.Size, (e.Y - pad) * 100f / prefs.Size), new Size(theme.Width, theme.Height), theme.Belly); if (Speech != null) Speech.Interaction(poked ? "belly" : "click", Now); }
            Render(true);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && pointer.Held)
            {
                headCandidate = false; pointer.Cancel();
                if (headPressGesture && Animation.Head.Held) Animation.Head.Release(Now); else if (Animation.Dragging) Animation.Release(Now);
                headPressGesture = false;
                Location = Clamp(Location, Size); Crawl.Reset(Location); Render(true); Save();
            }
        }
        private void RefreshIcon()
        {
            Icon previous = petIcon;
            using (Bitmap small = new Bitmap(theme.Idle, 32, 32))
            {
                IntPtr native = small.GetHicon();
                try { using (Icon temp = Icon.FromHandle(native)) petIcon = (Icon)temp.Clone(); }
                finally { Desktop.DestroyIcon(native); }
            }
            Icon = petIcon; tray.Icon = petIcon; if (previous != null) previous.Dispose();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && SnippetPanel != null && !SnippetPanel.IsDisposed && !SnippetPanel.ConfirmExit())
            {
                e.Cancel = true;
                base.OnFormClosing(e);
                return;
            }
            timer.Stop();
            if (focusPanel != null) focusPanel.ShutdownPanel();
            if (ConversionPanel != null) ConversionPanel.CancelAndWait();
            if (PocketPanel != null) PocketPanel.CancelAndWait();
            if (TodoPanel != null && !TodoPanel.IsDisposed) TodoPanel.Shutdown();
            if (SnippetPanel != null) SnippetPanel.ShutdownPanel();
            if (ConversionPanel != null) ConversionPanel.ShutdownPanel();
            if (PocketPanel != null) PocketPanel.ShutdownPanel();
            if (DropPanel != null) DropPanel.ShutdownPanel();
            if (speechPanel != null) speechPanel.ShutdownPanel();
            Save(); StopAudio(); base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (PocketPanel != null && !PocketPanel.IsDisposed) PocketPanel.CancelAndWait();
                if (ConversionPanel != null && !ConversionPanel.IsDisposed) ConversionPanel.CancelAndWait();
                Form[] windows = { focusPanel, themePanel, PocketPanel, DropPanel, SnippetPanel, ConversionPanel, speechPanel, TodoPanel };
                foreach (Form window in windows) if (window != null && !window.IsDisposed) window.Dispose();
                if (Speech != null) Speech.Dispose();
                timer.Dispose(); tray.Visible = false; tray.Dispose();
                menu.Dispose();
                if (audio != null) audio.Dispose();
                if (reactionAudio != null) reactionAudio.Dispose();
                if (petIcon != null) petIcon.Dispose();
                theme.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
