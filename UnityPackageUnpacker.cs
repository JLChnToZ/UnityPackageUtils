using System;
using System.Collections.Generic;
using System.IO;
using DotNet.Globbing;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;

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
                unpacker ??= new UnityPackageUnpacker(destPath, options.GlobFilters, options.CanReplace);
                using var srcStream = File.OpenRead(srcPath);
                unpacker.Extract(srcStream);
            }
            return 0;
        }

        public static IEnumerable<AssetEntry> EnumerateUnityPackage(Stream stream, bool rejectIncomplete = false) {
            using var gzStream = new GZipInputStream(stream);
            using var tarStream = new TarInputStream(gzStream, Utils.utf8NoBOMEncoding);
            var fileMap = new Dictionary<Guid, (Stream? assetStream, string? meta, string? pathName)>();
            for (TarEntry entry; (entry = tarStream.GetNextEntry()) != null;) {
                string[] pathSplitted = entry.Name.Split('/', '\\');
                int offset = 0;
                for (int i = 0; i < pathSplitted.Length; i++) {
                    if (string.IsNullOrEmpty(pathSplitted[i]) || pathSplitted[i] == ".")
                        offset = i + 1;
                    else break;
                }
                if (pathSplitted.Length - offset != 2 ||
                    !Guid.TryParseExact(pathSplitted[^2], "N", out var guid)) {
                    Console.WriteLine($"(Ignored) {entry.Name}");
                    continue;
                }
                fileMap.TryGetValue(guid, out var data);
                switch (pathSplitted[^1]) {
                    case "asset": {
                            if (entry.IsDirectory) break;
                            var ms = new MemoryStream();
                            tarStream.CopyEntryContents(ms);
                            ms.Seek(0, SeekOrigin.Begin);
                            data.assetStream = ms;
                            break;
                        }
                    case "asset.meta": {
                            using var ms = new MemoryStream();
                            tarStream.CopyEntryContents(ms);
                            ms.Seek(0, SeekOrigin.Begin);
                            using var streamReader = new StreamReader(ms, Utils.utf8NoBOMEncoding);
                            data.meta = streamReader.ReadToEnd();
                            break;
                        }
                    case "pathname": {
                            using var ms = new MemoryStream();
                            tarStream.CopyEntryContents(ms);
                            ms.Seek(0, SeekOrigin.Begin);
                            using var streamReader = new StreamReader(ms, Utils.utf8NoBOMEncoding);
                            data.pathName = streamReader.ReadLine();
                            break;
                        }
                    default: continue;
                }
                if (data.assetStream != null && data.pathName != null && data.meta != null) {
                    fileMap.Remove(guid);
                    bool isDirectory = IsFolderMetadata(data.meta);
                    if (isDirectory) data.assetStream.Dispose();
                    yield return new(guid, data.pathName, isDirectory ? Stream.Null : data.assetStream, data.meta, isDirectory);
                } else
                    fileMap[guid] = data;
            }
            foreach (var (guid, data) in fileMap) {
                if (data.pathName != null && data.meta != null && IsFolderMetadata(data.meta)) {
                    data.assetStream?.Dispose();
                    yield return new(guid, data.pathName, Stream.Null, data.meta, true);
                } else {
                    data.assetStream?.Dispose();
                    if (rejectIncomplete)
                        throw new InvalidDataException($"Unity package contains an incomplete asset entry: {guid:N}.");
                    Console.Error.WriteLine($"(Ignored) Incomplete Unity package entry: {guid:N}.");
                }
            }
        }

        private static bool IsFolderMetadata(string metadata) {
            using var reader = new StringReader(metadata);
            for (string? line; (line = reader.ReadLine()) != null;) {
                int colon = line.IndexOf(':');
                if (colon < 0 || !line.AsSpan(0, colon).Trim().Equals("folderAsset", StringComparison.Ordinal))
                    continue;
                var value = line.AsSpan(colon + 1).Trim();
                return value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                    value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.SequenceEqual("1");
            }
            return false;
        }

        public UnityPackageUnpacker(string? destFolder, Glob[]? filters, bool? replace) {
            this.destFolder = destFolder;
            this.filters = filters;
            this.replace = replace;
            GatherDuplicateGuids();
        }

        public void Extract(Stream stream) {
            foreach (var entry in EnumerateUnityPackage(stream)) {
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
            if (!string.IsNullOrEmpty(destFolder) && Directory.Exists(destFolder)) {
                var directoryQueue = new Queue<string>();
                directoryQueue.Enqueue(Path.Combine(destFolder, "Assets"));
                directoryQueue.Enqueue(Path.Combine(destFolder, "Packages"));
                directoryQueue.Enqueue(Path.Combine(destFolder, "Library/PackageCache"));
                while (directoryQueue.TryDequeue(out string? directory)) {
                    if (!Directory.Exists(directory)) continue;
                    string dirName = Path.GetFileName(directory);
                    if (dirName.EndsWith('~')) continue;
                    if (dirName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(dirName, "cvs", StringComparison.OrdinalIgnoreCase)) continue;
                    if (dirName.StartsWith('.') && !Path.GetRelativePath(destFolder, directory).Replace('\\', '/').StartsWith("Assets/StreamingAssets")) continue;
                    foreach (string subDir in Directory.EnumerateDirectories(directory))
                        directoryQueue.Enqueue(subDir);
                    foreach (string assetPath in Directory.EnumerateFiles(directory, "*.meta")) {
                        if (!Utils.TryFindGuidFromFile(assetPath[..^5], out _, out var guid)) continue;
                        if (existingGuids.TryGetValue(guid, out string? path))
                            Console.WriteLine($"(Warning) Duplicate GUID found on destination: {guid}\nExisting: {path}\nNew: {Path.GetRelativePath(destFolder, assetPath)}");
                        else
                            existingGuids.Add(guid, Path.GetRelativePath(destFolder, assetPath));
                    }
                }
            }
        }
    }
}