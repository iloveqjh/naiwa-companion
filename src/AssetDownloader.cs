// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal static class AssetDownloader
    {
        private static readonly string[] names = { "素材.nwp", "原版笑声.wav" };
        private static readonly string[] hashes = { "A9C7795974D860DA0C82B45237456698640EE8D4252B5DB37503383D23FA46AE", "E808F6F932ABFB81E7104EB1C586FE6C828BDA5DB4EF62E52E0638A64A01FDFA" };
        private const string prefix = "https://raw.githubusercontent.com/yugh6/Naiwa/553afb87508d3b05cda3af935616ed00e94dd3e4/";
        private static string Hash(string path)
        { using (SHA256 sha = SHA256.Create()) using (FileStream file = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""); }
        internal static async Task Download(string directory, Action<string, int> progress, CancellationToken token)
        {
            Directory.CreateDirectory(directory); ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            for (int i = 0; i < names.Length; i++)
            {
                token.ThrowIfCancellationRequested(); string file = Path.Combine(directory, names[i]);
                if (File.Exists(file) && Hash(file) == hashes[i]) { progress(names[i] + " 已校验", 100); continue; }
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".download";
                string name = names[i];
                try
                {
                    using (WebClient client = new WebClient())
                    {
                        client.DownloadProgressChanged += delegate(object sender, DownloadProgressChangedEventArgs e) { progress(name, e.ProgressPercentage); };
                        token.ThrowIfCancellationRequested();
                        Task transfer = client.DownloadFileTaskAsync(new Uri(prefix + Uri.EscapeDataString(name)), temp);
                        using (token.Register(client.CancelAsync)) await transfer.ConfigureAwait(false);
                    }
                    token.ThrowIfCancellationRequested();
                    if (Hash(temp) != hashes[i]) throw new InvalidDataException("素材校验失败，未替换已有文件：" + name);
                    if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
                    progress(name + " 下载并校验完成", 100);
                }
                finally
                {
                    try { File.Delete(temp); }
                    catch (IOException e) { Preferences.Log(e); }
                    catch (UnauthorizedAccessException e) { Preferences.Log(e); }
                }
            }
        }
    }

    internal sealed class AssetSetupForm : Form
    {
        internal string SelectedFolder;
        private readonly ProgressBar progress = new ProgressBar();
        private readonly Label status = Ui.Label("", Ui.Small, Ui.Muted);
        private readonly Button start = Ui.Button("下载经典素材", true);
        private readonly Button choose = Ui.Button("选择已有素材");
        private readonly ToolTip tips = new ToolTip();
        private readonly float scale;
        private CancellationTokenSource cancellation;
        private bool closeRequested;
        internal AssetSetupForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Ui.Setup(this, false);
            using (Graphics graphics = CreateGraphics()) scale = graphics.DpiX / 96f;
            Text = "奶蛙 · 素材";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(U(476), U(253));
            Label title = Ui.Label("选择奶蛙素材", Ui.Title);
            Ui.Header(title, Symbol.Theme);
            title.Location = new Point(U(24), U(14));
            Panel card = Ui.Card();
            card.SetBounds(U(24), U(68), U(428), U(118));
            card.BackColor = Ui.Soft;
            Label detail = Ui.Label("经典素材来自原作者 yugh6，约 26 MB。", Ui.Body, Ui.Deep);
            detail.Location = new Point(U(14), U(15));
            status.AutoSize = false;
            status.AutoEllipsis = true;
            status.SetBounds(U(14), U(48), U(400), U(31));
            status.Text = "也可以打开电脑里已有的素材包。";
            status.AccessibleName = "素材准备状态";
            progress.SetBounds(U(14), U(86), U(400), U(9));
            progress.Visible = false;
            progress.AccessibleName = "素材下载进度";
            card.Controls.AddRange(new Control[] { detail, status, progress });
            choose.AutoSize = start.AutoSize = false;
            choose.SetBounds(U(24), U(202), U(138), U(36));
            start.SetBounds(U(314), U(202), U(138), U(36));
            choose.Click += ChooseLocal;
            start.Click += BeginDownload;
            Controls.AddRange(new Control[] { title, card, choose, start });
            Ui.FitDialogToWorkingArea(this);
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (cancellation == null || DialogResult == DialogResult.OK) return;
                e.Cancel = true;
                if (closeRequested) return;
                closeRequested = true;
                ShowStatus("正在取消…", false);
                cancellation.Cancel();
            };
        }
        private int U(int pixels) { return (int)Math.Round(pixels * scale); }
        private async void ChooseLocal(object sender, EventArgs e)
        {
            using (OpenFileDialog file = new OpenFileDialog
            {
                Title = "选择经典素材或主题包",
                Filter = "奶蛙素材 (*.nwp; *.nct)|*.nwp;*.nct"
            })
            {
                if (file.ShowDialog(this) != DialogResult.OK) return;
                string path = file.FileName;
                await Prepare("正在读取素材…", "无法打开这份素材", token => Task.Run(() =>
                {
                    ThemeLibrary library = new ThemeLibrary(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(Preferences.DirectoryPath, "themes"));
                    return library.Import(path, token);
                }, token));
            }
        }
        private void ShowStatus(string message, bool error)
        {
            status.ForeColor = error ? Ui.Error : Ui.Muted;
            status.Text = message;
            tips.SetToolTip(status, error ? message : "");
        }
        private async void BeginDownload(object sender, EventArgs e)
        {
            await Prepare("正在连接素材下载源…", "下载失败", async token =>
            {
                progress.Visible = true;
                progress.Value = 0;
                string target = Path.Combine(Preferences.DirectoryPath, "assets");
                IProgress<Tuple<string, int>> updates = new Progress<Tuple<string, int>>(value =>
                {
                    if (IsDisposed || cancellation == null || cancellation.Token != token || token.IsCancellationRequested) return;
                    ShowStatus(value.Item1 + " · " + value.Item2 + "%", false);
                    progress.Value = Math.Max(0, Math.Min(100, value.Item2));
                });
                await AssetDownloader.Download(target, (text, value) => updates.Report(Tuple.Create(text, value)), token);
                return target;
            });
        }
        private async Task Prepare(string pendingMessage, string failureMessage, Func<CancellationToken, Task<string>> operation)
        {
            start.Enabled = choose.Enabled = false;
            ShowStatus(pendingMessage, false);
            CancellationTokenSource pending = new CancellationTokenSource();
            cancellation = pending;
            try
            {
                string target = await operation(pending.Token);
                if (IsDisposed || pending.IsCancellationRequested) return;
                SelectedFolder = target;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception error)
            {
                if (!IsDisposed && !pending.IsCancellationRequested)
                    ShowStatus(failureMessage + "。 " + error.Message, true);
            }
            finally
            {
                cancellation = null;
                pending.Dispose();
                if (!IsDisposed)
                {
                    progress.Visible = false;
                    start.Enabled = choose.Enabled = true;
                    if (closeRequested) Close();
                }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
