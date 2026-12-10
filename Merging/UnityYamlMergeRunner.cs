using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    interface IExternalProcessRunner {
        int Run(string executable, IReadOnlyList<string> arguments, out string diagnostics);
    }

    sealed class ExternalProcessRunner : IExternalProcessRunner {
        public int Run(string executable, IReadOnlyList<string> arguments, out string diagnostics) {
            var startInfo = new ProcessStartInfo(executable) {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
            using var process = Process.Start(startInfo) ??
                throw new InvalidOperationException("Failed to start UnityYAMLMerge.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            diagnostics = string.Join(Environment.NewLine, new[] { stdout.Trim(), stderr.Trim() }).Trim();
            return process.ExitCode;
        }
    }

    sealed class UnityYamlMergeRunner {
        readonly string executable;
        readonly IExternalProcessRunner processRunner;

        public UnityYamlMergeRunner(string executable, IExternalProcessRunner? processRunner = null) {
            this.executable = Path.GetFullPath(executable);
            if (!File.Exists(this.executable))
                throw new FileNotFoundException("UnityYAMLMerge executable was not found.", this.executable);
            this.processRunner = processRunner ?? new ExternalProcessRunner();
        }

        public bool TryMerge(string basePath, string localPath, string upstreamPath, string outputPath, out string diagnostics) {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.Copy(localPath, outputPath, true);
            int exitCode = processRunner.Run(executable, new[] {
                "merge",
                "-p",
                basePath,
                localPath,
                upstreamPath,
                outputPath,
            }, out diagnostics);
            return exitCode == 0 && !ContainsConflictMarkers(outputPath);
        }

        static bool ContainsConflictMarkers(string path) {
            using var reader = File.OpenText(path);
            for (string? line; (line = reader.ReadLine()) != null;) {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("<<<<<<<", StringComparison.Ordinal) ||
                    trimmed.StartsWith("=======", StringComparison.Ordinal) ||
                    trimmed.StartsWith(">>>>>>>", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }
}
