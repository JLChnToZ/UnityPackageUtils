using System;
using System.IO;
using ICSharpCode.SharpZipLib.Tar;

namespace JLChnToZ.UnityPackageUtil {
    public readonly struct AssetEntry {
        public readonly Guid guid;
        public readonly string path;
        public readonly object entry, meta;
        public readonly bool isDirectory;

        static void RecursiveCreateDirectory(string assetPath) {
            var pathSplitted = assetPath.Split('/', '\\');
            var destPath = pathSplitted[0];
            for (int i = 1, count = pathSplitted.Length - 1; i < count; i++) {
                destPath = Path.Combine(destPath, pathSplitted[i]);
                if (!Directory.Exists(destPath)) Directory.CreateDirectory(destPath);
            }
        }

        public AssetEntry(Guid guid, string path, object entry, object meta, bool isDirectory = false) {
            this.guid = guid;
            this.path = path;
            this.entry = entry;
            this.meta = meta;
            this.isDirectory = isDirectory;
        }

        public void WriteTo(TarOutputStream destStream) {
            Console.WriteLine($"{path} (GUID: {guid})");
            var guidStr = guid.ToString("N");
            UnityPackagePacker.WriteFile(path, $"{guidStr}/pathname", destStream);
            if (!isDirectory)
                UnityPackagePacker.WriteFile(entry, $"{guidStr}/asset", destStream);
            UnityPackagePacker.WriteFile(meta, $"{guidStr}/asset.meta", destStream);
        }
        
        public void WriteTo(string destFolder, ref bool? replace) {
            var assetPath = Path.Combine(destFolder, path);
            RecursiveCreateDirectory(assetPath);
            if (isDirectory) {
                if (File.Exists(assetPath))
                    throw new IOException($"Cannot extract folder over a file: {assetPath}");
                if (File.Exists($"{assetPath}.meta") &&
                    !Utils.PromptReplace(ref replace, $"Folder metadata already exists: {assetPath}.meta")) return;
                Directory.CreateDirectory(assetPath);
                File.WriteAllText($"{assetPath}.meta", meta as string, Utils.UTF8NoBOMEncoding);
                Console.WriteLine($"{path} (GUID: {guid})");
                return;
            }
            if (File.Exists(assetPath) && !Utils.PromptReplace(ref replace, $"File already exists: {assetPath}")) return;
            if (entry is not Stream assetStream) {
                Console.WriteLine($"(Ignored) {path} (GUID: {guid})");
                return;
            }
            Console.WriteLine($"{path} (GUID: {guid})");
            using var outfs = new FileStream(assetPath, FileMode.OpenOrCreate, FileAccess.Write);
            assetStream.CopyTo(outfs);
            if (assetStream.Length < outfs.Length) outfs.SetLength(assetStream.Length);
            assetStream.Dispose();
            File.WriteAllText($"{assetPath}.meta", meta as string, Utils.UTF8NoBOMEncoding);
        }
    }
}