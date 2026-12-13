using System;
using System.Collections.Generic;
using System.IO;
using DiffPlex;
using DiffPlex.Chunkers;
using DiffPlex.Model;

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
        public TextMergeResult(string outputPath, TextMergeConflict[] conflicts) {
            this.outputPath = outputPath;
            this.conflicts = conflicts;
        }

        public readonly string outputPath;
        public readonly TextMergeConflict[] conflicts;
        public bool IsClean => conflicts.Length == 0;
    }

    internal sealed class TextThreeWayMerger {
        private readonly IThreeWayDiffer differ;

        public TextThreeWayMerger() : this(ThreeWayDiffer.Instance) { }

        internal TextThreeWayMerger(IThreeWayDiffer differ) {
            this.differ = differ ?? throw new ArgumentNullException(nameof(differ));
        }

        public TextMergeResult TryMerge(string basePath, string localPath, string upstreamPath, string outputPath) {
            string baseline = File.ReadAllText(basePath);
            string localContents = File.ReadAllText(localPath);
            string upstreamContents = File.ReadAllText(upstreamPath);
            var result = differ.CreateMerge(baseline, localContents, upstreamContents, false, false, LineChunker.Instance);
            if (result.IsSuccessful == result.ConflictBlocks.Count > 0)
                throw new InvalidDataException("DiffPlex returned inconsistent three-way merge state.");
            var conflicts = BuildConflicts(result.ConflictBlocks);
            var outputLines = result.IsSuccessful ?
                CopyLines(result.MergedPieces, 0, result.MergedPieces.Count) :
                BuildConflictOutput(result);
            TrimChunkerFinalEmptyLine(outputLines);
            WriteLines(outputPath, outputLines, ReadNewline(localContents), localContents.EndsWith('\n'));
            return new TextMergeResult(outputPath, conflicts);
        }

        private static TextMergeConflict[] BuildConflicts(IList<ThreeWayConflictBlock> blocks) {
            var conflicts = new TextMergeConflict[blocks.Count];
            for (int i = 0; i < blocks.Count; i++) {
                var block = blocks[i];
                var original = block.OriginalBlock;
                conflicts[i] = new TextMergeConflict(
                    original.BaseStart + 1,
                    Math.Max(1, original.BaseCount),
                    original.OldStart + 1,
                    CopyLines(block.OldPieces),
                    original.NewStart + 1,
                    CopyLines(block.NewPieces));
            }
            return conflicts;
        }

        private static List<string> BuildConflictOutput(ThreeWayMergeResult result) {
            var output = new List<string>();
            var pieces = result.MergedPieces;
            int pieceIndex = 0;
            foreach (var block in result.ConflictBlocks) {
                if (block.MergedStart < pieceIndex || block.MergedStart >= pieces.Count ||
                    pieces[block.MergedStart] != "<<<<<<< old") {
                    throw new InvalidDataException("DiffPlex returned an invalid three-way conflict layout.");
                }
                for (; pieceIndex < block.MergedStart; pieceIndex++) output.Add(pieces[pieceIndex]);
                var original = block.OriginalBlock;
                output.Add($"<<<<<<< LOCAL (line {original.OldStart + 1})");
                output.AddRange(block.OldPieces);
                output.Add("=======");
                output.AddRange(block.NewPieces);
                output.Add($">>>>>>> UPSTREAM (line {original.NewStart + 1})");

                int conflictPieceCount = 4 + block.OldPieces.Count + block.BasePieces.Count +
                    block.NewPieces.Count;
                pieceIndex += conflictPieceCount;
                if (pieceIndex > pieces.Count || pieces[pieceIndex - 1] != ">>>>>>> new") {
                    throw new InvalidDataException("DiffPlex returned an invalid three-way conflict layout.");
                }
            }
            for (; pieceIndex < pieces.Count; pieceIndex++) output.Add(pieces[pieceIndex]);
            return output;
        }

        private static List<string> CopyLines(IReadOnlyList<string> lines, int start, int count) {
            var copy = new List<string>(count);
            for (int i = start; i < start + count; i++) copy.Add(lines[i]);
            return copy;
        }

        private static string[] CopyLines(IReadOnlyList<string> lines) {
            string[] copy = new string[lines.Count];
            for (int i = 0; i < lines.Count; i++) copy[i] = lines[i];
            return copy;
        }

        private static void TrimChunkerFinalEmptyLine(List<string> lines) {
            if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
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
    }
}
