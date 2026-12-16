using System;
using System.Collections.Generic;
using System.IO;
using DotNet.Globbing;

namespace JLChnToZ.UnityPackageUtil {
    internal class UnityPackageUnpacker {
        private readonly Dictionary<Guid, string> existingGuids = new();
        private readonly string? destFolder;
        private readonly Glob[]? filters;
        private bool? replace;

        public static int Extract(ExtractOptions options) {
            string? destPath = options.Dest;
            UnityPackageUnpacker? unpacker = null;
            foreach (string srcPath in options.sources) {
                if (string.IsNullOrEmpty(destPath))
                    destPath = Path.GetDirectoryName(srcPath)!;
                unpacker ??= new UnityPackageUnpacker(destPath, options.GlobFilters, options.CanReplace, options.SkipProbing);
                using var srcStream = File.OpenRead(srcPath);
                unpacker.Extract(srcStream);
            }
            return 0;
        }

        public UnityPackageUnpacker(string? destFolder, Glob[]? filters, bool? replace, bool skipGuidProbing) {
            this.destFolder = destFolder;
            this.filters = filters;
            this.replace = replace;
            if (!skipGuidProbing) GatherDuplicateGuids();
        }

        public void Extract(Stream stream) {
            foreach (var entry in UnityAssetIO.EnumeratePackage(stream)) {
                if (Utils.IsFiltered(entry.path, filters)) {
                    Console.WriteLine($"(Skipped) {entry.path} (GUID: {entry.guid})");
                    continue;
                }
                if (string.IsNullOrEmpty(destFolder)) {
                    Console.WriteLine($"{entry.path} (GUID: {entry.guid})");
                    continue;
                }
                if (existingGuids.TryGetValue(entry.guid, out string? path) &&
                    !Utils.PromptReplace(ref replace, $"File with same GUID already exists: {entry.guid}\nExisting: {path}\nNew: {entry.path}")) {
                    Console.WriteLine($"(Ignored) {entry.path} (Duplicate GUID: {entry.guid})");
                    continue;
                }
                existingGuids[entry.guid] = entry.path;
                entry.WriteTo(destFolder, ref replace);
            }
        }

        private void GatherDuplicateGuids() {
            if (string.IsNullOrEmpty(destFolder) || !Directory.Exists(destFolder)) return;
            foreach (var entry in UnityAssetIO.EnumerateProject(destFolder, includeOrphanMetadata: true)) {
                string metaPath = $"{entry.path.Replace('/', Path.DirectorySeparatorChar)}.meta";
                if (existingGuids.TryGetValue(entry.guid, out string? path))
                    Console.WriteLine($"(Warning) Duplicate GUID found on destination: {entry.guid}\nExisting: {path}\nNew: {metaPath}");
                else
                    existingGuids.Add(entry.guid, metaPath);
            }
        }
    }
}