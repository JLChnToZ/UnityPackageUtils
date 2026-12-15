using System;
using System.Collections.Generic;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal sealed record MergeCommitOperation(string RelativePath, string? StagedPath, MergeAction Action, string? ExistingHash);

    internal sealed class MergeCommitPlan {
        public readonly List<MergeCommitOperation> operations = new();

        public void Add(string relativePath, string? stagedPath, MergeAction action, string? existingHash) {
            if (Path.IsPathRooted(relativePath) || relativePath.Length == 0 ||
                relativePath.StartsWith("/", StringComparison.Ordinal) ||
                relativePath.StartsWith("\\", StringComparison.Ordinal))
                throw new InvalidDataException($"Unsafe merge path: {relativePath}");
            int start = 0;
            for (int i = 0; i <= relativePath.Length; i++) {
                if (i < relativePath.Length && relativePath[i] != '/' && relativePath[i] != '\\') continue;
                int length = i - start;
                switch (length) {
                    case 0:
                    case 2 when relativePath[start] == '.' && relativePath[start + 1] == '.':
                        throw new InvalidDataException($"Unsafe merge path: {relativePath}");
                }
                start = i + 1;
            }
            operations.Add(new(relativePath, stagedPath, action, existingHash));
        }
    }
}
