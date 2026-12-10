using System;
using System.Collections.Generic;
using System.IO;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class UnityPackageFolderTests {
        private const string folderGuid = "11111111111111111111111111111111";
        private const string fileGuid = "22222222222222222222222222222222";
        private const string brokenGuid = "33333333333333333333333333333333";
        private const string folderMeta = "fileFormatVersion: 2\nguid: " + folderGuid + "\nfolderAsset: yes\n";
        private const string fileMeta = "fileFormatVersion: 2\nguid: " + fileGuid + "\n";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExtractsFolderRecordsWithOrWithoutAssetPayload(bool includeFolderAsset) {
            using var fixture = new PackageFixture();
            string package = CreatePackage(fixture, "folder", "contents", includeFolderAsset);
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>());
            var options = new ExtractOptions {
                sources = new[] { package },
                Dest = destination,
                ReplaceAll = true,
            };

            Assert.Equal(0, UnityPackageUnpacker.Extract(options));

            string folder = Path.Combine(destination, "Assets", "Example");
            Assert.True(Directory.Exists(folder));
            Assert.Equal(folderMeta, File.ReadAllText(folder + ".meta"));
            Assert.Equal("contents", File.ReadAllText(Path.Combine(folder, "file.txt")));
        }

        [Fact]
        public void MergesPackagesContainingFolderRecords() {
            using var fixture = new PackageFixture();
            string oldPackage = CreatePackage(fixture, "old", "old");
            string newPackage = CreatePackage(fixture, "new", "new");
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>());
            string folder = Path.Combine(destination, "Assets", "Example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder + ".meta", folderMeta);
            File.WriteAllText(Path.Combine(folder, "file.txt"), "old");
            File.WriteAllText(Path.Combine(folder, "file.txt.meta"), fileMeta);
            File.WriteAllText(Path.Combine(folder, "local.txt"), "local");

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            });

            Assert.Equal(0, result);
            Assert.Equal("new", File.ReadAllText(Path.Combine(folder, "file.txt")));
            Assert.Equal("local", File.ReadAllText(Path.Combine(folder, "local.txt")));
            Assert.Equal(folderMeta, File.ReadAllText(folder + ".meta"));
        }

        [Fact]
        public void AddsNewFolderAndItsChild() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", new Dictionary<string, string> {
                ["Assets/Other.txt"] = "other",
            });
            string newPackage = CreatePackage(fixture, "new", "contents");
            string destination = fixture.CreateProject("destination", new Dictionary<string, string> {
                ["Assets/Other.txt"] = "other",
            });

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            });

            Assert.Equal(0, result);
            string folder = Path.Combine(destination, "Assets", "Example");
            Assert.Equal(folderMeta, File.ReadAllText(folder + ".meta"));
            Assert.Equal("contents", File.ReadAllText(Path.Combine(folder, "file.txt")));
            Assert.Equal(fileMeta, File.ReadAllText(Path.Combine(folder, "file.txt.meta")));
        }

        [Fact]
        public void IncompleteFilesAreSkippedOnExtractButRejectedForMerge() {
            using var fixture = new PackageFixture();
            string package = CreatePackage(fixture, "incomplete", "contents", includeBroken: true);
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>());
            Assert.Equal(0, UnityPackageUnpacker.Extract(new ExtractOptions {
                sources = new[] { package },
                Dest = destination,
                ReplaceAll = true,
            }));
            string file = Path.Combine(destination, "Assets", "Example", "file.txt");
            Assert.Equal("contents", File.ReadAllText(file));

            string validPackage = CreatePackage(fixture, "valid", "updated");
            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = package,
                NewPackage = validPackage,
                Destination = destination,
            });
            Assert.Equal((int)MergeExitCode.InvalidArguments, result);
            Assert.Equal("contents", File.ReadAllText(file));
        }

        [Fact]
        public void PreservesLocalContentsWhenUpstreamRemovesFolder() {
            using var fixture = new PackageFixture();
            string oldPackage = CreatePackage(fixture, "old", "old");
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Other.txt"] = "other",
            });
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>());
            string folder = Path.Combine(destination, "Assets", "Example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder + ".meta", folderMeta);
            File.WriteAllText(Path.Combine(folder, "file.txt"), "old");
            File.WriteAllText(Path.Combine(folder, "file.txt.meta"), fileMeta);
            File.WriteAllText(Path.Combine(folder, "local.txt"), "local");

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            });

            Assert.Equal(0, result);
            Assert.Equal("local", File.ReadAllText(Path.Combine(folder, "local.txt")));
            Assert.Equal(folderMeta, File.ReadAllText(folder + ".meta"));
            Assert.False(File.Exists(Path.Combine(folder, "file.txt")));
        }

        [Fact]
        public void FailsSafelyOnUpstreamFolderMove() {
            using var fixture = new PackageFixture();
            string oldPackage = CreatePackage(fixture, "old", "old");
            string newPackage = CreatePackage(fixture, "new", "new", folderPath: "Assets/Renamed");
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>());
            string folder = Path.Combine(destination, "Assets", "Example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(folder + ".meta", folderMeta);
            File.WriteAllText(Path.Combine(folder, "file.txt"), "old");
            File.WriteAllText(Path.Combine(folder, "file.txt.meta"), fileMeta);
            File.WriteAllText(Path.Combine(folder, "local.txt"), "local");

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            });

            Assert.Equal((int)MergeExitCode.Conflict, result);
            Assert.Equal("local", File.ReadAllText(Path.Combine(folder, "local.txt")));
            Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "file.txt")));
            Assert.False(Directory.Exists(Path.Combine(destination, "Assets", "Renamed")));
        }

        private static string CreatePackage(PackageFixture fixture, string name, string content,
            bool includeFolderAsset = false, bool includeBroken = false, string folderPath = "Assets/Example") {
            string package = Path.Combine(fixture.Root, name + ".unitypackage");
            using var stream = File.Create(package);
            using var gzip = new GZipOutputStream(stream);
            using var tar = new TarOutputStream(gzip, Utils.utf8NoBOMEncoding);
            UnityPackagePacker.WriteFile(folderPath, $"{folderGuid}/pathname", tar);
            UnityPackagePacker.WriteFile(folderMeta, $"{folderGuid}/asset.meta", tar);
            UnityPackagePacker.WriteFile($"{folderPath}/file.txt", $"{fileGuid}/pathname", tar);
            UnityPackagePacker.WriteFile(fileMeta, $"{fileGuid}/asset.meta", tar);
            UnityPackagePacker.WriteFile(content, $"{fileGuid}/asset", tar);
            if (includeFolderAsset)
                UnityPackagePacker.WriteFile(string.Empty, $"{folderGuid}/asset", tar);
            if (includeBroken)
                UnityPackagePacker.WriteFile("Assets/Broken.txt", $"{brokenGuid}/pathname", tar);
            return package;
        }
    }
}
