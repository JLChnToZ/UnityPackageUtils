using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class UnityAssetIOTests {
        [Fact]
        public void EnumeratesSupportedUnityProjectRootsUsingNormalizedPaths() {
            using var fixture = new PackageFixture();
            string project = fixture.CreateProject("project", new Dictionary<string, string> {
                ["Assets/Visible.txt"] = "assets",
                ["Packages/Local/package.json"] = "package",
                ["Library/PackageCache/com.example/Runtime.cs"] = "cache",
            });
            PackageFixture.WriteAsset(project, "Assets/StreamingAssets/.hidden.txt", "streaming");
            PackageFixture.WriteAsset(project, "Assets/.ignored/secret.txt", "hidden");
            PackageFixture.WriteAsset(project, "Packages/backup.tmp/ignored.txt", "temporary");

            string[] paths = UnityAssetIO.EnumerateProject(project)
                .Select(entry => entry.path)
                .ToArray();

            Assert.Contains("Assets/Visible.txt", paths);
            Assert.Contains("Packages/Local/package.json", paths);
            Assert.Contains("Library/PackageCache/com.example/Runtime.cs", paths);
            Assert.Contains("Assets/StreamingAssets/.hidden.txt", paths);
            Assert.DoesNotContain("Assets/.ignored/secret.txt", paths);
            Assert.DoesNotContain("Packages/backup.tmp/ignored.txt", paths);
        }

        [Fact]
        public void ReportsDuplicateProjectGuidsWithoutDiscardingEntries() {
            using var fixture = new PackageFixture();
            string project = fixture.CreateProject("project", new Dictionary<string, string> {
                ["Assets/First.txt"] = "first",
                ["Assets/Second.txt"] = "second",
            });
            const string guid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            PackageFixture.WriteAsset(project, "Assets/First.txt", "first", guid);
            PackageFixture.WriteAsset(project, "Assets/Second.txt", "second", guid);

            var entries = UnityAssetIO.EnumerateProject(project).ToArray();

            Assert.Equal(2, entries.Count(entry => entry.guid == Guid.Parse(guid)));
        }

        [Fact]
        public void CanIncludeOrphanMetadataForExtractDuplicateProbing() {
            using var fixture = new PackageFixture();
            string project = fixture.CreateProject("project", new Dictionary<string, string>());
            const string guid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
            File.WriteAllText(
                Path.Combine(project, "Assets", "Missing.txt.meta"),
                $"fileFormatVersion: 2\nguid: {guid}\n");

            Assert.Empty(UnityAssetIO.EnumerateProject(project));
            var entry = Assert.Single(UnityAssetIO.EnumerateProject(project, includeOrphanMetadata: true));
            Assert.Equal(Guid.Parse(guid), entry.guid);
            Assert.Equal("Assets/Missing.txt", entry.path);
        }

        [Fact]
        public void NormalizesSafePackagePathsAndRejectsEscapes() {
            Assert.Equal("Assets/Folder/file.txt",
                UnityAssetIO.NormalizeRelativePath(@"Assets\Folder\.\file.txt"));

            Assert.Throws<InvalidDataException>(() =>
                UnityAssetIO.NormalizeRelativePath("Assets/../outside.txt"));
            Assert.Throws<InvalidDataException>(() =>
                UnityAssetIO.NormalizeRelativePath("/outside.txt"));
            Assert.Throws<InvalidDataException>(() =>
                UnityAssetIO.NormalizeRelativePath(string.Empty));
        }
    }
}
