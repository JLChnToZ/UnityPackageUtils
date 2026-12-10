using System.Collections.Generic;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class UnityPackageMergerTests {
        private static readonly Dictionary<string, string> old = new() {
            ["Assets/Thing.txt"] = "first\nsecond\nthird\n",
            ["Assets/Keep.txt"] = "keep\n",
        };

        [Fact]
        public void AppliesUpstreamOnlyChange() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Thing.txt"] = "first\nupstream\nthird\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.Equal("first\nupstream\nthird\n", File.ReadAllText(Path.Combine(destination, "Assets", "Thing.txt")));
        }

        [Fact]
        public void PreservesLocalOnlyChange() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", old);
            string destination = fixture.CreateProject("destination", old);
            File.WriteAllText(Path.Combine(destination, "Assets", "Thing.txt"), "first\nlocal\nthird\n");

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.Equal("first\nlocal\nthird\n", File.ReadAllText(Path.Combine(destination, "Assets", "Thing.txt")));
        }

        [Fact]
        public void MergesNonOverlappingTextChanges() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Thing.txt"] = "first\nsecond\nUPSTREAM\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);
            File.WriteAllText(Path.Combine(destination, "Assets", "Thing.txt"), "LOCAL\nsecond\nthird\n");

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.Equal("LOCAL\nsecond\nUPSTREAM\n", File.ReadAllText(Path.Combine(destination, "Assets", "Thing.txt")));
        }

        [Fact]
        public void FailsOverlappingConflictWithoutChangingDestination() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Thing.txt"] = "first\nupstream\nthird\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);
            string local = "first\nlocal\nthird\n";
            File.WriteAllText(Path.Combine(destination, "Assets", "Thing.txt"), local);

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal((int)MergeExitCode.Conflict, result);
            Assert.Equal(local, File.ReadAllText(Path.Combine(destination, "Assets", "Thing.txt")));
        }

        [Fact]
        public void KeepsModifiedDeletionOnlyWithExplicitPolicy() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);
            File.WriteAllText(Path.Combine(destination, "Assets", "Thing.txt"), "local\n");
            int defaultResult = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));
            Assert.Equal((int)MergeExitCode.Conflict, defaultResult);
            Assert.True(File.Exists(Path.Combine(destination, "Assets", "Thing.txt")));

            var upstreamOptions = Options(oldPackage, newPackage, destination);
            upstreamOptions.KeepUpstream = true;
            int upstreamResult = UnityPackageMerger.Merge(upstreamOptions);

            Assert.Equal(0, upstreamResult);
            Assert.False(File.Exists(Path.Combine(destination, "Assets", "Thing.txt")));
            Assert.False(File.Exists(Path.Combine(destination, "Assets", "Thing.txt.meta")));
        }

        [Fact]
        public void DryRunLeavesDestinationUnchanged() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Thing.txt"] = "upstream\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);
            var options = Options(oldPackage, newPackage, destination);
            options.DryRun = true;

            int result = UnityPackageMerger.Merge(options);

            Assert.Equal(0, result);
            Assert.Equal(old["Assets/Thing.txt"], File.ReadAllText(Path.Combine(destination, "Assets", "Thing.txt")));
        }

        [Fact]
        public void PreservesDestinationOnlyAsset() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", old);
            string destination = fixture.CreateProject("destination", new Dictionary<string, string>(old) {
                ["Assets/LocalOnly.txt"] = "local\n",
            });

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.Equal("local\n", File.ReadAllText(Path.Combine(destination, "Assets", "LocalOnly.txt")));
        }

        [Fact]
        public void MovesGuidWhenUpstreamRenamesAsset() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", new Dictionary<string, string> {
                ["Assets/Before.txt"] = "contents\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", new Dictionary<string, string> {
                ["Assets/Before.txt"] = "contents\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            string beforePath = Path.Combine(destination, "Assets", "Before.txt");
            string guid = File.ReadAllLines(beforePath + ".meta")[1]["guid: ".Length..].Trim();
            string renamedProject = fixture.CreateProject("renamed", new Dictionary<string, string> {
                ["Assets/After.txt"] = "contents\n",
                ["Assets/Keep.txt"] = "keep\n",
            });
            File.WriteAllText(Path.Combine(renamedProject, "Assets", "After.txt.meta"),
                $"fileFormatVersion: 2\nguid: {guid}\n");
            string newPackage = Path.Combine(fixture.Root, "new-moved.unitypackage");
            UnityPackagePacker.Pack(new PackOptions {
                sources = new[] { Path.Combine(renamedProject, "Assets") },
                Dest = newPackage,
                CompressLevel = 5,
                ReplaceAll = true,
            });

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.Equal("contents\n", File.ReadAllText(Path.Combine(destination, "Assets", "After.txt")));
            Assert.False(File.Exists(beforePath));
        }

        [Fact]
        public void DeletesUnchangedLocalAssetRemovedUpstream() {
            using var fixture = new PackageFixture();
            string oldPackage = fixture.CreatePackage("old", old);
            string newPackage = fixture.CreatePackage("new", new Dictionary<string, string> {
                ["Assets/Keep.txt"] = "keep\n",
            });
            string destination = fixture.CreateProject("destination", old);

            int result = UnityPackageMerger.Merge(Options(oldPackage, newPackage, destination));

            Assert.Equal(0, result);
            Assert.False(File.Exists(Path.Combine(destination, "Assets", "Thing.txt")));
            Assert.False(File.Exists(Path.Combine(destination, "Assets", "Thing.txt.meta")));
        }

        private static MergeOptions Options(string oldPackage, string newPackage, string destination) => new() {
            OldPackage = oldPackage,
            NewPackage = newPackage,
            Destination = destination,
        };
    }
}
