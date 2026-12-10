using System;
using System.Collections.Generic;

namespace JLChnToZ.UnityPackageUtil {
    internal sealed class MergeResult {
        private readonly List<string> issues = new();
        private readonly List<string> messages = new();

        public MergeExitCode ExitCode { get; private set; }
        public bool HasConflicts => ExitCode == MergeExitCode.Conflict;
        public IReadOnlyList<string> Issues => issues;
        public IReadOnlyList<string> Messages => messages;

        public void AddIssue(string message, MergeExitCode exitCode = MergeExitCode.OperationFailed) {
            issues.Add(message);
            ExitCode = (MergeExitCode)Math.Max((int)ExitCode, (int)exitCode);
        }

        public void AddMessage(string message) => messages.Add(message);
    }
}
