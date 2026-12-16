using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;

namespace JLChnToZ.UnityPackageUtil {
    internal static class UnityAssetIO {
        public static IEnumerable<AssetEntry> EnumeratePackage(Stream stream, bool rejectIncomplete = false) {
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

        public static bool IsUnityProject(string path) =>
            Directory.Exists(Path.Join(path, "Assets")) &&
            Directory.Exists(Path.Join(path, "Packages")) &&
            File.Exists(Path.Join(path, "ProjectSettings", "ProjectVersion.txt"));

        public static IEnumerable<AssetEntry> EnumerateProject(string projectRoot, bool includeOrphanMetadata = false) {
            projectRoot = Path.GetFullPath(projectRoot);
            foreach (var entry in EnumerateRoot(Path.Combine(projectRoot, "Assets"), projectRoot, includeOrphanMetadata))
                yield return entry;
            foreach (var entry in EnumerateRoot(Path.Combine(projectRoot, "Packages"), projectRoot, includeOrphanMetadata))
                yield return entry;
            foreach (var entry in EnumerateRoot(Path.Combine(projectRoot, "Library", "PackageCache"), projectRoot, includeOrphanMetadata))
                yield return entry;
            Console.Error.WriteLine();
        }

        private static IEnumerable<AssetEntry> EnumerateRoot(string root, string projectRoot, bool includeOrphanMetadata) {
            var queue = new Queue<string>();
            queue.Enqueue(root);
            while (queue.TryDequeue(out string? directory)) {
                if (!Directory.Exists(directory)) continue;
                string relativeDirectory = Path.GetRelativePath(projectRoot, directory);
                if (ShouldSkipProjectDirectory(directory, relativeDirectory)) continue;
                foreach (string child in Directory.EnumerateDirectories(directory))
                    queue.Enqueue(child);
                foreach (string metaPath in Directory.EnumerateFiles(directory, "*.meta")) {
                    string assetPath = metaPath[..^5];
                    FileSystemInfo? asset =
                        File.Exists(assetPath) ? new FileInfo(assetPath) :
                        Directory.Exists(assetPath) ? new DirectoryInfo(assetPath) :
                        includeOrphanMetadata ? new FileInfo(assetPath) :
                        null;
                    if (asset == null || !Utils.TryFindGuidFromFile(assetPath, out var meta, out var guid)) continue;
                    string path = Path.GetRelativePath(projectRoot, assetPath).Replace('\\', '/');
                    Utils.ReportFile("Probing", path);
                    yield return new(guid, path, asset, meta, asset is DirectoryInfo);
                }
            }
        }

        public static string NormalizeRelativePath(string path) {
            path = path.Replace('\\', '/');
            if (path.Length == 0 || path.StartsWith('/') ||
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

        private static bool ShouldSkipProjectDirectory(string fullPath, string relativePath) {
            string name = Path.GetFileName(fullPath);
            return name.EndsWith('~') ||
                name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("cvs", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith('.') && !relativePath.Replace('\\', '/').StartsWith("Assets/StreamingAssets", StringComparison.OrdinalIgnoreCase);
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
    }
}
