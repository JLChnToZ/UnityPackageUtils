using System;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal sealed class MergeSession : IDisposable {
        public readonly string root;
        public readonly string oldRoot;
        public readonly string newRoot;
        public readonly string resultRoot;
        public readonly string backupRoot;

        public MergeSession() {
            root = Path.Combine(Path.GetTempPath(), "UnityPackageUtil", Guid.NewGuid().ToString("N"));
            oldRoot = Path.Combine(root, "old");
            newRoot = Path.Combine(root, "new");
            resultRoot = Path.Combine(root, "result");
            backupRoot = Path.Combine(root, "backup");
            Directory.CreateDirectory(oldRoot);
            Directory.CreateDirectory(newRoot);
            Directory.CreateDirectory(resultRoot);
            Directory.CreateDirectory(backupRoot);
        }

        public void Dispose() {
            try {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            } catch {
                Console.Error.WriteLine($"Warning: failed to remove merge staging directory: {root}");
            }
        }
    }
}
