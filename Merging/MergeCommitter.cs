using System;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal static class MergeCommitter {
        public static void Preflight(string destination, MergeCommitPlan plan) {
            string root = Path.GetFullPath(destination);
            string rootPrefix = GetRootPrefix(root);
            foreach (var operation in plan.operations) {
                string target = ResolveDestinationPath(root, rootPrefix, operation.RelativePath);
                string? actualHash = MergeFileComparer.Fingerprint(target);
                if (!string.Equals(actualHash, operation.ExistingHash, StringComparison.Ordinal))
                    throw new IOException($"Destination changed while merge was in progress: {operation.RelativePath}");
                if (operation.StagedPath != null && !File.Exists(operation.StagedPath) && !Directory.Exists(operation.StagedPath))
                    throw new IOException($"Staged merge output is missing: {operation.StagedPath}");
            }
        }

        public static void Commit(string destination, MergeCommitPlan plan, MergeSession session,
            Action<int, MergeCommitOperation>? beforeApply = null) {
            string root = Path.GetFullPath(destination);
            string rootPrefix = GetRootPrefix(root);
            int index = 0;
            string backupRoot = session.backupRoot;
            foreach (var operation in plan.operations) {
                string target = ResolveDestinationPath(root, rootPrefix, operation.RelativePath);
                if (File.Exists(target)) {
                    string backup = Path.Combine(backupRoot, $"{index}.backup");
                    File.Copy(target, backup, true);
                } else if (Directory.Exists(target)) {
                    string backup = Path.Combine(backupRoot, $"{index}.backup");
                    CopyDirectory(target, backup);
                }
                index++;
            }

            int applied = 0;
            try {
                for (int i = 0; i < plan.operations.Count; i++) {
                    applied = i + 1;
                    var operation = plan.operations[i];
                    beforeApply?.Invoke(i, operation);
                    string target = ResolveDestinationPath(root, rootPrefix, operation.RelativePath);
                    switch (operation.Action) {
                        case MergeAction.Deleted:
                            if (File.Exists(target)) File.Delete(target);
                            else if (Directory.Exists(target)) Directory.Delete(target);
                            break;
                        default:
                            if (operation.StagedPath != null) {
                                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                                if (Directory.Exists(operation.StagedPath)) {
                                    Directory.CreateDirectory(target);
                                } else {
                                    File.Copy(operation.StagedPath, target, true);
                                }
                            }

                            break;
                    }
                }
                foreach (var operation in plan.operations) {
                    string target = ResolveDestinationPath(root, rootPrefix, operation.RelativePath);
                    switch (operation.Action) {
                        case MergeAction.Deleted:
                            if (File.Exists(target) || Directory.Exists(target))
                                throw new IOException($"Deleted merge target still exists: {operation.RelativePath}");
                            break;
                        default:
                            if (operation.StagedPath != null) {
                                bool same = Directory.Exists(operation.StagedPath)
                                    ? Directory.Exists(target)
                                    : MergeFileComparer.AreEqual(operation.StagedPath, target);
                                if (!same) throw new IOException($"Merged output verification failed: {operation.RelativePath}");
                            }

                            break;
                    }
                }
            } catch {
                for (int i = applied - 1; i >= 0; i--) {
                    var operation = plan.operations[i];
                    string target = ResolveDestinationPath(root, rootPrefix, operation.RelativePath);
                    string backup = Path.Combine(backupRoot, $"{i}.backup");
                    if (File.Exists(target)) File.Delete(target);
                    else if (Directory.Exists(target) && !Directory.Exists(backup)) {
                        switch (Directory.GetFileSystemEntries(target).Length) {
                            case 0:
                                Directory.Delete(target);
                                break;
                            default:
                                Console.Error.WriteLine($"Warning: could not remove nonempty directory during rollback: {target}");
                                break;
                        }
                    }
                    if (File.Exists(backup)) {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(backup, target, true);
                    } else if (Directory.Exists(backup)) {
                        CopyDirectory(backup, target);
                    }
                }
                throw;
            }
        }

        private static string GetRootPrefix(string root) =>
            root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        private static string ResolveDestinationPath(string root, string rootPrefix, string relativePath) {
            string result = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            return !result.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(result, root, StringComparison.OrdinalIgnoreCase)
                ? throw new InvalidDataException($"Merge path escapes destination: {relativePath}")
                : result;
        }

        private static void CopyDirectory(string source, string destination) {
            Directory.CreateDirectory(destination);
            foreach (string directory in Directory.EnumerateDirectories(source))
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
            foreach (string file in Directory.EnumerateFiles(source))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        }
    }
}
