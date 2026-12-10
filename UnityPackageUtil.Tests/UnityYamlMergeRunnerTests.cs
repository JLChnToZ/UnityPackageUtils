using System;
using System.Collections.Generic;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class UnityYamlMergeRunnerTests {
        [Fact]
        public void InvokesUnityYamlMergeWithSafeArgumentList() {
            using var fixture = new PackageFixture();
            string executable = Path.Combine(fixture.Root, "UnityYAMLMerge.exe");
            string baseline = Path.Combine(fixture.Root, "base.asset");
            string local = Path.Combine(fixture.Root, "local.asset");
            string upstream = Path.Combine(fixture.Root, "upstream.asset");
            string output = Path.Combine(fixture.Root, "output.asset");
            File.WriteAllText(executable, string.Empty);
            File.WriteAllText(baseline, "%YAML 1.1\nbase\n");
            File.WriteAllText(local, "%YAML 1.1\nlocal\n");
            File.WriteAllText(upstream, "%YAML 1.1\nupstream\n");
            var process = new RecordingProcessRunner("%YAML 1.1\nmerged\n", 0);
            var merger = new UnityYamlMergeRunner(executable, process);

            bool result = merger.TryMerge(baseline, local, upstream, output, out string diagnostics);

            Assert.True(result);
            Assert.Empty(diagnostics);
            Assert.Equal(new[] { "merge", "-p", baseline, local, upstream, output }, process.Arguments);
            Assert.Equal("%YAML 1.1\nmerged\n", File.ReadAllText(output));
        }

        [Fact]
        public void RejectsConflictMarkersFromSuccessfulProcess() {
            using var fixture = new PackageFixture();
            string executable = Path.Combine(fixture.Root, "UnityYAMLMerge.exe");
            string baseline = Path.Combine(fixture.Root, "base.meta");
            string local = Path.Combine(fixture.Root, "local.meta");
            string upstream = Path.Combine(fixture.Root, "upstream.meta");
            string output = Path.Combine(fixture.Root, "output.meta");
            File.WriteAllText(executable, string.Empty);
            File.WriteAllText(baseline, "fileFormatVersion: 2\n");
            File.WriteAllText(local, "fileFormatVersion: 2\n");
            File.WriteAllText(upstream, "fileFormatVersion: 2\n");
            var process = new RecordingProcessRunner("<<<<<<< local\n=======\n>>>>>>> upstream\n", 0);
            var merger = new UnityYamlMergeRunner(executable, process);

            bool result = merger.TryMerge(baseline, local, upstream, output, out _);

            Assert.False(result);
        }

        [Fact]
        public void DetectsUnityYamlByHeaderAndNotPlainText() {
            using var fixture = new PackageFixture();
            string yaml = Path.Combine(fixture.Root, "scene.unity");
            string plain = Path.Combine(fixture.Root, "readme.txt");
            File.WriteAllText(yaml, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            File.WriteAllText(plain, "plain text\n");

            Assert.True(MergeFileComparer.IsUnityYaml(yaml));
            Assert.False(MergeFileComparer.IsUnityYaml(plain));
        }

        private sealed class RecordingProcessRunner : IExternalProcessRunner {
            private readonly string output;
            private readonly int exitCode;

            public RecordingProcessRunner(string output, int exitCode) {
                this.output = output;
                this.exitCode = exitCode;
            }

            public IReadOnlyList<string> Arguments { get; private set; } = Array.Empty<string>();

            public int Run(string executable, IReadOnlyList<string> arguments, out string diagnostics) {
                Arguments = new List<string>(arguments);
                File.WriteAllText(arguments[^1], output);
                diagnostics = string.Empty;
                return exitCode;
            }
        }
    }
}
