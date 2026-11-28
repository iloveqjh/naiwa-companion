// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class ThemeChoice : IDisposable
    {
        internal string Folder, Name, Details, Error;
        internal Bitmap Preview;

        public void Dispose()
        {
            if (Preview != null) Preview.Dispose();
        }
    }

    internal sealed class ThemeLibrary
    {
        private const string RecordedFile = "theme.nct";
        private const string ClassicFile = "素材.nwp";
        private const string ClassicAudio = "原版笑声.wav";
        private const string StagingPrefix = ".import-";
        private readonly string installation, library;

        internal ThemeLibrary(string installation, string library)
        {
            this.installation = installation;
            this.library = library;
        }

        internal static string ClassicFolder(string preferred, string installation)
        {
            if (HasPackage(preferred, ClassicFile) && !HasPackage(preferred, RecordedFile)) return preferred;
            if (HasPackage(installation, ClassicFile)) return installation;
            return "";
        }

        internal static bool HasPackage(string folder, string name)
        {
            return !String.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, name));
        }

        internal static bool SameFolder(string a, string b)
        {
            return !String.IsNullOrWhiteSpace(a) && !String.IsNullOrWhiteSpace(b) &&
                String.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        internal List<ThemeChoice> Read(string preferredClassic, string current, CancellationToken cancellation)
        {
            var folders = new List<string>();
            string classic = ClassicFolder(preferredClassic, installation);
            if (classic.Length > 0) folders.Add(classic);
            AddRecordedFolders(Path.Combine(installation, "themes"), folders);
            AddRecordedFolders(library, folders);
            if ((HasPackage(current, RecordedFile) || HasPackage(current, ClassicFile)) &&
                !folders.Exists(folder => SameFolder(folder, current))) folders.Add(current);
            var choices = new List<ThemeChoice>(folders.Count);
            try
            {
                foreach (string folder in folders)
                {
                    cancellation.ThrowIfCancellationRequested();
                    choices.Add(ReadChoice(folder));
                }
                return choices;
            }
            catch
            {
                foreach (ThemeChoice item in choices) item.Dispose();
                throw;
            }
        }

        private static void AddRecordedFolders(string root, List<string> folders)
        {
            if (!Directory.Exists(root)) return;
            string[] entries = Directory.GetDirectories(root);
            Array.Sort(entries, StringComparer.OrdinalIgnoreCase);
            foreach (string folder in entries)
            {
                if (Path.GetFileName(folder).StartsWith(StagingPrefix, StringComparison.OrdinalIgnoreCase) ||
                    !HasPackage(folder, RecordedFile) || folders.Exists(prior => SameFolder(prior, folder))) continue;
                folders.Add(folder);
            }
        }

        private static ThemeChoice ReadChoice(string folder)
        {
            try
            {
                using (Theme theme = new Theme(folder))
                {
                    if (!theme.Original) throw new InvalidDataException("找不到主题文件。");
                    return new ThemeChoice
                    {
                        Folder = folder,
                        Name = theme.Name,
                        Details = Details(theme),
                        Preview = Thumbnail(theme)
                    };
                }
            }
            catch (Exception error)
            {
                return new ThemeChoice { Folder = folder, Name = Path.GetFileName(folder), Details = "主题无法读取", Error = error.Message };
            }
        }

        private static string Details(Theme theme)
        {
            if (!theme.Recorded) return "眼神跟随 · 捧腹大笑";
            var actions = new List<string>();
            foreach (RecordedAction action in theme.Manifest.actions)
            {
                if (action.id == theme.Manifest.headReactionAction) continue;
                actions.Add(action.id == theme.Manifest.locomotionAction ? "持续爬行" : action.name);
                if (actions.Count == 2) break;
            }
            return actions.Count == 0 ? theme.ReactionName : String.Join(" · ", actions);
        }

        private static Bitmap Thumbnail(Theme theme)
        {
            Size canvas = new Size(190, 210);
            Rectangle body = theme.BodyBounds;
            double scale = Math.Min((double)canvas.Width / body.Width, (double)canvas.Height / body.Height);
            Size size = new Size(Math.Max(1, (int)(body.Width * scale)), Math.Max(1, (int)(body.Height * scale)));
            var sample = new Bitmap(canvas.Width, canvas.Height);
            using (Graphics graphics = Graphics.FromImage(sample))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(theme.Idle, new Rectangle((canvas.Width - size.Width) / 2, (canvas.Height - size.Height) / 2,
                    size.Width, size.Height), body, GraphicsUnit.Pixel);
            }
            return sample;
        }

        internal string Import(string source, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            bool recorded = String.Equals(Path.GetExtension(source), ".nct", StringComparison.OrdinalIgnoreCase);
            if (!recorded && !String.Equals(Path.GetExtension(source), ".nwp", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 .nct 主题包或 .nwp 经典素材。");

            string file = recorded ? RecordedFile : ClassicFile;
            long maximum = (recorded ? 256L : 100L) * 1024 * 1024;
            long length = new FileInfo(source).Length;
            if (length == 0 || length > maximum) throw new InvalidDataException("素材包为空或超出大小限制。");
            string sourceFolder = Path.GetDirectoryName(source);
            if (String.Equals(Path.GetFileName(source), file, StringComparison.OrdinalIgnoreCase) &&
                (recorded ? SameFolder(Path.GetDirectoryName(sourceFolder), Path.Combine(installation, "themes")) ||
                    SameFolder(Path.GetDirectoryName(sourceFolder), library) :
                    SameFolder(sourceFolder, installation) && !HasPackage(sourceFolder, RecordedFile)))
            {
                Validate(sourceFolder, recorded);
                return sourceFolder;
            }

            Directory.CreateDirectory(library);
            string staging = Path.Combine(library, StagingPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                string key = Copy(source, Path.Combine(staging, file), maximum, cancellation);
                if (!recorded)
                {
                    string sound = Path.Combine(sourceFolder, ClassicAudio);
                    if (File.Exists(sound) && new FileInfo(sound).Length <= 20L * 1024 * 1024)
                        key += "-" + Copy(sound, Path.Combine(staging, ClassicAudio), 20L * 1024 * 1024, cancellation);
                }
                Validate(staging, recorded);
                cancellation.ThrowIfCancellationRequested();
                string destination = Path.Combine(library, (recorded ? "theme-" : "classic-") + key);
                // Both paths are on the same volume. Rename publishes only a complete, validated directory.
                try { Directory.Move(staging, destination); }
                catch (IOException)
                {
                    if (!Directory.Exists(destination)) throw;
                    Validate(destination, recorded);
                }
                return destination;
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    File.Delete(Path.Combine(staging, file));
                    File.Delete(Path.Combine(staging, ClassicAudio));
                    Directory.Delete(staging);
                }
            }
        }

        private static void Validate(string folder, bool recorded)
        {
            using (Theme loaded = new Theme(folder))
                if (!loaded.Original || loaded.Recorded != recorded) throw new InvalidDataException("无法识别这份素材。");
        }

        private static string Copy(string source, string output, long maximum, CancellationToken cancellation)
        {
            long length = 0;
            var buffer = new byte[128 * 1024];
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (SHA256 digest = SHA256.Create())
            using (var stream = new CryptoStream(target, digest, CryptoStreamMode.Write))
            {
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    length += count;
                    if (length > maximum) throw new InvalidDataException("素材包超出大小限制。");
                    stream.Write(buffer, 0, count);
                }
                stream.FlushFinalBlock();
                return BitConverter.ToString(digest.Hash, 0, 12).Replace("-", "").ToLowerInvariant();
            }
        }
    }

    internal sealed class ThemeForm : Form
    {
        private readonly ThemeLibrary library;
        private readonly Func<string> activeFolder, preferredClassic;
        private readonly Action<string> apply;
        private readonly Panel listViewport = new Panel { AutoScroll = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        private readonly TableLayoutPanel list = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 4, 0)
        };
        private readonly Button import = Ui.Button("导入主题…", true);
        private readonly Button download = Ui.Button("下载经典素材…");
        private readonly Label status = Ui.Label("", Ui.Small, Ui.Muted);
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly List<ThemeChoice> choices = new List<ThemeChoice>();
        private readonly List<Button> actions = new List<Button>();
        private bool suspended, wasVisible, busy;
        private Task work;

        internal ThemeForm(ThemeLibrary library, Func<string> activeFolder, Func<string> preferredClassic, Action<string> apply)
        {
            this.library = library;
            this.activeFolder = activeFolder;
            this.preferredClassic = preferredClassic;
            this.apply = apply;
            Ui.Setup(this);
            Text = "主题 · 奶蛙陪伴";
            StartPosition = FormStartPosition.CenterScreen;
            listViewport.Controls.Add(list);
            listViewport.SizeChanged += delegate
            {
                if (choices.Count == 0 || LayoutColumns() == list.ColumnCount) return;
                ClearCards();
                PaintChoices();
            };

            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(22, 18, 22, 15) };
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var header = Bar();
            header.Margin = new Padding(0, 0, 0, 18);
            Label title = Ui.Label("主题", Ui.Title);
            title.Anchor = AnchorStyles.Left;
            header.Controls.Add(title, 0, 0);
            header.Controls.Add(import, 1, 0);
            var footer = Bar();
            footer.Margin = new Padding(0, 11, 0, 0);
            status.Anchor = AnchorStyles.Left;
            status.AccessibleName = "主题状态";
            status.AutoSize = false;
            status.AutoEllipsis = true;
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            footer.Controls.Add(status, 0, 0);
            footer.Controls.Add(download, 1, 0);
            shell.Controls.Add(header, 0, 0);
            shell.Controls.Add(listViewport, 0, 1);
            shell.Controls.Add(footer, 0, 2);
            Controls.Add(shell);
            import.Click += Import;
            download.Click += Download;
            Rectangle monitor = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size extent = SizeFromClientSize(new Size(Scaled(710), Scaled(438)));
            Size = new Size(Math.Min(extent.Width, monitor.Width - 32), Math.Min(extent.Height, monitor.Height - 32));
            MinimumSize = new Size(Math.Min(Scaled(630), Size.Width), Math.Min(Scaled(385), Size.Height));
        }

        private static TableLayoutPanel Bar()
        {
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return bar;
        }

        internal void Reveal(bool topMost)
        {
            bool refresh = !Visible;
            TopMost = topMost;
            if (!suspended) { Show(); WindowState = FormWindowState.Normal; Activate(); }
            else wasVisible = true;
            if (refresh && !busy) Reload();
        }

        internal void SuspendForFullscreen(bool value)
        {
            if (value == suspended) return;
            suspended = value;
            if (value) { wasVisible = Visible; Hide(); }
            else if (wasVisible) Show();
        }

        private async void Reload()
        {
            SetBusy(true);
            Status("正在读取主题…");
            try { await ReadChoices(); if (!IsDisposed) Status(""); }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (!IsDisposed) Status("主题读取失败。 " + error.Message, true); }
            finally { if (!IsDisposed) SetBusy(false); }
        }

        private async Task ReadChoices()
        {
            string current = activeFolder(), classic = preferredClassic();
            CancellationToken token = cancellation.Token;
            Task<List<ThemeChoice>> pending = Task.Run(() => library.Read(classic, current, token));
            work = pending;
            List<ThemeChoice> loaded = await pending;
            if (IsDisposed)
            {
                foreach (ThemeChoice item in loaded) item.Dispose();
                return;
            }
            ClearChoices();
            choices.AddRange(loaded);
            PaintChoices();
        }

        private int Scaled(int pixels)
        {
            return (int)Math.Round(CurrentAutoScaleDimensions.Width * pixels / 96f);
        }

        private int LayoutColumns()
        {
            return listViewport.Width < Scaled(580) ? 1 : 2;
        }

        private void PaintChoices()
        {
            int columns = LayoutColumns();
            list.SuspendLayout();
            list.ColumnCount = columns;
            list.ColumnStyles.Clear();
            for (int column = 0; column < columns; column++)
                list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
            list.RowStyles.Clear();
            list.RowCount = (choices.Count + columns - 1) / columns;
            if (choices.Count == 0)
            {
                Label empty = Ui.Label("还没有可用的主题，可以导入主题或下载经典素材。", Ui.Body, Ui.Muted);
                empty.Margin = new Padding(Scaled(8), Scaled(15), Scaled(8), Scaled(15));
                list.Controls.Add(empty, 0, 0);
                list.SetColumnSpan(empty, columns);
            }
            for (int i = 0; i < choices.Count; i++)
            {
                int index = i;
                ThemeChoice choice = choices[index];
                bool current = ThemeLibrary.SameFolder(choice.Folder, activeFolder());
                Panel card = Ui.Card();
                card.AccessibleName = choice.Name + (current ? "，正在使用" : "");
                card.Dock = DockStyle.Fill;
                card.Margin = new Padding(0, 0, Scaled(12), Scaled(12));
                card.Padding = new Padding(Scaled(12));
                card.MinimumSize = new Size(0, Scaled(140));
                card.Paint += delegate(object sender, PaintEventArgs e)
                {
                    using (var pen = new Pen(current ? Ui.Accent : Ui.Border))
                        e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
                };
                var layout = Bar();
                layout.ColumnStyles[0].SizeType = SizeType.Absolute;
                layout.ColumnStyles[0].Width = Scaled(112);
                layout.ColumnStyles[1].SizeType = SizeType.Percent;
                layout.ColumnStyles[1].Width = 100;
                var picture = new PictureBox
                {
                    Image = choice.Preview,
                    BackColor = current ? Ui.Soft : Ui.Background,
                    AccessibleName = choice.Preview == null ? "无预览" : choice.Name + "预览",
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 0, Scaled(14), 0),
                    Padding = new Padding(Scaled(10)),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    TabStop = false
                };
                var text = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
                text.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                text.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                text.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Label name = Ui.Label(choice.Name, Ui.Heading);
                Label description = Ui.Label(choice.Details, Ui.Small, Ui.Muted);
                foreach (Label label in new[] { name, description })
                {
                    label.AutoSize = false;
                    label.AutoEllipsis = true;
                    label.Dock = DockStyle.Fill;
                    label.Margin = new Padding(0, Scaled(3), 0, Scaled(3));
                }
                name.Height = Scaled(24);
                description.TextAlign = ContentAlignment.TopLeft;
                text.Controls.Add(name, 0, 0);
                text.Controls.Add(description, 0, 1);

                if (current)
                {
                    Label selected = Ui.Label("正在使用", Ui.Small, Ui.Accent);
                    selected.Margin = new Padding(0, Scaled(4), 0, Scaled(8));
                    text.Controls.Add(selected, 0, 2);
                }
                else
                {
                    Button use = Ui.Button(choice.Error == null ? "使用" : "查看原因");
                    use.AccessibleName = choice.Error == null ? "使用" + choice.Name : "查看" + choice.Name + "无法读取的原因";
                    use.Enabled = !busy;
                    use.Margin = Padding.Empty;
                    use.MinimumSize = new Size(0, Scaled(36));
                    use.Padding = new Padding(Scaled(12), 0, Scaled(12), 0);
                    use.Click += delegate { Use(choice); };
                    actions.Add(use);
                    text.Controls.Add(use, 0, 2);
                }
                layout.Controls.Add(picture, 0, 0);
                layout.Controls.Add(text, 1, 0);
                card.Controls.Add(layout);
                list.Controls.Add(card, index % columns, index / columns);
            }
            list.ResumeLayout();
        }

        private void ClearCards()
        {
            while (list.Controls.Count > 0) list.Controls[0].Dispose();
            actions.Clear();
        }

        private void ClearChoices()
        {
            ClearCards();
            foreach (ThemeChoice item in choices) item.Dispose();
            choices.Clear();
        }

        private void Use(ThemeChoice choice)
        {
            if (choice.Error != null) { Status(choice.Error, true); return; }
            try
            {
                apply(choice.Folder);
                int scrollTop = -listViewport.AutoScrollPosition.Y;
                ClearCards();
                PaintChoices();
                listViewport.AutoScrollPosition = new Point(0, scrollTop);
                Status("已切换到" + choice.Name);
                import.Focus();
            }
            catch (Exception error) { Status("无法切换主题。 " + error.Message, true); }
        }

        private async void Import(object sender, EventArgs e)
        {
            string file;
            using (var picker = new OpenFileDialog
            {
                CheckFileExists = true,
                Title = "选择奶蛙主题或经典素材",
                Filter = "奶蛙素材 (*.nct;*.nwp)|*.nct;*.nwp|主题包 (*.nct)|*.nct|经典素材 (*.nwp)|*.nwp"
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                file = picker.FileName;
            }
            await Install(file);
        }

        private async Task Install(string file)
        {
            SetBusy(true);
            Status("正在校验并导入主题…");
            try
            {
                CancellationToken token = cancellation.Token;
                Task<string> pending = Task.Run(() => library.Import(file, token));
                work = pending;
                string folder = await pending;
                if (IsDisposed) return;
                apply(folder);
                await ReadChoices();
                if (!IsDisposed) Status("主题已导入并切换，可随时在这里重新选择。");
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (!IsDisposed) Status("无法导入主题。 " + error.Message, true); }
            finally { if (!IsDisposed) SetBusy(false); }
        }

        private async void Download(object sender, EventArgs e)
        {
            string folder;
            using (var setup = new AssetSetupForm())
            {
                if (setup.ShowDialog(this) != DialogResult.OK) return;
                folder = setup.SelectedFolder;
            }
            if (IsDisposed) return;
            if (ThemeLibrary.HasPackage(folder, "theme.nct"))
            {
                await Install(Path.Combine(folder, "theme.nct"));
                return;
            }
            SetBusy(true);
            try
            {
                apply(folder);
                await ReadChoices();
                if (!IsDisposed) Status("已切换素材。");
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (!IsDisposed) Status("无法使用素材。 " + error.Message, true); }
            finally { if (!IsDisposed) SetBusy(false); }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            import.Enabled = download.Enabled = !value;
            foreach (Button action in actions) action.Enabled = !value;
            if (!value) work = null;
        }

        private void Status(string message, bool error = false)
        {
            status.Text = message;
            status.ForeColor = error ? Ui.Error : Ui.Muted;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                cancellation.Cancel();
                Task pending = work;
                if (pending != null && !pending.IsCompleted)
                {
                    try { pending.Wait(900); }
                    catch (AggregateException) { }
                }
                ClearChoices();
                cancellation.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

