using System;
using System.Collections.Generic;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    [Collection("Console")]
    public sealed class TextConflictEditorTests {
        [Fact]
        public void ResolverUsesEditorOnlyInInteractiveMode() {
            using var fixture = new PackageFixture();
            string path = Path.Combine(fixture.Root, "conflicted.cs");
            File.WriteAllText(path, "<<<<<<< LOCAL\nlocal\n=======\nupstream\n>>>>>>> UPSTREAM\n");
            var editor = new ReplacingEditor("resolved\n");
            var input = new KeyInput(ConsoleKey.E, ConsoleKey.Enter);
            var resolver = new ConflictResolver(false, false, editor, input);

            var choice = resolver.Resolve("conflict", path);

            Assert.Equal(MergeChoice.Edit, choice);
            Assert.Equal(path, editor.OpenedPath);
            Assert.Equal("resolved\n", File.ReadAllText(path));
            Assert.Equal(1, input.EnterWaitCount);
        }

        [Fact]
        public void ResolverDoesNotOfferEditorWhenRedirected() {
            using var fixture = new PackageFixture();
            string path = Path.Combine(fixture.Root, "conflicted.cs");
            File.WriteAllText(path, "<<<<<<< LOCAL\n");
            var editor = new ReplacingEditor("resolved\n");
            var resolver = new ConflictResolver(false, false, editor, new KeyInput(isInteractive: false));

            var choice = resolver.Resolve("conflict", path);

            Assert.Equal(MergeChoice.None, choice);
            Assert.Null(editor.OpenedPath);
        }

        [Fact]
        public void EditedContentContinuesMergeWithoutCommittingMarkers() {
            using var fixture = new PackageFixture();
            var oldAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 1;\n}\n" };
            var newAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 2;\n}\n" };
            string oldPackage = fixture.CreatePackage("old", oldAssets);
            string newPackage = fixture.CreatePackage("new", newAssets);
            string destination = fixture.CreateProject("destination", oldAssets);
            File.WriteAllText(Path.Combine(destination, "Assets", "Test.cs"), "class Test {\n  int Value = 3;\n}\n");
            var editor = new ReplacingEditor("class Test {\n  int Value = 4;\n}\n");
            var resolver = new ConflictResolver(false, false, editor,
                new KeyInput(ConsoleKey.E, ConsoleKey.Enter));

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            }, resolver);

            Assert.Equal(0, result);
            Assert.Equal("class Test {\n  int Value = 4;\n}\n",
                File.ReadAllText(Path.Combine(destination, "Assets", "Test.cs")));
            Assert.NotNull(editor.OpenedPath);
            Assert.EndsWith(".cs", editor.OpenedPath, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void UnresolvedEditCanBeRetriedOrReplacedByPolicy() {
            using var fixture = new PackageFixture();
            var oldAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 1;\n}\n" };
            var newAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 2;\n}\n" };
            string oldPackage = fixture.CreatePackage("old", oldAssets);
            string newPackage = fixture.CreatePackage("new", newAssets);
            string destination = fixture.CreateProject("destination", oldAssets);
            string local = "class Test {\n  int Value = 3;\n}\n";
            File.WriteAllText(Path.Combine(destination, "Assets", "Test.cs"), local);
            var editor = new NoOpEditor();
            var resolver = new ConflictResolver(false, false, editor,
                new KeyInput(ConsoleKey.E, ConsoleKey.Enter, ConsoleKey.U));

            int result = UnityPackageMerger.Merge(new MergeOptions {
                OldPackage = oldPackage,
                NewPackage = newPackage,
                Destination = destination,
            }, resolver);

            Assert.Equal(0, result);
            Assert.Equal(newAssets["Assets/Test.cs"],
                File.ReadAllText(Path.Combine(destination, "Assets", "Test.cs")));
            Assert.Equal(1, editor.OpenCount);
        }

        [Fact]
        public void EditorLaunchFailureCanChooseAnotherAction() {
            using var fixture = new PackageFixture();
            string path = Path.Combine(fixture.Root, "conflicted.cs");
            File.WriteAllText(path, "<<<<<<< LOCAL\n");
            var editor = new FailingEditor();
            var resolver = new ConflictResolver(false, false, editor,
                new KeyInput(ConsoleKey.E, ConsoleKey.L));

            Assert.Equal(MergeChoice.Local, resolver.Resolve("conflict", path));
        }

        [Fact]
        public void PromptsToSaveCloseAndPressEnterBeforeValidation() {
            using var fixture = new PackageFixture();
            string path = Path.Combine(fixture.Root, "conflicted.cs");
            File.WriteAllText(path, "<<<<<<< LOCAL\n");
            var editor = new ReplacingEditor("resolved\n");
            var input = new KeyInput(ConsoleKey.E, ConsoleKey.Enter);
            var resolver = new ConflictResolver(false, false, editor, input);
            var originalError = Console.Error;
            using var writer = new StringWriter();
            try {
                Console.SetError(writer);
                Assert.Equal(MergeChoice.Edit, resolver.Resolve("conflict", path));
            } finally {
                Console.SetError(originalError);
            }

            Assert.Contains("Save and close the file, then press Enter to validate and continue merging",
                writer.ToString());
            Assert.Equal(1, input.EnterWaitCount);
        }

        [Fact]
        public void PrintsAssetLineLocationsAndGitStyleConflictBlocks() {
            using var fixture = new PackageFixture();
            var oldAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 1;\n}\n" };
            var newAssets = new Dictionary<string, string> { ["Assets/Test.cs"] = "class Test {\n  int Value = 2;\n}\n" };
            string oldPackage = fixture.CreatePackage("old", oldAssets);
            string newPackage = fixture.CreatePackage("new", newAssets);
            string destination = fixture.CreateProject("destination", oldAssets);
            string local = "class Test {\n  int Value = 3;\n}\n";
            File.WriteAllText(Path.Combine(destination, "Assets", "Test.cs"), local);
            var originalError = Console.Error;
            using var writer = new StringWriter();
            try {
                Console.SetError(writer);
                int result = UnityPackageMerger.Merge(new MergeOptions {
                    OldPackage = oldPackage,
                    NewPackage = newPackage,
                    Destination = destination,
                });
                Assert.Equal((int)MergeExitCode.Conflict, result);
            } finally {
                Console.SetError(originalError);
            }

            string diagnostics = writer.ToString();
            Assert.Contains("Assets/Test.cs", diagnostics);
            Assert.Contains("Hunk 1:", diagnostics);
            Assert.Contains("local line 2", diagnostics);
            Assert.Contains("upstream line 2", diagnostics);
            Assert.Contains("<<<<<<< LOCAL", diagnostics);
            Assert.Contains(">>>>>>> UPSTREAM", diagnostics);
            Assert.Contains("Staged conflict file:", diagnostics);
            Assert.Equal(local, File.ReadAllText(Path.Combine(destination, "Assets", "Test.cs")));
        }

        private sealed class ReplacingEditor : IConflictFileEditor {
            private readonly string contents;

            public ReplacingEditor(string contents) {
                this.contents = contents;
            }

            public string? OpenedPath { get; private set; }

            public bool TryOpen(string path, out string error) {
                OpenedPath = path;
                File.WriteAllText(path, contents);
                error = string.Empty;
                return true;
            }
        }

        private sealed class NoOpEditor : IConflictFileEditor {
            public int OpenCount { get; private set; }

            public bool TryOpen(string path, out string error) {
                OpenCount++;
                error = string.Empty;
                return true;
            }
        }

        private sealed class FailingEditor : IConflictFileEditor {
            public bool TryOpen(string path, out string error) {
                error = "No configured editor";
                return false;
            }
        }

        private sealed class KeyInput : IConflictInput {
            private readonly ConsoleKeyInfo[] keys = Array.Empty<ConsoleKeyInfo>();
            private int index;

            public KeyInput(params ConsoleKey[] keys) {
                IsInteractive = true;
                this.keys = new ConsoleKeyInfo[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                    this.keys[i] = new ConsoleKeyInfo('\0', keys[i], false, false, false);
            }

            public KeyInput(bool isInteractive) {
                IsInteractive = isInteractive;
            }

            public bool IsInteractive { get; }
            public int EnterWaitCount { get; private set; }

            public ConsoleKeyInfo ReadKey() =>
                index < keys.Length ? keys[index++] : throw new InvalidOperationException("No key was configured.");

            public void WaitForEnter() {
                EnterWaitCount++;
                if (ReadKey().Key != ConsoleKey.Enter)
                    throw new InvalidOperationException("Enter was not configured after opening the editor.");
            }
        }
    }

    [CollectionDefinition("Console", DisableParallelization = true)]
    public sealed class ConsoleCollection { }
}
