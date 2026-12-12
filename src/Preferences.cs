// SPDX-License-Identifier: MIT
using System;
using System.IO;

namespace NaiwaCompanion
{
    internal sealed class Preferences
    {
        public int Size = 85, X = int.MinValue, Y = int.MinValue;
        public int CanvasVersion;
        public bool Sound = false, AlwaysOnTop = true, HideFullscreen = true, FollowPointer = true;
        public string Assets = "";
        public string ThemeFolder = "";
        public bool RepeatAction;
        public bool CrawlEnabled = true;
        public bool AllowFileDrop = true;
        internal bool Ephemeral;
        internal static string DirectoryPath { get { return StoragePaths.Current.DataDirectory; } }
        public int Version = 1;
        private LocalData<Preferences> storage;
        internal string Notice { get { return storage == null ? "" : storage.Notice; } }
        internal string Error { get { return storage == null ? "" : storage.Error; } }

        internal static Preferences Load(string path = null)
        {
            // 1.8 and earlier wrote Size but no schema version.
            var data = new LocalData<Preferences>(path ?? Path.Combine(DirectoryPath, "settings.json"),
                p => p.Version == 1 && ValidFolder(p.Assets) && ValidFolder(p.ThemeFolder), "Size", true);
            Preferences value = data.Value;
            value.Size = Math.Max(50, Math.Min(150, value.Size));
            value.storage = data;
            return value;
        }
        private static bool ValidFolder(string folder)
        {
            return folder != null && folder.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }
        internal bool Save()
        {
            return Ephemeral || (storage != null && storage.Save(this));
        }
        internal static void Log(Exception e)
        { try { Directory.CreateDirectory(DirectoryPath); File.AppendAllText(Path.Combine(DirectoryPath, "error.log"), DateTime.Now.ToString("s") + " " + e.Message + Environment.NewLine); } catch { } }
    }
}
