using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using CommandLine;
using DotNet.Globbing;

namespace JLChnToZ.UnityPackageUtil {
    internal class Options {
        public string[] sources = Array.Empty<string>();
        private string[] filters = Array.Empty<string>();
        private Glob[]? globs;

        [Value(0, MetaName = "source", Required = false, HelpText = "Source directory or Unity package")]
        public IEnumerable<string> Sources {
            get => sources;
            set => sources = CopyValues(value);
        }

        [Option('o', "output", Required = false, HelpText = "Destination directory or Unity package")]
        public string? Dest { get; set; }

        [Option('n', "dryrun", Required = false, HelpText = "Do not write to disk")]
        public bool DryRun { get; set; }

        [Option('f', "filter", Required = false, HelpText = "Glob pattern to filter files")]
        public IEnumerable<string> Filters {
            get => filters;
            set {
                filters = CopyValues(value);
                globs = null;
            }
        }

        [Option('r', "replace", Required = false, HelpText = "Replace existing files if conflict")]
        public bool ReplaceAll { get; set; }

        [Option('k', "keep", Required = false, HelpText = "Keep existing files if conflict")]
        public bool KeepAll { get; set; }

        public Glob[]? GlobFilters {
            get {
                if (globs == null && filters.Length > 0) {
                    globs = new Glob[filters.Length];
                    for (int i = 0; i < filters.Length; i++)
                        globs[i] = Glob.Parse(filters[i]);
                }
                return globs;
            }
        }

        public bool? CanReplace => DryRun ? false : ReplaceAll ? true : KeepAll ? false : null;

        private static string[] CopyValues(IEnumerable<string>? values) {
            switch (values) {
                case null:
                    return Array.Empty<string>();
                case ICollection<string> collection: {
                        string[] result = new string[collection.Count];
                        collection.CopyTo(result, 0);
                        return result;
                    }
            }
            var list = new List<string>();
            foreach (string value in values) list.Add(value);
            return list.ToArray();
        }
    }

    [Verb("pack", aliases: new[] { "p" }, HelpText = "Pack or merge Unity packages")]
    internal class PackOptions : Options {
        [Option("icon", Required = false, HelpText = "Icon file, must be a PNG file")]
        public string? Icon { get; set; }

        [Option('l', "level", Required = false, Default = 5, HelpText = "Compression level, 0-9")]
        public int CompressLevel { get; set; }
    }

    [Verb("extract", aliases: new[] { "e", "unpack" }, HelpText = "Extract Unity package")]
    internal class ExtractOptions : Options {
        [Option("skip-guid-probing", Required = false, HelpText = "Skip probing GUIDs in the project")]
        public bool SkipProbing { get; set; }
    }

    [Verb("merge", aliases: new[] { "m" }, HelpText = "Three-way merge Unity package versions into a destination project")]
    internal sealed class MergeOptions {
        [Value(0, MetaName = "old-package", Required = true, HelpText = "Old upstream Unity package")]
        public string OldPackage { get; set; } = string.Empty;

        [Value(1, MetaName = "new-package", Required = true, HelpText = "New upstream Unity package")]
        public string NewPackage { get; set; } = string.Empty;

        [Value(2, MetaName = "destination", Required = false, HelpText = "Destination Unity project")]
        public string Destination { get; set; } = string.Empty;

        [Option("unity-yaml-merge", Required = false, HelpText = "Path to UnityYAMLMerge executable")]
        public string? UnityYamlMerge { get; set; }

        [Option('n', "dryrun", Required = false, HelpText = "Analyze and stage the merge without changing the destination")]
        public bool DryRun { get; set; }

        [Option("keep-local", Required = false, HelpText = "Resolve ambiguous conflicts in favor of destination files")]
        public bool KeepLocal { get; set; }

        [Option("keep-upstream", Required = false, HelpText = "Resolve ambiguous conflicts in favor of the new upstream package")]
        public bool KeepUpstream { get; set; }
    }

    public static class Program {
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Options))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(PackOptions))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ExtractOptions))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(MergeOptions))]
        public static int Main(string[] args) => Parser.Default
            .ParseArguments<PackOptions, ExtractOptions, MergeOptions>(args)
            .MapResult(
                (Func<PackOptions, int>)UnityPackagePacker.Pack,
                (Func<ExtractOptions, int>)UnityPackageUnpacker.Extract,
                (Func<MergeOptions, int>)UnityPackageMerger.Merge,
                NotParsed
            );

        private static int NotParsed(IEnumerable<Error> errors) {
            foreach (var error in errors)
                if (error.Tag == ErrorType.HelpRequestedError ||
                    error.Tag == ErrorType.VersionRequestedError)
                    return 0;
            return -1;
        }
    }
}