// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal sealed class StoragePaths
    {
        public string DataDirectory = "", PocketDirectory = "", ConversionDirectory = "";
        private static readonly StoragePaths current = Load();
        internal static StoragePaths Current { get { return current; } }
        private static StoragePaths Load()
        {
            string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NaiwaCompanion");
            StoragePaths paths = new StoragePaths();
            string config = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "storage.local.json");
            // An invalid explicit location must not silently redirect a user's files to C:.
            if (File.Exists(config))
            {
                paths = new JavaScriptSerializer().Deserialize<StoragePaths>(File.ReadAllText(config));
                if (paths == null) throw new InvalidDataException("存储位置配置为空，请检查 storage.local.json。");
            }
            paths.DataDirectory = Resolve(paths.DataDirectory, fallback);
            paths.PocketDirectory = Resolve(paths.PocketDirectory, Path.Combine(paths.DataDirectory, "文件口袋"));
            paths.ConversionDirectory = Resolve(paths.ConversionDirectory, Path.Combine(paths.DataDirectory, "转换结果"));
            return paths;
        }
        private static string Resolve(string configured, string fallback)
        { return Path.GetFullPath(String.IsNullOrWhiteSpace(configured) ? fallback : Path.IsPathRooted(configured) ? configured : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, configured)); }
    }

    internal sealed class PocketReceipt
    {
        internal readonly List<string> Saved = new List<string>(), Errors = new List<string>();
        internal int AlreadyHere;
        internal bool Cancelled;
        internal string Message { get { return "已暂存 " + Saved.Count + " 项" + (AlreadyHere > 0 ? "，" + AlreadyHere + " 项已在口袋里" : "") + (Errors.Count > 0 ? "，" + Errors.Count + " 项未保存" : "") + (Cancelled ? "；已取消剩余项目" : "") + "。原文件保留。"; } }
    }
    internal sealed class PocketPin
    {
        public string Name;
        public long CreatedUtcTicks;
        public bool IsFolder;
    }

    internal sealed class PocketPinDocument
    {
        public int Version = 1;
        public List<PocketPin> Items = new List<PocketPin>();
    }

    internal sealed class PocketStore
    {
        internal const string PendingPrefix = ".naiwa-pending-";
        internal readonly string Root;
        private readonly LocalData<PocketPinDocument> pinData;
        private readonly Dictionary<string, PocketPin> pins = new Dictionary<string, PocketPin>(StringComparer.OrdinalIgnoreCase);

        internal PocketStore(string root, string dataDirectory = null)
        {
            Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = dataDirectory == null ? null : Path.Combine(dataDirectory, "pocket-pins-" + RootKey(Root) + ".json");
            pinData = new LocalData<PocketPinDocument>(path, ValidPins);
            foreach (PocketPin pin in pinData.Value.Items) pins.Add(pin.Name, pin);
        }

        internal bool CanPin { get { return !pinData.ReadOnly; } }
        internal string PinNotice { get { return pinData.Notice; } }

        private static string RootKey(string root)
        {
            // An absolute, case-insensitive directory identity keeps distinct configured pockets separate.
            string canonical = root.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).ToUpperInvariant();
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical))).Replace("-", "").ToLowerInvariant();
        }

        private static bool ValidPins(PocketPinDocument value)
        {
            if (value.Version != 1 || value.Items == null) return false;
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PocketPin pin in value.Items)
            {
                if (pin == null || String.IsNullOrEmpty(pin.Name) || pin.Name == "." || pin.Name == ".."
                    || pin.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                    || pin.Name.StartsWith(PendingPrefix, StringComparison.OrdinalIgnoreCase)
                    || pin.CreatedUtcTicks < DateTime.MinValue.Ticks || pin.CreatedUtcTicks > DateTime.MaxValue.Ticks
                    || !names.Add(pin.Name)) return false;
            }
            return true;
        }

        internal bool IsPinned(FileSystemInfo item)
        {
            PocketPin pin;
            return pins.TryGetValue(item.Name, out pin)
                && pin.IsFolder == (item is DirectoryInfo) && pin.CreatedUtcTicks == item.CreationTimeUtc.Ticks;
        }

        internal static bool SameItem(FileSystemInfo first, FileSystemInfo second)
        {
            return first != null && second != null
                && String.Equals(first.FullName, second.FullName, StringComparison.OrdinalIgnoreCase)
                && (first is DirectoryInfo) == (second is DirectoryInfo)
                && first.CreationTimeUtc == second.CreationTimeUtc;
        }

        internal bool SetPinned(FileSystemInfo item, bool pin, out string error)
        {
            error = "";
            if (pinData.ReadOnly)
            {
                error = pinData.Notice;
                return false;
            }

            try
            {
                string parent = Path.GetDirectoryName(item.FullName);
                FileSystemInfo current = item is DirectoryInfo
                    ? (FileSystemInfo)new DirectoryInfo(item.FullName)
                    : new FileInfo(item.FullName);
                if (parent == null || !String.Equals(parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, Root, StringComparison.OrdinalIgnoreCase)
                    || item.Name.StartsWith(PendingPrefix, StringComparison.OrdinalIgnoreCase)
                    || !current.Exists || !SameItem(current, item))
                {
                    error = "该项目已移走或已被替换，请刷新后重新选择。";
                    return false;
                }

                if (IsPinned(current) == pin) return true;
                PocketPinDocument next = pinData.Copy();
                next.Items.RemoveAll(old => String.Equals(old.Name, current.Name, StringComparison.OrdinalIgnoreCase));
                PocketPin updated = null;
                if (pin)
                {
                    updated = new PocketPin { Name = current.Name, IsFolder = current is DirectoryInfo, CreatedUtcTicks = current.CreationTimeUtc.Ticks };
                    next.Items.Add(updated);
                }

                if (!pinData.Save(next))
                {
                    error = pinData.Error;
                    return false;
                }

                if (pin) pins[current.Name] = updated;
                else pins.Remove(current.Name);
                return true;
            }
            catch (Exception e)
            {
                error = "未能更新置顶：" + e.Message;
                return false;
            }
        }

        internal static bool Inside(string path, string directory)
        { string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar), root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar); return full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
        internal FileSystemInfo[] Items()
        {
            if (!Directory.Exists(Root)) return new FileSystemInfo[0];
            List<FileSystemInfo> items = new List<FileSystemInfo>();
            foreach (FileSystemInfo item in new DirectoryInfo(Root).GetFileSystemInfos()) if (!item.Name.StartsWith(PendingPrefix, StringComparison.OrdinalIgnoreCase)) items.Add(item);
            items.Sort(delegate(FileSystemInfo a, FileSystemInfo b)
            {
                int pin = IsPinned(b).CompareTo(IsPinned(a));
                if (pin != 0) return pin;
                int modified = b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                return modified != 0 ? modified : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            return items.ToArray();
        }
        internal PocketReceipt Stash(string[] sources, CancellationToken cancellation, Action<string> progress)
        {
            PocketReceipt receipt = new PocketReceipt();
            foreach (string selected in sources)
            {
                string stage = null;
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    string source = Path.GetFullPath(selected);
                    if (source.Equals(Path.GetPathRoot(source), StringComparison.OrdinalIgnoreCase)) throw new IOException("请拖入普通文件或文件夹，暂不接收整个磁盘。");
                    source = source.TrimEnd(Path.DirectorySeparatorChar);
                    if (!File.Exists(source) && !Directory.Exists(source)) throw new FileNotFoundException("文件不存在，可能已被移动。");
                    if (Inside(source, Root)) { receipt.AlreadyHere++; continue; }
                    if (Directory.Exists(source) && Inside(Root, source)) throw new IOException("不能把口袋所在的上级目录再次放入口袋。");
                    FileAttributes attributes = File.GetAttributes(source);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("暂不复制链接或联接目录，请选择实际文件。");
                    bool directory = (attributes & FileAttributes.Directory) != 0;
                    List<string> files = new List<string>(), directories = new List<string>();
                    if (directory) Plan(source, files, directories, cancellation); else files.Add(source);
                    Directory.CreateDirectory(Root);
                    stage = Path.Combine(Root, PendingPrefix + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
                    string name = Path.GetFileName(source), payload = Path.Combine(stage, name);
                    if (name.StartsWith(PendingPrefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("此名称保留用于暂存过程，请先重命名。");
                    if (directory)
                    {
                        Directory.CreateDirectory(payload);
                        foreach (string child in directories) Directory.CreateDirectory(Path.Combine(payload, child.Substring(source.Length + 1)));
                    }
                    foreach (string file in files)
                    {
                        cancellation.ThrowIfCancellationRequested(); progress("正在复制并校验：" + Path.GetFileName(file));
                        CopyVerified(file, directory ? Path.Combine(payload, file.Substring(source.Length + 1)) : payload, cancellation);
                    }
                    if (directory)
                    {
                        List<string> currentFiles = new List<string>(), currentDirectories = new List<string>(); Plan(source, currentFiles, currentDirectories, cancellation);
                        if (currentFiles.Count != files.Count || currentDirectories.Count != directories.Count || !new HashSet<string>(files, StringComparer.OrdinalIgnoreCase).SetEquals(currentFiles) || !new HashSet<string>(directories, StringComparer.OrdinalIgnoreCase).SetEquals(currentDirectories)) throw new IOException("复制过程中目录内容发生变化，请完成整理后重新拖入。");
                    }
                    cancellation.ThrowIfCancellationRequested();
                    // The final move publishes a complete item and never overwrites a name.
                    string destination = Unique(name, directory);
                    if (directory) Directory.Move(payload, destination); else File.Move(payload, destination);
                    receipt.Saved.Add(destination);
                }
                catch (OperationCanceledException) { receipt.Cancelled = true; break; }
                catch (Exception e) { receipt.Errors.Add(Path.GetFileName(selected) + "：" + e.Message); }
                finally { if (stage != null) try { Directory.Delete(stage, true); } catch { } }
            }
            return receipt;
        }
        private static void Plan(string root, List<string> files, List<string> directories, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("目录中有链接，未复制此项目。");
            foreach (FileSystemInfo child in new DirectoryInfo(root).GetFileSystemInfos())
            {
                cancellation.ThrowIfCancellationRequested();
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("目录中有链接「" + child.Name + "」，未复制此项目。");
                if ((child.Attributes & FileAttributes.Directory) != 0) { directories.Add(child.FullName); Plan(child.FullName, files, directories, cancellation); }
                else files.Add(child.FullName);
            }
        }
        private static void CopyVerified(string source, string destination, CancellationToken cancellation)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("文件已变成链接，请重新选择。");
            using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 original = SHA256.Create())
            {
                using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[1024 * 1024]; int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                    { cancellation.ThrowIfCancellationRequested(); output.Write(buffer, 0, count); original.TransformBlock(buffer, 0, count, buffer, 0); }
                    original.TransformFinalBlock(new byte[0], 0, 0); output.Flush(true);
                }
                cancellation.ThrowIfCancellationRequested();
                using (SHA256 copied = SHA256.Create()) using (FileStream output = File.OpenRead(destination))
                {
                    byte[] buffer = new byte[1024 * 1024]; int count;
                    while ((count = output.Read(buffer, 0, buffer.Length)) > 0) { cancellation.ThrowIfCancellationRequested(); copied.TransformBlock(buffer, 0, count, buffer, 0); }
                    copied.TransformFinalBlock(new byte[0], 0, 0);
                    if (input.Length != output.Length || !Convert.ToBase64String(original.Hash).Equals(Convert.ToBase64String(copied.Hash))) throw new IOException("复制校验未通过，请重新拖入。");
                }
            }
            File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(source));
        }
        private string Unique(string name, bool directory)
        {
            string stem = directory ? name : Path.GetFileNameWithoutExtension(name), extension = directory ? "" : Path.GetExtension(name), candidate = Path.Combine(Root, name);
            for (int n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++) candidate = Path.Combine(Root, stem + " (" + n + ")" + extension);
            return candidate;
        }
        internal void OpenFolder() { Directory.CreateDirectory(Root); Process.Start("explorer.exe", Conversion.Quote(Root.TrimEnd(Path.DirectorySeparatorChar))); }
        internal static void Reveal(string path) { Process.Start("explorer.exe", "/select," + Conversion.Quote(path)); }
    }

    internal sealed class DropChoiceForm : UtilityForm
    {
        internal DropChoiceForm(string[] paths, Action<string[]> stash, Action<string[]> convert, Action browse)
            : base("奶蛙 · 处理拖入的文件", 596, 348)
        {
            Ui.Setup(this, false);
            int listHeight = Math.Max(2, Math.Min(paths.Length, 5)) * 23 + 18;
            int hintAt = 68 + listHeight + 14;
            int actionsAt = hintAt + 68;
            ClientSize = new Size(U(596), U(actionsAt + 62));
            LabelAt("收到 " + paths.Length + " 项", 24, 18, 548, 36).Font = Ui.Title;
            Panel card = Ui.Card();
            card.SetBounds(U(24), U(68), U(548), U(listHeight));
            Controls.Add(card);

            ListBox incoming = new ListBox
            {
                IntegralHeight = false,
                HorizontalScrollbar = true,
                SelectionMode = SelectionMode.None,
                BorderStyle = BorderStyle.None,
                BackColor = Ui.Surface,
                ForeColor = Ui.Text,
                AccessibleName = "拖入的文件"
            };
            incoming.SetBounds(U(10), U(9), U(528), U(listHeight - 18));
            card.Controls.Add(incoming);
            List<string> supported = new List<string>();
            foreach (string path in paths)
            {
                string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                incoming.Items.Add(String.IsNullOrEmpty(name) ? path : name);
                if (File.Exists(path) && Conversion.Targets(path).Count > 0) supported.Add(path);
            }

            string note = "暂存会将项目复制到文件口袋，原件留在原处。";
            if (supported.Count == 0) note += Environment.NewLine + "这批项目没有可转换的文件。";
            else if (supported.Count < paths.Length)
                note += Environment.NewLine + "其中 " + supported.Count + " 项可转换格式。";
            Label hint = LabelAt(note, 24, hintAt, 548, 54);
            hint.ForeColor = Ui.Muted;

            AddAction("暂存到文件口袋", 24, actionsAt, 158, true, delegate { Hide(); stash(paths); });
            Button convertButton = AddAction("转换格式…", 192, actionsAt, 126, false, delegate { Hide(); convert(supported.ToArray()); });
            convertButton.Enabled = supported.Count > 0;
            AddAction("查看口袋", 328, actionsAt, 112, false, delegate { Hide(); browse(); });
            CancelButton = AddAction("取消", 484, actionsAt, 88, false, delegate { Hide(); });
        }

        private Button AddAction(string text, int x, int y, int width, bool primary, EventHandler click)
        {
            Button button = Ui.Button(text, primary);
            button.AutoSize = false;
            button.SetBounds(U(x), U(y), U(width), U(38));
            button.Click += click;
            Controls.Add(button);
            return button;
        }
    }

    internal sealed class PocketForm : UtilityForm
    {
        private readonly PocketStore store;
        private readonly ListView files = new ListView();
        private readonly TextBox search = new TextBox();
        private readonly Panel empty;
        private readonly Label status, count, description, emptyTitle, emptyHelp;
        private readonly Button add, convert, locate, cancel, details, clearSearch, pin;
        private readonly ToolTip tips = new ToolTip();
        private CancellationTokenSource cancellation;
        private Task<PocketReceipt> copyTask;
        private IList<string> failures;
        private FileSystemInfo[] entries = new FileSystemInfo[0];
        private bool refreshing, readFailed;
        internal event EventHandler Finished;
        internal string CompletionMessage;
        private readonly Action<string[]> conversion;
        internal bool Busy { get { return copyTask != null; } }

        internal PocketForm(PocketStore pocket, Action<string[]> onConvert) : base("奶蛙 · 文件口袋", 744, 508)
        {
            store = pocket;
            conversion = onConvert;
            Ui.Setup(this, false);
            LabelAt("文件口袋", 24, 18, 696, 36).Font = Ui.Title;
            description = LabelAt("", 24, 58, 696, 25);
            description.ForeColor = Ui.Muted;

            add = AddAction("添加文件…", 24, 101, 116, true, delegate { ChooseFiles(); });
            AddAction("打开文件夹", 150, 101, 116, false, delegate { TryAction(store.OpenFolder); });
            AddAction("刷新", 276, 101, 76, false, delegate { RefreshFiles(); });
            Label searchLabel = LabelAt("搜索文件名", 378, 78, 240, 20);
            searchLabel.Font = Ui.Small;
            searchLabel.ForeColor = Ui.Muted;
            Panel searchFrame = Ui.Card();
            searchFrame.SetBounds(U(376), U(101), U(266), U(38));
            searchFrame.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen edge = new Pen(search.Focused ? Ui.Accent : Ui.Border))
                    e.Graphics.DrawRectangle(edge, 0, 0, searchFrame.Width - 1, searchFrame.Height - 1);
            };
            searchFrame.Click += delegate { search.Focus(); };
            search.AccessibleName = "搜索文件名";
            search.BorderStyle = BorderStyle.None;
            search.BackColor = Ui.Surface;
            search.ForeColor = Ui.Text;
            search.SetBounds(U(10), U(10), U(246), U(24));
            search.GotFocus += delegate { searchFrame.Invalidate(); };
            search.LostFocus += delegate { searchFrame.Invalidate(); };
            search.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Escape || search.TextLength == 0) return;
                e.SuppressKeyPress = true;
                search.Clear();
            };
            searchFrame.Controls.Add(search);
            Controls.Add(searchFrame);
            clearSearch = AddAction("清空", 652, 101, 68, false, delegate { search.Clear(); search.Focus(); });
            count = LabelAt("", 512, 398, 208, 21);
            count.Font = Ui.Small;
            count.TextAlign = ContentAlignment.MiddleRight;
            count.ForeColor = Ui.Muted;

            Ui.StyleList(files);
            files.SetBounds(U(24), U(151), U(696), U(240));
            files.View = View.Details;
            files.FullRowSelect = true;
            files.HideSelection = false;
            files.ShowItemToolTips = true;
            files.AccessibleName = "口袋文件列表";
            files.Columns.Add("名称", U(274));
            files.Columns.Add("类型", U(84));
            files.Columns.Add("大小", U(94));
            files.Columns.Add("修改时间", U(156));
            files.Columns.Add("状态", U(64));
            Controls.Add(files);
            files.DoubleClick += delegate { RevealSelected(); };
            files.SelectedIndexChanged += delegate { if (!refreshing) UpdateActions(); };

            empty = Ui.Card();
            empty.SetBounds(U(24), U(151), U(696), U(240));
            emptyTitle = CenteredLabel("", Ui.Heading, Ui.Text, 77);
            emptyHelp = CenteredLabel("", Ui.Body, Ui.Muted, 111);
            empty.Controls.Add(emptyTitle);
            empty.Controls.Add(emptyHelp);
            Controls.Add(empty);
            empty.BringToFront();

            Label location = LabelAt(store.Root, 24, 398, 468, 20);
            location.Font = Ui.Small;
            location.ForeColor = Ui.Muted;
            location.AutoEllipsis = true;
            location.AccessibleName = "文件口袋位置";
            tips.SetToolTip(location, store.Root);

            locate = AddAction("定位所选项目", 24, 429, 124, false, delegate { RevealSelected(); });
            convert = AddAction("转换所选文件…", 158, 429, 140, false, delegate { ConvertSelected(); });
            pin = AddAction("置顶", 308, 429, 108, false, delegate { TogglePin(); });
            pin.AccessibleName = "管理所选项目的置顶";
            cancel = AddAction("取消暂存", 608, 429, 112, false, delegate
            {
                if (cancellation == null) return;
                cancellation.Cancel();
                cancel.Enabled = false;
                SetStatus("正在取消暂存…", false);
            });
            details = AddAction("查看失败详情", 580, 429, 140, false, delegate
            {
                MessageBox.Show(this, String.Join(Environment.NewLine, failures), "未能暂存的项目", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
            status = LabelAt("", 24, 474, 696, 26);
            status.AutoEllipsis = true;
            if (store.PinNotice.Length > 0) SetStatus(store.PinNotice, !store.CanPin);

            EnableDrop(this);
            EnableDrop(files);
            EnableDrop(empty);
            EnableDrop(emptyTitle);
            EnableDrop(emptyHelp);
            search.TextChanged += delegate { RebuildList(false); };
            Activated += delegate { RefreshFiles(); };
            RefreshFiles();
        }

        private Label CenteredLabel(string text, Font font, Color color, int y)
        {
            Label label = new Label { Text = text, Font = font, ForeColor = color, TextAlign = ContentAlignment.MiddleCenter };
            label.SetBounds(0, U(y), empty.Width, U(26));
            return label;
        }

        private Button AddAction(string text, int x, int y, int width, bool primary, EventHandler click)
        {
            Button button = Ui.Button(text, primary);
            button.AutoSize = false;
            button.SetBounds(U(x), U(y), U(width), U(38));
            button.Click += click;
            Controls.Add(button);
            return button;
        }

        private void EnableDrop(Control target)
        {
            target.AllowDrop = true;
            target.DragEnter += delegate(object sender, DragEventArgs e)
            {
                if (!Busy && e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffect & DragDropEffects.Copy) != 0)
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            target.DragDrop += delegate(object sender, DragEventArgs e)
            {
                if (!Busy && (e.AllowedEffect & DragDropEffects.Copy) != 0 && e.Data.GetDataPresent(DataFormats.FileDrop))
                    StashFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
        }

        private void ChooseFiles()
        {
            using (OpenFileDialog dialog = new OpenFileDialog { Multiselect = true, Title = "添加到文件口袋" })
                if (dialog.ShowDialog(this) == DialogResult.OK) StashFiles(dialog.FileNames);
        }

        internal void RefreshFiles() { RebuildList(true); }

        private void RebuildList(bool rescan)
        {
            string query = search.Text.Trim();
            Dictionary<string, FileSystemInfo> selected = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (ListViewItem row in files.SelectedItems)
            {
                FileSystemInfo item = (FileSystemInfo)row.Tag;
                selected.Add(item.FullName, item);
            }
            ListViewItem previousFocus = files.FocusedItem;
            FileSystemInfo focused = previousFocus == null ? null : (FileSystemInfo)previousFocus.Tag;
            refreshing = true;
            files.BeginUpdate();
            try
            {
                if (rescan)
                {
                    entries = store.Items();
                    if (readFailed && !Busy) SetStatus(store.PinNotice, !store.CanPin);
                    readFailed = false;
                }
                files.Items.Clear();
                foreach (FileSystemInfo item in entries)
                {
                    if (item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    ListViewItem row = CreateRow(item);
                    files.Items.Add(row);
                    FileSystemInfo previous;
                    row.Selected = selected.TryGetValue(item.FullName, out previous) && PocketStore.SameItem(previous, item);
                    if (PocketStore.SameItem(focused, item)) row.Focused = true;
                }
            }
            catch (Exception e)
            {
                files.Items.Clear();
                entries = new FileSystemInfo[0];
                readFailed = true;
                if (!Busy) SetStatus("无法读取文件口袋：" + e.Message, true);
            }
            finally
            {
                files.EndUpdate();
                refreshing = false;
                bool isEmpty = entries.Length == 0;
                bool showEmpty = !readFailed && files.Items.Count == 0;
                emptyTitle.Text = isEmpty ? "口袋还是空的" : "没有匹配的项目";
                emptyHelp.Text = isEmpty ? "拖入文件或文件夹，或从上方添加。" : "换个关键词，或清空搜索查看全部。";
                files.Visible = !showEmpty;
                empty.Visible = showEmpty;
                description.Text = isEmpty && !readFailed ? "暂存会复制文件，原件留在原处。" : "双击项目可在资源管理器中定位。";
                UpdateActions();
            }
        }

        private ListViewItem CreateRow(FileSystemInfo item)
        {
            FileInfo file = item as FileInfo;
            string type = file == null ? "文件夹" : item.Extension.TrimStart('.').ToUpperInvariant();
            bool pinned = store.IsPinned(item);
            ListViewItem row = new ListViewItem(new string[]
            {
                item.Name, String.IsNullOrEmpty(type) ? "文件" : type,
                file == null ? "—" : SizeLabel(file.Length), item.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                pinned ? "已置顶" : ""
            });
            row.Tag = item;
            row.ToolTipText = item.FullName;
            if (pinned)
            {
                row.UseItemStyleForSubItems = false;
                row.SubItems[4].ForeColor = Ui.Accent;
            }
            return row;
        }

        private static string SizeLabel(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1048576.0).ToString("0.#") + " MB";
            return (bytes / 1073741824.0).ToString("0.#") + " GB";
        }

        private List<string> ConvertibleSelection()
        {
            List<string> selected = new List<string>();
            foreach (ListViewItem row in files.SelectedItems)
            {
                FileInfo file = row.Tag as FileInfo;
                if (file != null && Conversion.Targets(file.FullName).Count > 0) selected.Add(file.FullName);
            }
            return selected;
        }

        private void UpdateActions()
        {
            int selected = files.SelectedItems.Count;
            int convertible = ConvertibleSelection().Count;
            int visible = files.Items.Count;
            if (selected > 0)
                count.Text = "已选 " + selected + " 项" + (convertible < selected ? " · 可转换 " + convertible + " 项" : "");
            else if (visible == entries.Length)
                count.Text = visible == 0 ? "" : visible + " 项";
            else
                count.Text = visible + " / " + entries.Length + " 项";
            clearSearch.Enabled = search.TextLength != 0;
            add.Enabled = !Busy;
            locate.Enabled = selected > 0;
            convert.Enabled = !Busy && convertible > 0;
            pin.Enabled = !Busy && selected == 1 && store.CanPin;
            bool isPinned = selected == 1 && store.IsPinned((FileSystemInfo)files.SelectedItems[0].Tag);
            pin.Text = isPinned ? "取消置顶" : "置顶";
            cancel.Visible = Busy;
            cancel.Enabled = Busy && !cancellation.IsCancellationRequested;
            details.Visible = !Busy && failures != null && failures.Count != 0;
        }

        private void TogglePin()
        {
            if (Busy || files.SelectedItems.Count != 1 || !store.CanPin) return;
            FileSystemInfo item = (FileSystemInfo)files.SelectedItems[0].Tag;
            bool pinned = !store.IsPinned(item);
            string error;
            bool saved = store.SetPinned(item, pinned, out error);
            RefreshFiles();
            if (!saved) SetStatus(error, true);
            else if (!readFailed) SetStatus(pinned ? "已置顶「" + item.Name + "」。" : "已取消置顶「" + item.Name + "」。", false);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                search.Focus();
                search.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal async void StashFiles(string[] paths)
        {
            if (Busy || paths == null || paths.Length == 0) return;
            CancellationTokenSource job = new CancellationTokenSource();
            cancellation = job;
            failures = null;
            SetStatus("正在暂存 " + paths.Length + " 项…", false);
            try
            {
                Stopwatch feedback = Stopwatch.StartNew();
                copyTask = Task.Run(delegate
                {
                    return store.Stash(paths, job.Token, delegate(string message)
                    {
                        if (feedback.ElapsedMilliseconds < 120 || IsDisposed || !IsHandleCreated) return;
                        feedback.Restart();
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (!IsDisposed && cancellation == job && !job.IsCancellationRequested) SetStatus(message, false);
                            });
                        }
                        catch (InvalidOperationException) { }
                    });
                });
                UpdateActions();
                PocketReceipt receipt = await copyTask;
                if (IsDisposed) return;
                failures = receipt.Errors;
                CompletionMessage = receipt.Message;
                SetStatus(receipt.Message, failures.Count > 0);
                if (Finished != null) Finished(this, EventArgs.Empty);
            }
            catch (Exception e)
            {
                if (!IsDisposed) SetStatus("暂存未完成：" + e.Message, true);
            }
            finally
            {
                copyTask = null;
                cancellation = null;
                job.Dispose();
                if (!IsDisposed) RefreshFiles();
            }
        }

        private void SetStatus(string message, bool error)
        {
            status.Text = message;
            status.ForeColor = error ? Ui.Error : Ui.Muted;
            tips.SetToolTip(status, message);
        }

        private void RevealSelected()
        {
            if (files.SelectedItems.Count == 0) return;
            string path = ((FileSystemInfo)files.SelectedItems[0].Tag).FullName;
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                RefreshFiles();
                SetStatus("这个项目已移走，文件口袋已刷新。", true);
                return;
            }
            TryAction(delegate { PocketStore.Reveal(path); });
        }

        private void ConvertSelected()
        {
            List<string> selected = ConvertibleSelection();
            int missing = selected.RemoveAll(delegate(string path) { return !File.Exists(path); });
            if (missing > 0)
            {
                RefreshFiles();
                SetStatus(missing + " 项已被移走，未加入转换。", true);
            }
            if (selected.Count > 0) conversion(selected.ToArray());
        }

        private void TryAction(Action action)
        {
            try { action(); }
            catch (Exception e) { SetStatus(e.Message, true); }
        }

        internal void CancelAndWait()
        {
            if (cancellation != null) cancellation.Cancel();
            if (copyTask != null) try { copyTask.Wait(5000); } catch (AggregateException) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
