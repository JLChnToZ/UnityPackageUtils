using System;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    sealed class MergeSession : IDisposable {
        public string Root { get; }
        public string OldRoot { get; }
        public string NewRoot { get; }
        public string ResultRoot { get; }
        public string BackupRoot { get; }

        public MergeSession() {
            Root = Path.Combine(Path.GetTempPath(), "UnityPackageUtil", Guid.NewGuid().ToString("N"));
            OldRoot = Path.Combine(Root, "old");
            NewRoot = Path.Combine(Root, "new");
            ResultRoot = Path.Combine(Root, "result");
            BackupRoot = Path.Combine(Root, "backup");
            Directory.CreateDirectory(OldRoot);
            Directory.CreateDirectory(NewRoot);
            Directory.CreateDirectory(ResultRoot);
            Directory.CreateDirectory(BackupRoot);
        }

        public void Dispose() {
            try {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            } catch {
                Console.Error.WriteLine($"Warning: failed to remove merge staging directory: {Root}");
            }
        }
    }
}
