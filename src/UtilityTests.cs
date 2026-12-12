// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;

namespace NaiwaCompanion
{
    internal static class UtilityTests
    {
        internal static void Run(string output, Action<bool, string> check)
        {
            string root = Path.Combine(output, "utilities-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            CheckPreferences(root, check);
            string snippetsFile = Path.Combine(root, "snippets.json"); SnippetStore snippets = new SnippetStore(snippetsFile);
            check(!snippets.Save(null, "空收藏", " ") && !File.Exists(snippetsFile), "empty snippet input cannot create a saved entry");
            string text = "第一行 & <文字> 🐸\r\n第二行保留换行和空格  ";
            check(snippets.Save(null, "常用回复", text), "snippet saves Unicode and multiple lines");
            string id = snippets.Data.Value.Items[0].Id;
            SnippetStore reopened = new SnippetStore(snippetsFile);
            check(reopened.Data.Value.Items.Count == 1 && reopened.Data.Value.Items[0].Body == text, "snippet restart preserves exact clipboard-ready content");
            check(snippets.Save(id, "改名", text + "追加") && snippets.Data.Value.Items.Count == 1 && snippets.Data.Value.Items[0].Id == id, "editing a snippet preserves its identity without duplication");
            check(snippets.Delete(id) && snippets.Undo() && snippets.Data.Value.Items[0].Body == text + "追加", "snippet deletion supports restoring the full saved body");
            using (FileStream locked = new FileStream(snippetsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                check(!snippets.Save(id, "不应保存", "失败输入") && snippets.Data.Value.Items[0].Title == "改名", "failed snippet writes preserve the prior saved entry");
            string future = Path.Combine(root, "future.json"); File.WriteAllText(future, "{\"Version\":99,\"Items\":[]}");
            check(new SnippetStore(future).Data.ReadOnly, "newer collection formats stay protected");
            string incomplete = Path.Combine(root, "incomplete.json");
            File.WriteAllText(incomplete, "{\"Version\":1}");
            check(new SnippetStore(incomplete).Data.ReadOnly && new ConversionPresetStore(incomplete).Data.ReadOnly,
                "missing Items never silently becomes an empty collection");
            var unicode = new SnippetStore(null);
            check(unicode.Save(null, "", new String('字', 29) + "🐸") && unicode.Data.Value.Items[0].Title.Length == 29,
                "automatic snippet titles never split a surrogate pair");
            check(ShortText.Limit("资料🐸示例", 3, "…") == "资料…" && ShortText.Limit("资料🐸", 4, "…") == "资料🐸",
                "short labels preserve a complete emoji at the limit and omit a split pair before the ellipsis");
            SpeechLibrary lines = new SpeechLibrary(); Queue<string> recent = new Queue<string>();
            for (int i = 0; i < 100; i++) { string line = lines.Idle(0); if (recent.Contains(line)) throw new Exception("idle speech repeats too soon"); recent.Enqueue(line); while (recent.Count > 12) recent.Dequeue(); }
            check(true, "embedded original speech avoids the last twelve idle lines across one hundred draws");
            SpeechOptions options = new SpeechOptions { QuietHours = true, QuietFrom = "23:00", QuietTo = "08:00" };
            check(options.IsQuiet(new DateTime(2026, 1, 1, 23, 30, 0), DateTime.UtcNow) && options.IsQuiet(new DateTime(2026, 1, 2, 7, 0, 0), DateTime.UtcNow) && !options.IsQuiet(new DateTime(2026, 1, 2, 12, 0, 0), DateTime.UtcNow), "quiet hours handle a period crossing midnight");
            string speechFile = Path.Combine(root, "speech.json"); LocalData<SpeechOptions> speech = new LocalData<SpeechOptions>(speechFile, SpeechOptions.Valid);
            options.MutedUntilUtc = DateTime.UtcNow.AddHours(1); speech.Save(options);
            check(new LocalData<SpeechOptions>(speechFile, SpeechOptions.Valid).Value.IsQuiet(DateTime.Now, DateTime.UtcNow), "one-hour quiet preference persists through a restart");
            foreach (Point corner in new Point[] { new Point(-1900, 10), new Point(-300, 10), new Point(-1900, 800), new Point(-300, 800) })
            {
                Rectangle area = new Rectangle(-1920, 0, 1920, 1080), pet = new Rectangle(corner, new Size(150, 200));
                Rectangle placed = SpeechBubble.Place(pet, area, new Size(226, 160)); if (!area.Contains(placed)) throw new Exception("speech escaped monitor work area");
            }
            check(true, "compact bubbles fit every corner of a negative-coordinate monitor");
            using (SpeechBubble bubble = new SpeechBubble())
            {
                bubble.Say("我刚刚思考了一下，\n决定先圆着。", false, false, 6, new Rectangle(800, 400, 180, 220), false); Application.DoEvents();
                int style = Desktop.GetWindowLong(bubble.Handle, -20);
                check((style & 0x08000000) != 0 && (style & 0x00000080) != 0, "speech uses a non-activating tool window");
                Snapshot(bubble, Path.Combine(output, "speech-small.png")); bubble.Hide();
                bubble.Say("还有3件小事：\n1. 整理桌面资料\n2. 核对明天的安排\n3. 完成奶蛙新功能", true, true, 10, new Rectangle(800, 400, 180, 220), false); Application.DoEvents();
                Snapshot(bubble, Path.Combine(output, "speech-todo.png"));
            }
            using (var setup = new AssetSetupForm()) Snapshot(setup, Path.Combine(output, "asset-setup.png"));
            using (var controller = new SpeechController(new TodoStore(null), null))
            using (var settings = new SpeechSettingsForm(controller, delegate { })) Snapshot(settings, Path.Combine(output, "speech-settings.png"));
            var samples = new ConversionPresetStore(null);
            var sample = samples.Save(null, "归档为 TIFF", PresetInput.Picture, "tiff");
            samples.Save(null, "视频转成 MP4", PresetInput.Video, "mp4");
            using (var screen = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
            using (var dialog = new ConversionPresetDialog(samples, sample.Id, PresetInput.Picture, "tiff", screen.DpiX / 96f))
                Snapshot(dialog, Path.Combine(output, "presets.png"));
            SnippetStore previewStore = new SnippetStore(null); previewStore.Save(null, "常用回复", "收到，我整理好后给你。\r\n谢谢！"); previewStore.Save(null, "提示词片段", "请用清楚、简短的中文说明。");
            using (SnippetForm panel = new SnippetForm(previewStore)) Snapshot(panel, Path.Combine(output, "snippets.png"));
            check(Conversion.Targets("a.pdf").Contains("docx") && Conversion.Targets("a.mp4").Contains("mp3") && Conversion.Targets("a.xlsx").Contains("csv") && Conversion.Targets("a.unknown").Count == 0, "format choices list actual supported source-to-target combinations");
            var raster = new ConversionJob { Format = "png" };
            const string fallback = "Syntax Error: No display font for 'Symbol'";
            check(!Conversion.ToolFailed("pdftoppm.exe", 0, fallback, raster) && raster.FontWarning &&
                Conversion.ToolFailed("pdftoppm.exe", 0, fallback, new ConversionJob { Format = "docx" }) &&
                Conversion.ToolFailed("pdftoppm.exe", 0, "Syntax Error: No display font for 'Other'", raster),
                "known fallback font warnings are surfaced on raster output without accepting other missing fonts");
            const string warning = "I/O Error: Couldn't open 'nameToUnicode' file 'path/Greek'\r\n";
            check(!Conversion.ToolFailed("pdfinfo.exe", 0, warning) && !Conversion.ToolFailed("pdftoppm.exe", 0, warning),
                "optional Poppler character map warnings do not block page counting or rasterization");
            check(Conversion.ToolFailed("pdftotext.exe", 0, warning) && Conversion.ToolFailed("pdftohtml.exe", 0, warning) &&
                Conversion.ToolFailed("pdftoppm.exe", 1, warning) && Conversion.ToolFailed("pdfinfo.exe", 0, warning + "Syntax Error: invalid PDF") &&
                Conversion.ToolFailed("pdftoppm.exe", 0, warning + "I/O Error: Couldn't open file 'input.pdf'"),
                "text extraction and actual PDF errors remain strict even alongside map warnings");
            string sourceImage = Path.Combine(root, "图片 中文 & 空格.png"), converted = Path.Combine(root, "converted");
            using (Bitmap image = new Bitmap(48, 32)) { using (Graphics g = Graphics.FromImage(image)) g.Clear(Color.Gold); image.Save(sourceImage, ImageFormat.Png); }
            string original = Conversion.Hash(sourceImage);
            ConversionReceipt result = Conversion.Convert(new ConversionRequest { Source = sourceImage, Format = "jpg", OutputDirectory = converted }, new ConverterTools(), CancellationToken.None, delegate { });
            check(result.Success && File.Exists(result.Output) && Conversion.Hash(sourceImage) == original, "native image conversion reopens the result and preserves the source hash");
            string first = result.Output;
            result = Conversion.Convert(new ConversionRequest { Source = sourceImage, Format = "jpg", OutputDirectory = converted }, new ConverterTools(), CancellationToken.None, delegate { });
            check(result.Success && result.Output != first && File.Exists(first), "converting twice creates a unique name instead of overwriting a prior result");
            string blocked = Path.Combine(converted, Path.GetFileNameWithoutExtension(sourceImage) + "_转换 (3).jpg"); Directory.CreateDirectory(blocked);
            result = Conversion.Convert(new ConversionRequest { Source = sourceImage, Format = "jpg", OutputDirectory = converted }, new ConverterTools(), CancellationToken.None, delegate { });
            check(result.Success && result.Output != blocked && Directory.Exists(blocked) && File.Exists(first), "a directory with the target filename is preserved while conversion selects another name");
            string broken = Path.Combine(root, "海报.png"); File.WriteAllText(broken, "not an image");
            result = Conversion.Convert(new ConversionRequest { Source = broken, Format = "jpg", OutputDirectory = converted }, new ConverterTools(), CancellationToken.None, delegate { });
            check(!result.Success && String.IsNullOrEmpty(result.Output) && File.ReadAllText(broken) == "not an image", "invalid inputs never produce a successful result or modify the source");
            CancellationTokenSource cancellation = new CancellationTokenSource(); cancellation.Cancel();
            result = Conversion.Convert(new ConversionRequest { Source = sourceImage, Format = "jpg", OutputDirectory = converted }, new ConverterTools(), cancellation.Token, delegate { });
            check(!result.Success && String.IsNullOrEmpty(result.Output), "cancelled conversion cannot publish its temporary output");
            cancellation.Dispose();
            CheckStageCancellation(sourceImage, converted, original, "检查原文件…", check);
            CheckStageCancellation(sourceImage, converted, original, "复制工作副本…", check);
            CheckStageCancellation(sourceImage, converted, original, "保存已校验结果…", check);
            CheckStageCancellation(sourceImage, converted, original, "转换与完整性校验…", check);
            int priorCount = Directory.GetFiles(converted).Length;
            string changing = Path.Combine(root, "changing.png");
            File.Copy(sourceImage, changing);
            result = Conversion.Convert(new ConversionRequest { Source = changing, Format = "bmp", OutputDirectory = converted },
                new ConverterTools(), CancellationToken.None, delegate(string step)
                {
                    if (step == "保存已校验结果…") File.AppendAllText(changing, "external change");
                });
            check(!result.Success && result.Error.Contains("发生变化") && Directory.GetFiles(converted).Length == priorCount &&
                Directory.GetDirectories(converted, ".naiwa-work-*").Length == 0, "changed source blocks result publication after worker success");
            result = Conversion.Convert(new ConversionRequest(), new ConverterTools(), CancellationToken.None, delegate { });
            check(!result.Success && result.Error.Contains("目标格式"), "incomplete conversion requests return a usable failure receipt");
            TestConversionQueue(root, output, sourceImage, broken, check);
        }

        private static void CheckPreferences(string root, Action<bool, string> check)
        {
            string file = Path.Combine(root, "settings.json");
            File.WriteAllText(file, "{\"Size\":85,\"Sound\":true,\"AllowFileDrop\":false}");
            Preferences prefs = Preferences.Load(file);
            check(prefs.Sound && !prefs.AllowFileDrop && prefs.FollowPointer && prefs.Save(),
                "unversioned preferences migrate without resetting existing switches");
            prefs.Size = 110;
            check(prefs.Save() && Preferences.Load(file).Size == 110, "settings persist through atomic replacement");
            File.WriteAllText(file, "{broken");
            prefs = Preferences.Load(file);
            check(prefs.Size == 85 && prefs.Sound && !prefs.AllowFileDrop && prefs.Notice.Contains("备份") &&
                Directory.GetFiles(root, "settings.json.damaged-*").Length == 1 && prefs.Save() && Preferences.Load(file).Sound,
                "settings recover a valid backup and preserve the damaged primary");
            const string future = "{\"Version\":2}";
            File.WriteAllText(file, future);
            prefs = Preferences.Load(file);
            check(!prefs.Save() && File.ReadAllText(file) == future && prefs.Notice.Contains("更新版本"),
                "future preferences remain protected even when an older backup exists");
        }

        private static void CheckStageCancellation(string source, string output, string original, string step, Action<bool, string> check)
        {
            int outputs = Directory.GetFiles(output).Length;
            bool staged = false;
            using (CancellationTokenSource cancel = new CancellationTokenSource())
            {
                ConversionReceipt result = Conversion.Convert(new ConversionRequest { Source = source, Format = "jpg", OutputDirectory = output },
                    new ConverterTools(), cancel.Token, delegate(string status)
                    {
                        if (status != step) return;
                        staged = Directory.GetDirectories(output, ".naiwa-work-*").Length == 1;
                        cancel.Cancel();
                    });
                check(staged && !result.Success && result.Error.Contains("已取消") && Conversion.Hash(source) == original &&
                    Directory.GetFiles(output).Length == outputs && Directory.GetDirectories(output, ".naiwa-work-*").Length == 0,
                    "cancelling at " + step + " preserves the source and cleans up staging");
            }
        }

        private static void TestConversionQueue(string root, string output, string source, string broken, Action<bool, string> check)
        {
            string sound = Path.Combine(root, "示例音频.wav");
            File.WriteAllText(sound, "intentionally invalid audio");
            string another = Path.Combine(root, "工作台截图.png");
            File.Copy(source, another);
            string results = Path.Combine(root, "queue-results");
            string unchanged = Conversion.Hash(source);
            string presetsFile = Path.Combine(root, "conversion-presets.json");
            TestConversionPresetStore(presetsFile, source, sound, check);
            using (ConversionForm panel = new ConversionForm(true, new ConversionPresetStore(presetsFile)))
            {
                Exception failure = null;
                panel.Shown += delegate
                {
                    panel.BeginInvoke((MethodInvoker)delegate
                    {
                        try { TestConversionQueue(panel, output, source, sound, another, broken, results, unchanged, check); }
                        catch (Exception e) { failure = e; }
                        finally { panel.ShutdownPanel(); }
                    });
                };
                Application.Run(panel);
                if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        private static void TestConversionPresetStore(string file, string image, string sound, Action<bool, string> check)
        {
            ConversionPresetStore store = new ConversionPresetStore(file);
            ConversionPreset first = store.Save(null, "归档图片", PresetInput.Picture, "bmp");
            ConversionPreset second = store.Save(null, "听写音频", PresetInput.Audio, "ogg");
            check(first != null && second != null && first.Id != second.Id && File.Exists(file), "consecutive preset saves create distinct persisted entries");
            check(store.Save(null, "  归档图片 ", PresetInput.Picture, "jpg") == null && store.Save(null, "图片转 JPG", PresetInput.Picture, "bmp") == null &&
                store.Save(null, "图片转表格", PresetInput.Picture, "xlsx") == null && store.Data.Value.Items.Count == 2,
                "presets reject duplicate and reserved names and unsupported input-to-target groups");
            ConversionPreset renamed = store.Save(first.Id, "图片归档示例", PresetInput.Picture, "tiff");
            check(renamed != null && renamed.Id == first.Id && store.Delete(second.Id), "preset changes retain identity and deletion removes only the chosen entry");
            ConversionPresetStore reopened = new ConversionPresetStore(file);
            check(!reopened.Data.ReadOnly && reopened.Data.Value.Items.Count == 1 && reopened.Data.Value.Items[0].Id == first.Id &&
                reopened.Data.Value.Items[0].Name == "图片归档示例" && reopened.Data.Value.Items[0].Target == "tiff" &&
                reopened.Data.Value.Items[0].Supports(image) && !reopened.Data.Value.Items[0].Supports(sound),
                "reopened presets keep the input scope, name and target and do not revive deleted presets");

            string damaged = Path.Combine(Path.GetDirectoryName(file), "preset-damaged.json");
            File.WriteAllText(damaged, "invalid data");
            File.Copy(file, damaged + ".bak");
            ConversionPresetStore recovered = new ConversionPresetStore(damaged);
            check(!recovered.Data.ReadOnly && recovered.Data.Value.Items.Count == 1 && recovered.Data.Notice.Length > 0 &&
                Directory.GetFiles(Path.GetDirectoryName(file), "preset-damaged.json.damaged-*").Length == 1,
                "a damaged preset file recovers its backup while retaining the invalid original");
            string future = Path.Combine(Path.GetDirectoryName(file), "preset-future.json");
            const string futureContent = "{\"Version\":99,\"Items\":[]}";
            File.WriteAllText(future, futureContent);
            ConversionPresetStore protectedStore = new ConversionPresetStore(future);
            check(protectedStore.Data.ReadOnly && protectedStore.Save(null, "新预设", PresetInput.Picture, "jpg") == null && File.ReadAllText(future) == futureContent,
                "future presets are kept read-only and user edits cannot overwrite them");
        }

        private static void TestConversionQueue(ConversionForm panel, string output, string source, string sound,
            string another, string broken, string results, string unchanged, Action<bool, string> check)
        {
            TextBox destination = FindControl<TextBox>(panel, "转换输出文件夹");
            destination.Text = @"D:\奶蛙\转换结果";
            Snapshot(panel, Path.Combine(output, "converter.png"));
            ListView queue = FindControl<ListView>(panel, "转换文件列表");
            ComboBox format = FindControl<ComboBox>(panel, "目标格式");
            ComboBox preset = FindControl<ComboBox>(panel, "转换预设");
            Button applyPreset = FindControl<Button>(panel, "应用预设");
            Label status = FindControl<Label>(panel, "转换状态");
            Label options = FindControl<Label>(panel, "转换说明");
            Button start = FindControl<Button>(panel, "开始转换");
            Button cancel = FindControl<Button>(panel, "取消转换");
            Button remove = FindControl<Button>(panel, "移除所选");
            preset.SelectedIndex = preset.FindStringExact("图片归档示例");
            check(preset.SelectedIndex > 0 && !applyPreset.Enabled, "a restarted conversion window shows saved presets but cannot apply one to an empty queue");
            panel.AddFiles(new[] { source, sound, Path.Combine(Path.GetDirectoryName(source), ".", Path.GetFileName(source)) });
            check(queue.Items.Count == 2 && queue.Items[0].SubItems[1].Text == "JPG" && queue.Items[1].SubItems[1].Text.Length > 0 && !format.Enabled && start.Enabled,
                "mixed converter inputs get individual targets and equivalent paths are deduplicated");
            string soundFormat = queue.Items[1].SubItems[1].Text;
            applyPreset.PerformClick();
            check(queue.Items[0].SubItems[1].Text == "TIFF" && queue.Items[1].SubItems[1].Text == soundFormat && status.Text.Contains("1 项不适用"),
                "a photo preset applies to compatible mixed-queue rows and counts untouched rows");
            Snapshot(panel, Path.Combine(output, "converter-queue.png"));

            queue.Items[0].Selected = true;
            format.SelectedIndex = format.FindStringExact("BMP");
            check(queue.Items[0].SubItems[1].Text == "BMP" && queue.Items[1].SubItems[1].Text != "BMP", "editing the target of a selected row leaves other targets intact");
            queue.Items[0].Selected = false;
            applyPreset.PerformClick();
            check(queue.Items[0].SubItems[1].Text == "BMP" && status.Text.Contains("保留 1 项手选"), "bulk preset application respects manual format choices");
            queue.Items[0].Selected = true;
            applyPreset.PerformClick();
            check(queue.Items[0].SubItems[1].Text == "TIFF" && status.Text.Contains("应用 1 项"), "explicit selection lets a preset override that row's manual target");
            format.SelectedIndex = format.FindStringExact("BMP");
            queue.Items[0].Selected = false;

            string video = Path.Combine(Path.GetDirectoryName(source), "示例视频.mp4");
            File.WriteAllText(video, "not a real video");
            panel.AddFiles(new[] { video });
            preset.SelectedIndex = preset.FindStringExact("视频提取 MP3");
            string videoFormat = queue.Items[2].SubItems[1].Text;
            string dependency = Conversion.Availability(video, "mp3", new ConverterTools());
            applyPreset.PerformClick();
            if (dependency.Length > 0)
                check(queue.Items[2].SubItems[1].Text == videoFormat && status.Text.Contains("1 项缺工具") && options.Text == dependency,
                    "a preset missing its converter tool leaves that row intact and explains the missing dependency");
            else
                check(queue.Items[2].SubItems[1].Text == "MP3", "the video preset uses an installed conversion tool if available");
            queue.Items[2].Selected = true;
            remove.PerformClick();
            queue.Items[1].Selected = true;
            remove.PerformClick();
            check(queue.Items.Count == 1 && File.Exists(sound), "removing a converter row leaves the source on disk");

            destination.Text = results;
            start.PerformClick();
            panel.AddFiles(new[] { another, broken });
            check(queue.Items.Count == 1, "converter defers external additions during a running batch");
            WaitUntil(delegate { return !cancel.Visible; });
            check(queue.Items.Count == 3 && queue.Items[0].SubItems[2].Text == "已完成" && Conversion.Hash(source) == unchanged && Directory.GetFiles(results, "*.bmp").Length == 1,
                "deferred converter rows join the queue when the active result has been saved");
            preset.SelectedIndex = preset.FindStringExact("图片转 JPG");
            applyPreset.PerformClick();
            check(queue.Items[0].SubItems[1].Text == "BMP" && queue.Items[0].SubItems[2].Text == "已完成" && status.Text.Contains("1 项已完成"),
                "a preset leaves the target and status of a completed conversion intact");

            start.PerformClick();
            cancel.PerformClick();
            WaitUntil(delegate { return !cancel.Visible; });
            check(panel.CompletionMessage.Contains("已取消") && Directory.GetFiles(results).Length == 1, "cancelling a later converter batch preserves prior results and does not publish cancelled output");

            start.PerformClick();
            WaitUntil(delegate { return !cancel.Visible; });
            check(queue.Items[1].SubItems[2].Text == "已完成" && queue.Items[2].SubItems[2].Text == "未完成" && Directory.GetFiles(results, "*.bmp").Length == 1 && Directory.GetFiles(results).Length == 2,
                "retry converts only remaining rows, retaining successful results and recording a broken input");

            File.Copy(source, broken, true);
            start.PerformClick();
            WaitUntil(delegate { return !cancel.Visible; });
            check(queue.Items[2].SubItems[2].Text == "已完成" && !start.Enabled && Directory.GetFiles(results).Length == 3 && Directory.GetDirectories(results).Length == 0,
                "failed converter inputs remain retryable and a completed batch leaves no staging directories");
            destination.Text = @"D:\奶蛙\转换结果";
            queue.Items[0].Selected = true;
            Snapshot(panel, Path.Combine(output, "converter-complete.png"));
            FindControl<Button>(panel, "再转所选").PerformClick();
            check(start.Enabled && queue.Items[0].SubItems[2].Text == "待转换" && queue.Items[1].SubItems[2].Text == "已完成",
                "requeue resets only selected completed rows");
            FindControl<Button>(panel, "移出已完成").PerformClick();
            check(queue.Items.Count == 1 && Directory.GetFiles(results).Length == 3, "clearing completed rows preserves pending rows and previous output files");
            destination.Text = results;
            format.SelectedIndex = format.FindStringExact("JPG");
            start.PerformClick();
            WaitUntil(delegate { return !cancel.Visible; });
            check(!start.Enabled && Directory.GetFiles(results).Length == 4 && Directory.GetFiles(results, "*.bmp").Length == 1,
                "requeued file can publish a second format without replacing its earlier result");
        }

        private static void WaitUntil(Func<bool> condition)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(25))
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            if (!condition()) throw new TimeoutException("Conversion window did not finish its batch.");
        }

        private static T FindControl<T>(Control root, string name) where T : Control
        {
            T named = root as T;
            if (named != null && (named.AccessibleName ?? named.Text) == name) return named;
            foreach (Control child in root.Controls)
            {
                T match = FindControl<T>(child, name);
                if (match != null) return match;
            }
            return null;
        }
        private static void Snapshot(Form form, string file)
        { if (!form.Visible) { form.Show(); Application.DoEvents(); } using (Bitmap image = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(file, ImageFormat.Png); } }
    }
}
