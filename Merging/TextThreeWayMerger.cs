using System;
using System.Collections.Generic;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal sealed class TextMergeConflict {
        public TextMergeConflict(int baseLine, int baseCount, int localLine, string[] localLines,
            int upstreamLine, string[] upstreamLines) {
            this.baseLine = baseLine;
            this.baseCount = baseCount;
            this.localLine = localLine;
            this.localLines = localLines;
            this.upstreamLine = upstreamLine;
            this.upstreamLines = upstreamLines;
        }

        public readonly int baseLine;
        public readonly int baseCount;
        public readonly int localLine;
        public readonly string[] localLines;
        public readonly int upstreamLine;
        public readonly string[] upstreamLines;
    }

    internal sealed class TextMergeResult {
        public TextMergeResult(string outputPath, bool wasTooLarge, TextMergeConflict[] conflicts) {
            this.outputPath = outputPath;
            this.wasTooLarge = wasTooLarge;
            this.conflicts = conflicts;
        }

        public readonly string outputPath;
        public readonly bool wasTooLarge;
        public readonly TextMergeConflict[] conflicts;
        public bool IsClean => !wasTooLarge && conflicts.Length == 0;
    }

    internal sealed class TextThreeWayMerger {
        private sealed record Change(int Start, int Count, string[] Lines, bool IsLocal);
        private sealed record ConflictRange(int Start, int End);

        private readonly List<Change> allChanges = new();
        private readonly List<Change> acceptedChanges = new();
        private readonly List<ConflictRange> conflictRanges = new();
        private readonly List<TextMergeConflict> conflicts = new();
        private readonly List<string> outputLines = new();
        private readonly List<string> sideLines = new();
        private readonly List<string> replacementLines = new();
        private bool[] conflictedChanges = Array.Empty<bool>();
        private bool[] suppressedChanges = Array.Empty<bool>();

        public TextMergeResult TryMerge(string basePath, string localPath, string upstreamPath, string outputPath) {
            string[] baseline = File.ReadAllLines(basePath);
            string[] localLines = File.ReadAllLines(localPath);
            string[] upstreamLines = File.ReadAllLines(upstreamPath);
            const int maxMatrixCells = 4_000_000;
            if ((long)(baseline.Length + 1) * (localLines.Length + 1) > maxMatrixCells ||
                (long)(baseline.Length + 1) * (upstreamLines.Length + 1) > maxMatrixCells)
                return new TextMergeResult(outputPath, true, Array.Empty<TextMergeConflict>());
            allChanges.Clear();
            FindChanges(baseline, localLines, true, allChanges);
            FindChanges(baseline, upstreamLines, false, allChanges);
            allChanges.Sort(CompareChanges);

            if (conflictedChanges.Length < allChanges.Count)
                Array.Resize(ref conflictedChanges, allChanges.Count);
            Array.Clear(conflictedChanges, 0, allChanges.Count);
            if (suppressedChanges.Length < allChanges.Count)
                Array.Resize(ref suppressedChanges, allChanges.Count);
            Array.Clear(suppressedChanges, 0, allChanges.Count);

            for (int i = 0; i < allChanges.Count; i++) {
                var current = allChanges[i];
                for (int j = i + 1; j < allChanges.Count; j++) {
                    var other = allChanges[j];
                    if (current.Start + current.Count < other.Start) break;
                    if (current.IsLocal == other.IsLocal || !Overlaps(current, other)) continue;
                    if (ChangesEquivalent(current, other)) continue;
                    conflictedChanges[i] = true;
                    conflictedChanges[j] = true;
                }
            }

            BuildConflictRanges();
            acceptedChanges.Clear();
            for (int i = 0; i < allChanges.Count; i++) {
                var current = allChanges[i];
                if (suppressedChanges[i]) continue;
                if (!ContainsEquivalent(acceptedChanges, current)) {
                    acceptedChanges.Add(current);
                }
            }

            acceptedChanges.Sort(CompareChanges);
            outputLines.Clear();
            int baseIndex = 0;
            int changeIndex = 0;
            int conflictIndex = 0;
            conflicts.Clear();
            while (changeIndex < acceptedChanges.Count || conflictIndex < conflictRanges.Count) {
                bool nextIsConflict = conflictIndex < conflictRanges.Count &&
                    (changeIndex >= acceptedChanges.Count ||
                    conflictRanges[conflictIndex].Start <= acceptedChanges[changeIndex].Start);
                if (nextIsConflict) {
                    var range = conflictRanges[conflictIndex++];
                    for (; baseIndex < range.Start; baseIndex++) outputLines.Add(baseline[baseIndex]);
                    BuildConflict(baseline, range);
                    baseIndex = range.End;
                } else {
                    var change = acceptedChanges[changeIndex++];
                    if (change.Start < baseIndex) continue;
                    for (; baseIndex < change.Start; baseIndex++) outputLines.Add(baseline[baseIndex]);
                    foreach (string line in change.Lines) outputLines.Add(line);
                    baseIndex = change.Start + change.Count;
                }
            }
            for (; baseIndex < baseline.Length; baseIndex++) outputLines.Add(baseline[baseIndex]);
            string localContents = File.ReadAllText(localPath);
            WriteLines(outputPath, outputLines, ReadNewline(localContents), localContents.EndsWith('\n'));
            return new TextMergeResult(outputPath, false, conflicts.ToArray());
        }

        private void BuildConflictRanges() {
            conflictRanges.Clear();
            for (int i = 0; i < allChanges.Count; i++) {
                if (!conflictedChanges[i]) continue;
                int start = allChanges[i].Start;
                int end = start + allChanges[i].Count;
                int j = i + 1;
                while (j < allChanges.Count) {
                    if (!conflictedChanges[j]) {
                        j++;
                        continue;
                    }
                    var next = allChanges[j];
                    if (next.Start > end) break;
                    if (next.Start + next.Count > end) end = next.Start + next.Count;
                    conflictedChanges[j] = false;
                    j++;
                }
                conflictedChanges[i] = false;
                conflictRanges.Add(new(start, end));
            }
            for (int i = 0; i < allChanges.Count; i++) {
                var change = allChanges[i];
                for (int j = 0; j < conflictRanges.Count; j++) {
                    var range = conflictRanges[j];
                    if (RangesTouch(change.Start, change.Start + change.Count, range.Start, range.End)) {
                        suppressedChanges[i] = true;
                        break;
                    }
                }
            }
        }

        private void BuildConflict(string[] baseline, ConflictRange range) {
            int localLine = GetLineAtBaseRange(range.Start, true);
            int upstreamLine = GetLineAtBaseRange(range.Start, false);
            string[] localBlock = BuildSideLines(baseline, range, true);
            string[] upstreamBlock = BuildSideLines(baseline, range, false);
            conflicts.Add(new(
                range.Start + 1,
                Math.Max(1, range.End - range.Start),
                localLine,
                localBlock,
                upstreamLine,
                upstreamBlock));
            outputLines.Add($"<<<<<<< LOCAL (line {localLine})");
            foreach (string line in localBlock) outputLines.Add(line);
            outputLines.Add("=======");
            foreach (string line in upstreamBlock) outputLines.Add(line);
            outputLines.Add($">>>>>>> UPSTREAM (line {upstreamLine})");
        }

        private string[] BuildSideLines(string[] baseline, ConflictRange range, bool isLocal) {
            sideLines.Clear();
            int baseIndex = range.Start;
            foreach (var change in allChanges) {
                if (change.IsLocal != isLocal || !RangesTouch(
                    change.Start, change.Start + change.Count, range.Start, range.End))
                    continue;
                if (change.Start < baseIndex) continue;
                for (; baseIndex < change.Start && baseIndex < range.End; baseIndex++)
                    sideLines.Add(baseline[baseIndex]);
                foreach (string line in change.Lines) sideLines.Add(line);
                baseIndex = Math.Max(baseIndex, change.Start + change.Count);
            }
            for (; baseIndex < range.End; baseIndex++) sideLines.Add(baseline[baseIndex]);
            return sideLines.ToArray();
        }

        private int GetLineAtBaseRange(int baseLine, bool isLocal) {
            int delta = 0;
            foreach (var change in allChanges) {
                if (change.IsLocal != isLocal || change.Start >= baseLine) continue;
                if (change.Start + change.Count > baseLine) break;
                delta += change.Lines.Length - change.Count;
            }
            return baseLine + delta + 1;
        }

        private static int CompareChanges(Change left, Change right) {
            int start = left.Start.CompareTo(right.Start);
            return start != 0 ? start : (left.Start + left.Count).CompareTo(right.Start + right.Count);
        }

        private static bool ContainsEquivalent(List<Change> changes, Change candidate) {
            foreach (var change in changes)
                if (ChangesEquivalent(change, candidate)) return true;
            return false;
        }

        private static bool ChangesEquivalent(Change left, Change right) {
            if (left.Start != right.Start || left.Count != right.Count ||
                left.Lines.Length != right.Lines.Length)
                return false;
            for (int i = 0; i < left.Lines.Length; i++)
                if (!string.Equals(left.Lines[i], right.Lines[i], StringComparison.Ordinal))
                    return false;
            return true;
        }

        private static string ReadNewline(string contents) {
            int newline = contents.IndexOf('\n');
            return newline > 0 && contents[newline - 1] == '\r' ? "\r\n" : "\n";
        }

        private static void WriteLines(string path, IReadOnlyList<string> lines, string newline, bool finalNewline) {
            string contents = string.Join(newline, lines);
            if (finalNewline && lines.Count > 0) contents += newline;
            File.WriteAllText(path, contents, Utils.utf8NoBOMEncoding);
        }

        private static bool Overlaps(Change left, Change right) {
            if (left.Count == 0 && right.Count == 0) return left.Start == right.Start;
            if (left.Count == 0) return left.Start > right.Start && left.Start < right.Start + right.Count;
            if (right.Count == 0) return right.Start > left.Start && right.Start < left.Start + left.Count;
            return left.Start < right.Start + right.Count && right.Start < left.Start + left.Count;
        }

        private static bool RangesTouch(int leftStart, int leftEnd, int rightStart, int rightEnd) {
            if (leftStart == leftEnd && rightStart == rightEnd)
                return leftStart == rightStart;
            if (leftStart == leftEnd)
                return leftStart >= rightStart && leftStart <= rightEnd;
            if (rightStart == rightEnd)
                return rightStart >= leftStart && rightStart <= leftEnd;
            return leftStart <= rightEnd && rightStart <= leftEnd;
        }

        private void FindChanges(string[] baseline, string[] changed, bool isLocal, List<Change> result) {
            int[,] lcs = new int[baseline.Length + 1, changed.Length + 1];
            for (int i = baseline.Length - 1; i >= 0; i--)
                for (int j = changed.Length - 1; j >= 0; j--)
                    lcs[i, j] = baseline[i] == changed[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

            int baseIndex = 0;
            int changedIndex = 0;
            while (baseIndex < baseline.Length || changedIndex < changed.Length) {
                if (baseIndex < baseline.Length && changedIndex < changed.Length &&
                    baseline[baseIndex] == changed[changedIndex]) {
                    baseIndex++;
                    changedIndex++;
                    continue;
                }
                int start = baseIndex;
                replacementLines.Clear();
                while ((baseIndex < baseline.Length || changedIndex < changed.Length) &&
                    !(baseIndex < baseline.Length && changedIndex < changed.Length &&
                    baseline[baseIndex] == changed[changedIndex])) {
                    if (baseIndex < baseline.Length && (changedIndex >= changed.Length ||
                        lcs[baseIndex + 1, changedIndex] >= lcs[baseIndex, changedIndex + 1])) {
                        baseIndex++;
                    } else {
                        replacementLines.Add(changed[changedIndex++]);
                    }
                }
                result.Add(new(start, baseIndex - start, replacementLines.ToArray(), isLocal));
            }
        }
    }
}
