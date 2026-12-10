using System;
using System.IO;
using JLChnToZ.UnityPackageUtil;
using Xunit;

namespace UnityPackageUtil.Tests {
    public sealed class MergeCommitterTests {
        [Fact]
        public void DetectsDestinationChangeBeforeCommit() {
            using var fixture = new PackageFixture();
            string destination = fixture.CreateProject("destination", new System.Collections.Generic.Dictionary<string, string> {
                ["Assets/Thing.txt"] = "old\n",
            });
            string target = Path.Combine(destination, "Assets", "Thing.txt");
            var plan = new MergeCommitPlan();
            plan.Add("Assets/Thing.txt", target, MergeAction.Modified, MergeFileComparer.Hash(target));
            File.WriteAllText(target, "changed\n");

            Assert.Throws<IOException>(() => MergeCommitter.Preflight(destination, plan));
        }

        [Fact]
        public void RestoresAllFilesWhenCommitFails() {
            using var fixture = new PackageFixture();
            string destination = fixture.CreateProject("destination", new System.Collections.Generic.Dictionary<string, string> {
                ["Assets/One.txt"] = "one\n",
                ["Assets/Two.txt"] = "two\n",
            });
            using var session = new MergeSession();
            string stagedOne = Path.Combine(session.resultRoot, "one");
            string stagedTwo = Path.Combine(session.resultRoot, "two");
            File.WriteAllText(stagedOne, "ONE\n");
            File.WriteAllText(stagedTwo, "TWO\n");
            string one = Path.Combine(destination, "Assets", "One.txt");
            string two = Path.Combine(destination, "Assets", "Two.txt");
            var plan = new MergeCommitPlan();
            plan.Add("Assets/One.txt", stagedOne, MergeAction.Modified, MergeFileComparer.Hash(one));
            plan.Add("Assets/Two.txt", stagedTwo, MergeAction.Modified, MergeFileComparer.Hash(two));

            Assert.Throws<InvalidOperationException>(() => MergeCommitter.Commit(
                destination, plan, session, (index, _) => {
                    if (index == 1) throw new InvalidOperationException("Simulated failure");
                }));
            Assert.Equal("one\n", File.ReadAllText(one));
            Assert.Equal("two\n", File.ReadAllText(two));
        }

        [Fact]
        public void RollbackPreservesFilesInExistingDirectory() {
            using var fixture = new PackageFixture();
            string destination = fixture.CreateProject("destination", new System.Collections.Generic.Dictionary<string, string>());
            string folder = Path.Combine(destination, "Assets", "Example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "local.txt"), "local");
            using var session = new MergeSession();
            string stagedFolder = Path.Combine(session.resultRoot, "folder");
            Directory.CreateDirectory(stagedFolder);
            string stagedFile = Path.Combine(session.resultRoot, "file");
            File.WriteAllText(stagedFile, "new");
            var plan = new MergeCommitPlan();
            plan.Add("Assets/Example", stagedFolder, MergeAction.Modified, MergeFileComparer.Fingerprint(folder));
            plan.Add("Assets/new.txt", stagedFile, MergeAction.Added, null);

            Assert.Throws<InvalidOperationException>(() => MergeCommitter.Commit(
                destination, plan, session, (index, _) => {
                    if (index == 1) throw new InvalidOperationException("Simulated failure");
                }));

            Assert.Equal("local", File.ReadAllText(Path.Combine(folder, "local.txt")));
            Assert.False(File.Exists(Path.Combine(destination, "Assets", "new.txt")));
        }
    }
}
