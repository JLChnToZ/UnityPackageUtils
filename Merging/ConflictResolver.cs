using System;
using System.Diagnostics;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal interface IConflictResolver {
        public MergeChoice Resolve(string description, string? editablePath = null);
    }

    internal interface IConflictFileEditor {
        public bool TryOpen(string path, out string error);
    }

    internal interface IConflictInput {
        public bool IsInteractive { get; }
        public ConsoleKeyInfo ReadKey();
        public void WaitForEnter();
    }

    internal sealed class ConsoleConflictInput : IConflictInput {
        public bool IsInteractive => !Console.IsInputRedirected && !Console.IsOutputRedirected;
        public ConsoleKeyInfo ReadKey() => Console.ReadKey(true);
        public void WaitForEnter() {
            while (Console.ReadKey(true).Key != ConsoleKey.Enter) { }
        }
    }

    internal sealed class SystemConflictFileEditor : IConflictFileEditor {
        public bool TryOpen(string path, out string error) {
            try {
                var startInfo = new ProcessStartInfo(path) {
                    UseShellExecute = true,
                    Verb = "open",
                };
                using var process = Process.Start(startInfo);
                if (process != null && !process.HasExited) process.WaitForExit();
                error = string.Empty;
                return true;
            } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
                error = ex.Message;
                return false;
            }
        }
    }

    internal sealed class ConflictResolver : IConflictResolver {
        private readonly bool keepLocal;
        private readonly bool keepUpstream;
        private readonly IConflictFileEditor editor;
        private readonly IConflictInput input;
        private MergeChoice chooseAll = MergeChoice.None;

        public ConflictResolver(bool keepLocal, bool keepUpstream, IConflictFileEditor? editor = null,
            IConflictInput? input = null) {
            if (keepLocal && keepUpstream)
                throw new ArgumentException("--keep-local and --keep-upstream cannot be used together.");
            this.keepLocal = keepLocal;
            this.keepUpstream = keepUpstream;
            this.editor = editor ?? new SystemConflictFileEditor();
            this.input = input ?? new ConsoleConflictInput();
        }

        public MergeChoice Resolve(string description, string? editablePath = null) {
            if (keepLocal || chooseAll == MergeChoice.Local) return MergeChoice.Local;
            if (keepUpstream || chooseAll == MergeChoice.Upstream) return MergeChoice.Upstream;
            if (chooseAll == MergeChoice.Abort) return MergeChoice.Abort;
            if (!input.IsInteractive) return MergeChoice.None;

            Console.Error.WriteLine($"Conflict: {description}");
            bool canEdit = !string.IsNullOrEmpty(editablePath) && File.Exists(editablePath);
            Console.Error.Write(canEdit
                ? "Choose (L = Local, U = Upstream, Shift+L/U = all, E = edit, Q = abort): "
                : "Choose (L = Local, U = Upstream, Shift+L/U = all, Q = abort): ");
            while (true) {
                var key = input.ReadKey();
                switch (key.Key) {
                    case ConsoleKey.L:
                        Console.Error.WriteLine("L");
                        if (key.Modifiers.HasFlag(ConsoleModifiers.Shift)) chooseAll = MergeChoice.Local;
                        return MergeChoice.Local;
                    case ConsoleKey.U:
                        Console.Error.WriteLine("U");
                        if (key.Modifiers.HasFlag(ConsoleModifiers.Shift)) chooseAll = MergeChoice.Upstream;
                        return MergeChoice.Upstream;
                    case ConsoleKey.Q:
                    case ConsoleKey.Escape:
                        Console.Error.WriteLine("Q");
                        chooseAll = MergeChoice.Abort;
                        return MergeChoice.Abort;
                    case ConsoleKey.E:
                        if (!canEdit) continue;
                        Console.Error.WriteLine("E");
                        if (!editor.TryOpen(editablePath!, out string error)) {
                            Console.Error.WriteLine($"Failed to open conflict file in the configured editor: {error}");
                            Console.Error.Write("Choose another action (L/U/E/Q): ");
                            continue;
                        }
                        Console.Error.WriteLine($"Opened: {editablePath}");
                        Console.Error.Write("Save and close the file, then press Enter to validate and continue merging: ");
                        input.WaitForEnter();
                        Console.Error.WriteLine();
                        return MergeChoice.Edit;
                }
            }
        }
    }
}
