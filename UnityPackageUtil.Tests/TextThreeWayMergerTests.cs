using System;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests;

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

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        Assert.True(result.IsClean);
        Assert.Empty(result.Conflicts);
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

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        Assert.False(result.IsClean);
        TextMergeConflict conflict = Assert.Single(result.Conflicts);
        Assert.Equal(2, conflict.BaseLine);
        Assert.Equal(2, conflict.LocalLine);
        Assert.Equal(2, conflict.UpstreamLine);
        Assert.Equal(new[] { "local" }, conflict.LocalLines);
        Assert.Equal(new[] { "upstream" }, conflict.UpstreamLines);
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

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        Assert.False(result.IsClean);
        Assert.Equal(2, result.Conflicts.Length);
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

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        Assert.Equal(2, result.Conflicts.Length);
        Assert.Contains("local-safe", File.ReadAllText(output));
    }

    [Fact]
    public void ProducesConflictForOverlappingInsertions() {
        using var fixture = new PackageFixture();
        string baseline = Write(fixture, "base.txt", "A\nB\n");
        string local = Write(fixture, "local.txt", "A\nLOCAL\nB\n");
        string upstream = Write(fixture, "upstream.txt", "A\nUPSTREAM\nB\n");
        string output = Path.Combine(fixture.Root, "conflicted.txt");

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        TextMergeConflict conflict = Assert.Single(result.Conflicts);
        Assert.Equal(2, conflict.BaseLine);
        Assert.Equal(new[] { "LOCAL" }, conflict.LocalLines);
        Assert.Equal(new[] { "UPSTREAM" }, conflict.UpstreamLines);
    }

    [Fact]
    public void PreservesCrlfWithoutChangingFinalNewline() {
        using var fixture = new PackageFixture();
        string baseline = Write(fixture, "base.txt", "one\r\ntwo\r\nthree");
        string local = Write(fixture, "local.txt", "LOCAL\r\ntwo\r\nthree");
        string upstream = Write(fixture, "upstream.txt", "one\r\ntwo\r\nUPSTREAM");
        string output = Path.Combine(fixture.Root, "merged.txt");

        TextMergeResult result = new TextThreeWayMerger().TryMerge(baseline, local, upstream, output);

        Assert.True(result.IsClean);
        Assert.Equal("LOCAL\r\ntwo\r\nUPSTREAM", File.ReadAllText(output));
    }

    static string Write(PackageFixture fixture, string name, string contents) {
        string path = Path.Combine(fixture.Root, name);
        File.WriteAllText(path, contents);
        return path;
    }

    static int Count(string value, string fragment) {
        int count = 0;
        int index = 0;
        while ((index = value.IndexOf(fragment, index, StringComparison.Ordinal)) >= 0) {
            count++;
            index += fragment.Length;
        }
        return count;
    }
}
