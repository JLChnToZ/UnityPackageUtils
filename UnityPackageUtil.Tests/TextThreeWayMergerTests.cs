using System;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class TextThreeWayMergerTests {
        [Fact]
        public void AutomaticallyMergesDisjointCSharpChanges() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.cs", """
            public class Player {
                public int Speed { get; set; }
                public int Health { get; set; }
            }
            """);
            string local = Write(fixture, "local.cs", """
            public class Player {
                public int Speed { get; private set; }
                public int Health { get; set; }
            }
            """);
            string upstream = Write(fixture, "upstream.cs", """
            public class Player {
                public int Speed { get; set; }
                public int Health { get; private set; }
            }
            """);
            string output = Path.Combine(fixture.Root, "merged.cs");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.True(result.IsClean);
            Assert.Empty(result.conflicts);
            Assert.Equal("""
            public class Player {
                public int Speed { get; private set; }
                public int Health { get; private set; }
            }
            """, File.ReadAllText(output));
        }

        [Fact]
        public void ProducesGitStyleBlockAndLocationsForSameLineConflict() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "one\nold\ntwo\n");
            string local = Write(fixture, "local.txt", "one\nlocal\ntwo\n");
            string upstream = Write(fixture, "upstream.txt", "one\nupstream\ntwo\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.False(result.IsClean);
            var conflict = Assert.Single(result.conflicts);
            Assert.Equal(2, conflict.baseLine);
            Assert.Equal(2, conflict.localLine);
            Assert.Equal(2, conflict.upstreamLine);
            Assert.Equal(new[] { "local" }, conflict.localLines);
            Assert.Equal(new[] { "upstream" }, conflict.upstreamLines);
            Assert.Equal("one\n<<<<<<< LOCAL (line 2)\nlocal\n=======\nupstream\n>>>>>>> UPSTREAM (line 2)\ntwo\n",
                File.ReadAllText(output));
        }

        [Fact]
        public void ProducesMultipleSeparateConflictHunks() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nbase1\nanchor\nbase2\nZ\n");
            string local = Write(fixture, "local.txt", "A\nlocal1\nanchor\nlocal2\nZ\n");
            string upstream = Write(fixture, "upstream.txt", "A\nupstream1\nanchor\nupstream2\nZ\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.False(result.IsClean);
            Assert.Equal(2, result.conflicts.Length);
            string contents = File.ReadAllText(output);
            Assert.Equal(2, Count(contents, "<<<<<<< LOCAL"));
        }

        [Fact]
        public void KeepsSafeChangesBetweenConflictHunks() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nbase1\nanchor1\nsafe\nanchor2\nbase2\nZ\n");
            string local = Write(fixture, "local.txt", "A\nlocal1\nanchor1\nlocal-safe\nanchor2\nlocal2\nZ\n");
            string upstream = Write(fixture, "upstream.txt", "A\nupstream1\nanchor1\nsafe\nanchor2\nupstream2\nZ\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.Equal(2, result.conflicts.Length);
            Assert.Contains("local-safe", File.ReadAllText(output));
        }

        [Fact]
        public void ProducesConflictForOverlappingInsertions() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nB\n");
            string local = Write(fixture, "local.txt", "A\nLOCAL\nB\n");
            string upstream = Write(fixture, "upstream.txt", "A\nUPSTREAM\nB\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            var conflict = Assert.Single(result.conflicts);
            Assert.Equal(2, conflict.baseLine);
            Assert.Equal(new[] { "LOCAL" }, conflict.localLines);
            Assert.Equal(new[] { "UPSTREAM" }, conflict.upstreamLines);
        }

        [Fact]
        public void MergesEquivalentChangesOnce() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nold\nB\n");
            string local = Write(fixture, "local.txt", "A\nshared\nB\n");
            string upstream = Write(fixture, "upstream.txt", "A\nshared\nB\n");
            string output = Path.Combine(fixture.Root, "merged.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.True(result.IsClean);
            Assert.Equal("A\nshared\nB\n", File.ReadAllText(output));
        }

        [Fact]
        public void ProducesConflictForDeletionVersusModification() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nold\nB\n");
            string local = Write(fixture, "local.txt", "A\nB\n");
            string upstream = Write(fixture, "upstream.txt", "A\nnew\nB\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            var conflict = Assert.Single(result.conflicts);
            Assert.Equal(2, conflict.baseLine);
            Assert.Empty(conflict.localLines);
            Assert.Equal(new[] { "new" }, conflict.upstreamLines);
            Assert.Equal("A\n<<<<<<< LOCAL (line 2)\n=======\nnew\n>>>>>>> UPSTREAM (line 2)\nB\n",
                File.ReadAllText(output));
        }

        [Fact]
        public void PreservesConflictAtEofAndFinalNewline() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "A\nold\n");
            string local = Write(fixture, "local.txt", "A\nlocal\n");
            string upstream = Write(fixture, "upstream.txt", "A\nupstream\n");
            string output = Path.Combine(fixture.Root, "conflicted.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.False(result.IsClean);
            Assert.Equal("A\n<<<<<<< LOCAL (line 2)\nlocal\n=======\nupstream\n" +
                ">>>>>>> UPSTREAM (line 2)\n", File.ReadAllText(output));
        }

        [Fact]
        public void HandlesFilesBeyondOldMatrixLimit() {
            using var fixture = new PackageFixture();
            string[] lines = new string[2100];
            for (int i = 0; i < lines.Length; i++) lines[i] = $"line {i}";
            string baseline = Write(fixture, "base.txt", string.Join("\n", lines));
            string[] localLines = (string[])lines.Clone();
            localLines[0] = "local first";
            string local = Write(fixture, "local.txt", string.Join("\n", localLines));
            string[] upstreamLines = (string[])lines.Clone();
            upstreamLines[^1] = "upstream last";
            string upstream = Write(fixture, "upstream.txt", string.Join("\n", upstreamLines));
            string output = Path.Combine(fixture.Root, "merged.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.True(result.IsClean);
            string[] merged = File.ReadAllLines(output);
            Assert.Equal("local first", merged[0]);
            Assert.Equal("upstream last", merged[^1]);
        }

        [Fact]
        public void PreservesCrlfWithoutChangingFinalNewline() {
            using var fixture = new PackageFixture();
            string baseline = Write(fixture, "base.txt", "one\r\ntwo\r\nthree");
            string local = Write(fixture, "local.txt", "LOCAL\r\ntwo\r\nthree");
            string upstream = Write(fixture, "upstream.txt", "one\r\ntwo\r\nUPSTREAM");
            string output = Path.Combine(fixture.Root, "merged.txt");

            var result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

            Assert.True(result.IsClean);
            Assert.Equal("LOCAL\r\ntwo\r\nUPSTREAM", File.ReadAllText(output));
        }

        private static string Write(PackageFixture fixture, string name, string contents) {
            string path = Path.Combine(fixture.Root, name);
            File.WriteAllText(path, contents);
            return path;
        }

        private static int Count(string value, string fragment) {
            int count = 0;
            int index = 0;
            while ((index = value.IndexOf(fragment, index, StringComparison.Ordinal)) >= 0) {
                count++;
                index += fragment.Length;
            }
            return count;
        }
    }
}
