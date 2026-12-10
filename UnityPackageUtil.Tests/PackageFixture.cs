using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JLChnToZ.UnityPackageUtil;

namespace UnityPackageUtil.Tests {
    internal sealed class PackageFixture : IDisposable {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "UnityPackageUtilTests", Guid.NewGuid().ToString("N"));

        public PackageFixture() {
            Directory.CreateDirectory(Root);
        }

        public string CreateProject(string name, IDictionary<string, string> assets) {
            string project = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.Combine(project, "Assets"));
            Directory.CreateDirectory(Path.Combine(project, "Packages"));
            Directory.CreateDirectory(Path.Combine(project, "ProjectSettings"));
            File.WriteAllText(Path.Combine(project, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 2022.3.0f1\n");
            foreach (var (path, contents) in assets)
                WriteAsset(project, path, contents, GuidForPath(path));
            return project;
        }

        public string CreatePackage(string name, IDictionary<string, string> assets) {
            string project = CreateProject(name + "-project", assets);
            string package = Path.Combine(Root, name + ".unitypackage");
            var options = new PackOptions {
                sources = new[] { Path.Combine(project, "Assets") },
                Dest = package,
                CompressLevel = 5,
                ReplaceAll = true,
            };
            if (UnityPackagePacker.Pack(options) != 0)
                throw new InvalidOperationException("Failed to create package fixture.");
            return package;
        }

        public static void WriteAsset(string project, string relativePath, string contents, string? guid = null) {
            string asset = Path.Combine(project, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(asset)!);
            File.WriteAllText(asset, contents);
            File.WriteAllText(asset + ".meta", $"fileFormatVersion: 2\nguid: {guid ?? GuidForPath(relativePath)}\n");
        }

        private static string GuidForPath(string path) {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(path));
            var result = new StringBuilder(32);
            for (int i = 0; i < 16; i++) result.Append(hash[i].ToString("x2"));
            return result.ToString();
        }

        public void Dispose() {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
