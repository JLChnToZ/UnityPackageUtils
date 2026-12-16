using System;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal static class MergeInventoryBuilder {
        public static MergeInventory FromPackage(string packagePath, string stagingRoot) {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("Unity package was not found.", packagePath);
            var inventory = new MergeInventory();
            using var stream = File.OpenRead(packagePath);
            foreach (var entry in UnityAssetIO.EnumeratePackage(stream, rejectIncomplete: true)) {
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
                !File.Exists(Path.Combine(projectRoot, "ProjectSettings", "ProjectVersion.txt")))
                throw new InvalidDataException($"Destination is not a Unity project: {projectRoot}");

            var inventory = new MergeInventory();
            foreach (var entry in UnityAssetIO.EnumerateProject(projectRoot)) {
                if (entry.entry is not FileSystemInfo asset || entry.meta is not FileInfo meta)
                    throw new InvalidDataException($"Unity project contains an unreadable asset entry: {entry.path}");
                inventory.Add(new(entry.guid, NormalizeRelativePath(entry.path), asset.FullName, meta.FullName));
            }
            return inventory;
        }

        public static string NormalizeRelativePath(string path) => UnityAssetIO.NormalizeRelativePath(path);
    }
}
