using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace JLChnToZ.UnityPackageUtil {
    internal static class MergeInventoryBuilder {
        public static MergeInventory FromPackage(string packagePath, string stagingRoot) {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("Unity package was not found.", packagePath);
            var inventory = new MergeInventory();
            using var stream = File.OpenRead(packagePath);
            foreach (var entry in UnityPackageUnpacker.EnumerateUnityPackage(stream, rejectIncomplete: true)) {
                string path = NormalizeRelativePath(entry.path);
                string assetFolder = Path.Combine(stagingRoot, entry.guid.ToString("N"));
                Directory.CreateDirectory(assetFolder);
                string assetPath = Path.Combine(assetFolder, "asset");
                string metaPath = Path.Combine(assetFolder, "asset.meta");
                if (entry.isDirectory)
                    Directory.CreateDirectory(assetPath);
                else {
                    if (entry.entry is not Stream source)
                        throw new InvalidDataException($"Package asset has no readable content: {path}");
                    using (source) {
                        using var destination = File.Create(assetPath);
                        source.CopyTo(destination);
                    }
                }
                File.WriteAllText(metaPath, entry.meta as string ?? string.Empty, Utils.utf8NoBOMEncoding);
                inventory.Add(new(entry.guid, path, assetPath, metaPath));
            }
            return inventory.Count switch {
                0 => throw new InvalidDataException($"No valid assets were found in Unity package: {packagePath}"),
                _ => inventory,
            };
        }

        public static MergeInventory FromProject(string projectRoot) {
            projectRoot = Path.GetFullPath(projectRoot);
            if (!Directory.Exists(projectRoot) ||
                !Directory.Exists(Path.Combine(projectRoot, "Assets")) ||
                !Directory.Exists(Path.Combine(projectRoot, "ProjectSettings")) ||
                !File.Exists(Path.Combine(projectRoot, "ProjectSettings", "ProjectVersion.txt")))
                throw new InvalidDataException($"Destination is not a Unity project: {projectRoot}");

            var inventory = new MergeInventory();
            ScanDirectory(projectRoot, Path.Combine(projectRoot, "Assets"), inventory);
            ScanDirectory(projectRoot, Path.Combine(projectRoot, "Packages"), inventory);
            ScanDirectory(projectRoot, Path.Combine(projectRoot, "Library", "PackageCache"), inventory);
            return inventory;
        }

        private static void ScanDirectory(string projectRoot, string root, MergeInventory inventory) {
            if (!Directory.Exists(root)) return;
            var queue = new Queue<string>();
            queue.Enqueue(root);
            while (queue.TryDequeue(out string? directory)) {
                string relativeDirectory = Path.GetRelativePath(projectRoot, directory);
                if (ShouldSkip(directory, relativeDirectory)) continue;
                foreach (string child in Directory.EnumerateDirectories(directory))
                    queue.Enqueue(child);
                foreach (string metaPath in Directory.EnumerateFiles(directory, "*.meta")) {
                    string assetPath = metaPath[..^5];
                    if (!Utils.TryFindGuidFromFile(assetPath, out _, out var guid)) continue;
                    if (!File.Exists(assetPath) && !Directory.Exists(assetPath)) continue;
                    string path = NormalizeRelativePath(Path.GetRelativePath(projectRoot, assetPath));
                    inventory.Add(new(guid, path, assetPath, metaPath));
                }
            }
        }

        private static bool ShouldSkip(string fullPath, string relativePath) {
            string name = Path.GetFileName(fullPath);
            if (name.EndsWith('~') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("cvs", StringComparison.OrdinalIgnoreCase))
                return true;
            return name.StartsWith('.') &&
                !relativePath.Replace('\\', '/').StartsWith("Assets/StreamingAssets", StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeRelativePath(string path) {
            path = path.Replace('\\', '/');
            if (path.Length == 0 || path.StartsWith("/", StringComparison.Ordinal) ||
                Path.IsPathRooted(path))
                throw new InvalidDataException($"Package path escapes the destination: {path}");
            var normalized = new StringBuilder(path.Length);
            foreach (string part in path.Split('/')) {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..") throw new InvalidDataException($"Package path escapes the destination: {path}");
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException($"Package path contains an invalid file name: {path}");
                if (normalized.Length > 0) normalized.Append('/');
                normalized.Append(part);
            }
            return normalized.Length switch {
                0 => throw new InvalidDataException($"Package path is empty: {path}"),
                _ => normalized.ToString(),
            };
        }
    }
}
