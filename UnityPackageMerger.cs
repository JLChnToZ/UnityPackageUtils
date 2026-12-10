using System;
using System.Collections.Generic;
using System.IO;

namespace JLChnToZ.UnityPackageUtil {
    internal static class UnityPackageMerger {
        public static int Merge(MergeOptions options) => Merge(options, null);

        internal static int Merge(MergeOptions options, IConflictResolver? resolverOverride) {
            MergeResult result = new();
            if (options.KeepLocal && options.KeepUpstream) {
                result.AddIssue("--keep-local and --keep-upstream cannot be used together.", MergeExitCode.InvalidArguments);
                return Report(result);
            }
            try {
                options.OldPackage = Path.GetFullPath(options.OldPackage);
                options.NewPackage = Path.GetFullPath(options.NewPackage);
                options.Destination = Path.GetFullPath(options.Destination);
                using var session = new MergeSession();
                var oldInventory = MergeInventoryBuilder.FromPackage(options.OldPackage, session.oldRoot);
                var newInventory = MergeInventoryBuilder.FromPackage(options.NewPackage, session.newRoot);
                var localInventory = MergeInventoryBuilder.FromProject(options.Destination);
                var resolver = resolverOverride ?? new ConflictResolver(options.KeepLocal, options.KeepUpstream);
                var yamlRunner = string.IsNullOrWhiteSpace(options.UnityYamlMerge)
                    ? null
                    : new UnityYamlMergeRunner(options.UnityYamlMerge);
                var plan = new MergeCommitPlan();
                var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var processedGuids = new HashSet<Guid>();
                var textMerger = new TextThreeWayMerger();
                bool aborted = false;
                PlanInventory(oldInventory, oldInventory, newInventory, localInventory, session, resolver,
                    yamlRunner, textMerger, plan, touched, processedGuids, result, ref aborted);
                PlanInventory(newInventory, oldInventory, newInventory, localInventory, session, resolver,
                    yamlRunner, textMerger, plan, touched, processedGuids, result, ref aborted);
                PlanInventory(localInventory, oldInventory, newInventory, localInventory, session, resolver,
                    yamlRunner, textMerger, plan, touched, processedGuids, result, ref aborted);
                if (result.HasConflicts || aborted) return Report(result);
                if (options.DryRun) {
                    Console.WriteLine($"Dry run complete: {CountChangedOperations(plan)} destination operation(s) staged; no files changed.");
                    return Report(result);
                }
                MergeCommitter.Preflight(options.Destination, plan);
                MergeCommitter.Commit(options.Destination, plan, session);
                Console.WriteLine($"Merged {CountChangedOperations(plan)} destination file operation(s).");
                return Report(result);
            } catch (InvalidDataException ex) {
                result.AddIssue(ex.Message, MergeExitCode.InvalidArguments);
            } catch (ArgumentException ex) {
                result.AddIssue(ex.Message, MergeExitCode.InvalidArguments);
            } catch (FileNotFoundException ex) {
                result.AddIssue(ex.Message, MergeExitCode.InvalidArguments);
            } catch (IOException ex) {
                result.AddIssue(ex.Message, MergeExitCode.OperationFailed);
            } catch (UnauthorizedAccessException ex) {
                result.AddIssue(ex.Message, MergeExitCode.OperationFailed);
            }
            return Report(result);
        }

        private static void PlanInventory(MergeInventory inventory, MergeInventory oldInventory,
            MergeInventory newInventory, MergeInventory localInventory, MergeSession session,
            IConflictResolver resolver, UnityYamlMergeRunner? yamlRunner, TextThreeWayMerger textMerger,
            MergeCommitPlan plan,
            HashSet<string> touched, HashSet<Guid> processedGuids, MergeResult result,
            ref bool aborted) {
            foreach (var guid in inventory.Guids) {
                if (aborted || !processedGuids.Add(guid)) continue;
                oldInventory.TryGet(guid, out var oldAsset);
                newInventory.TryGet(guid, out var newAsset);
                localInventory.TryGet(guid, out var localAsset);
                PlanAsset(guid, oldAsset, newAsset, localAsset, localInventory, session, resolver,
                    yamlRunner, textMerger, plan, touched, result, out aborted);
            }
        }

        private static int CountChangedOperations(MergeCommitPlan plan) {
            int count = 0;
            foreach (var operation in plan.operations)
                if (operation.Action != MergeAction.Unchanged) count++;
            return count;
        }

        private static bool PlanAsset(Guid guid, MergeAsset? oldAsset, MergeAsset? newAsset, MergeAsset? localAsset,
            MergeInventory localInventory, MergeSession session, IConflictResolver resolver,
            UnityYamlMergeRunner? yamlRunner, TextThreeWayMerger textMerger, MergeCommitPlan plan,
            HashSet<string> touched,
            MergeResult result, out bool aborted) {
            aborted = false;
            string identity = $"{guid:N} ({newAsset?.path ?? oldAsset?.path ?? localAsset?.path ?? "unknown"})";
            if (oldAsset == null && newAsset == null) return true;
            if (localAsset != null && Directory.Exists(localAsset.assetPath)) {
                if (newAsset == null) {
                    result.AddMessage($"Preserved destination folder {localAsset.path}; its contents may include local files.");
                    return true;
                }
                if (!string.Equals(localAsset.path, newAsset.path, StringComparison.OrdinalIgnoreCase) &&
                    (oldAsset == null || !string.Equals(oldAsset.path, newAsset.path, StringComparison.OrdinalIgnoreCase))) {
                    result.AddIssue($"{identity}: upstream folder moves require manual resolution to protect local files.", MergeExitCode.Conflict);
                    return false;
                }
            }
            if (newAsset == null) {
                if (localAsset == null) return true;
                if (oldAsset != null && AssetsEqual(oldAsset, localAsset)) {
                    AddDeletion(plan, touched, localAsset.path, localInventory, result);
                    return true;
                }
                var choice = resolver.Resolve($"{identity}: upstream deleted the asset, but it was changed or added locally");
                if (choice == MergeChoice.Local) return true;
                if (choice == MergeChoice.Upstream) {
                    AddDeletion(plan, touched, localAsset.path, localInventory, result);
                    return true;
                }
                aborted = choice == MergeChoice.Abort;
                result.AddIssue($"{identity}: locally modified upstream deletion is unresolved.", MergeExitCode.Conflict);
                return false;
            }

            if (localAsset == null && oldAsset != null) {
                if (AssetsEqual(oldAsset, newAsset)) return true;
                var choice = resolver.Resolve($"{identity}: the asset was deleted locally but changed upstream");
                if (choice == MergeChoice.Local) return true;
                if (choice != MergeChoice.Upstream) {
                    aborted = choice == MergeChoice.Abort;
                    result.AddIssue($"{identity}: local deletion versus upstream modification is unresolved.", MergeExitCode.Conflict);
                    return false;
                }
            }

            if (oldAsset == null && localAsset != null && !AssetsEqual(localAsset, newAsset)) {
                var choice = resolver.Resolve($"{identity}: both the destination and new upstream package added the same GUID");
                if (choice == MergeChoice.None || choice == MergeChoice.Abort) {
                    aborted = choice == MergeChoice.Abort;
                    result.AddIssue($"{identity}: conflicting additions are unresolved.", MergeExitCode.Conflict);
                    return false;
                }
                var selected = choice == MergeChoice.Local ? localAsset : newAsset;
                string outputPath = choice == MergeChoice.Local ? localAsset.path : newAsset.path;
                StageSelectedPair(guid, outputPath, selected.assetPath, selected.metaPath, localAsset, localInventory,
                    session, plan, touched);
                return true;
            }

            if (!TryMergePath(oldAsset?.path, newAsset.path, localAsset?.path, identity, resolver, result, out string targetPath, out aborted))
                return false;
            if (localInventory.TryGetPath(targetPath, out var owner) && owner != guid) {
                var choice = resolver.Resolve($"{identity}: target path '{targetPath}' belongs to another destination GUID {owner:N}");
                if (choice == MergeChoice.None || choice == MergeChoice.Abort) {
                    aborted = choice == MergeChoice.Abort;
                    result.AddIssue($"{identity}: path collision at '{targetPath}' is unresolved.", MergeExitCode.Conflict);
                    return false;
                }
                if (choice == MergeChoice.Local) return true;
            }

            string resultFolder = Path.Combine(session.resultRoot, guid.ToString("N"));
            string assetOutput = Path.Combine(resultFolder, Path.GetFileName(targetPath));
            string metaOutput = assetOutput + ".meta";
            Directory.CreateDirectory(Path.GetDirectoryName(assetOutput)!);
            string? chosenAsset = MergeContent(oldAsset?.assetPath, localAsset?.assetPath, newAsset.assetPath,
                assetOutput, identity + " content", resolver, yamlRunner, textMerger, result, out aborted);
            if (aborted || chosenAsset == null) return false;
            if (MergeFileComparer.AreEqual(chosenAsset, assetOutput)) chosenAsset = assetOutput;
            string? chosenMeta = MergeContent(oldAsset?.metaPath, localAsset?.metaPath, newAsset.metaPath,
                metaOutput, identity + " metadata", resolver, yamlRunner, textMerger, result, out aborted);
            if (aborted || chosenMeta == null) return false;
            StageFinalPair(targetPath, chosenAsset, chosenMeta, localAsset, localInventory, plan, touched);
            result.AddMessage($"{targetPath} ({guid:N})");
            return true;
        }

        private static bool TryMergePath(string? baseline, string upstream, string? local, string identity,
            IConflictResolver resolver, MergeResult result, out string path, out bool aborted) {
            aborted = false;
            if (local == null || string.Equals(baseline, local, StringComparison.OrdinalIgnoreCase)) {
                path = upstream;
                return true;
            }
            if (string.Equals(baseline, upstream, StringComparison.OrdinalIgnoreCase) ||
                local.Equals(upstream, StringComparison.OrdinalIgnoreCase)) {
                path = local;
                return true;
            }
            var choice = resolver.Resolve($"{identity}: both destination and upstream changed the path ({local} vs {upstream})");
            if (choice == MergeChoice.Local) {
                path = local;
                return true;
            }
            if (choice == MergeChoice.Upstream) {
                path = upstream;
                return true;
            }
            aborted = choice == MergeChoice.Abort;
            path = string.Empty;
            result.AddIssue($"{identity}: conflicting paths are unresolved.", MergeExitCode.Conflict);
            return false;
        }

        private static string? MergeContent(string? baseline, string? local, string upstream, string output,
            string description, IConflictResolver resolver, UnityYamlMergeRunner? yamlRunner,
            TextThreeWayMerger textMerger, MergeResult result, out bool aborted) {
            aborted = false;
            if (local == null) {
                CopyAsset(upstream, output);
                return output;
            }
            if (MergeAssetsEqual(local, upstream)) {
                CopyAsset(local, output);
                return output;
            }
            if (baseline != null && MergeAssetsEqual(baseline, local)) {
                CopyAsset(upstream, output);
                return output;
            }
            if (baseline != null && MergeAssetsEqual(baseline, upstream)) {
                CopyAsset(local, output);
                return output;
            }

            if (baseline != null && File.Exists(baseline) && File.Exists(local) && File.Exists(upstream)) {
                if (yamlRunner != null && MergeFileComparer.IsUnityYaml(baseline) &&
                    MergeFileComparer.IsUnityYaml(local) && MergeFileComparer.IsUnityYaml(upstream)) {
                    if (yamlRunner.TryMerge(baseline, local, upstream, output, out string? diagnostics))
                        return output;
                    if (!string.IsNullOrWhiteSpace(diagnostics))
                        result.AddMessage($"UnityYAMLMerge reported: {diagnostics}");
                } else if (MergeFileComparer.IsLikelyText(baseline) && MergeFileComparer.IsLikelyText(local) &&
                    MergeFileComparer.IsLikelyText(upstream)) {
                    var textResult = textMerger.TryMerge(baseline, local, upstream, output);
                    if (textResult.IsClean) return output;
                    if (!textResult.wasTooLarge) ReportTextConflicts(description, textResult);
                    string? resolved = ResolveTextConflict(local, upstream, output, textResult, description,
                        resolver, result, out aborted);
                    if (resolved != null || aborted) return resolved;
                    return null;
                }
            }

            var choice = resolver.Resolve($"{description}: both destination and upstream changed the same content");
            if (choice == MergeChoice.Local) {
                CopyAsset(local, output);
                return output;
            }
            if (choice == MergeChoice.Upstream) {
                CopyAsset(upstream, output);
                return output;
            }
            aborted = choice == MergeChoice.Abort;
            result.AddIssue($"{description}: overlapping or binary content changes are unresolved.", MergeExitCode.Conflict);
            return null;
        }

        private static string? ResolveTextConflict(string local, string upstream, string output,
            TextMergeResult textResult, string description, IConflictResolver resolver,
            MergeResult result, out bool aborted) {
            aborted = false;
            if (textResult.wasTooLarge)
                result.AddMessage($"{description}: text is too large for the bounded automatic merge; manual choice required.");
            while (true) {
                var choice = resolver.Resolve(
                    $"{description}: both destination and upstream changed the same text",
                    textResult.wasTooLarge ? null : output);
                if (choice == MergeChoice.Edit) {
                    if (!ReportRemainingConflictMarkers(output)) {
                        Console.Error.WriteLine($"Resolved {description}; continuing with the edited file.");
                        return output;
                    }
                    continue;
                }
                if (choice == MergeChoice.Local) {
                    CopyAsset(local, output);
                    return output;
                }
                if (choice == MergeChoice.Upstream) {
                    CopyAsset(upstream, output);
                    return output;
                }
                aborted = choice == MergeChoice.Abort;
                result.AddIssue($"{description}: text changes are unresolved.", MergeExitCode.Conflict);
                return null;
            }
        }

        private static void ReportTextConflicts(string description, TextMergeResult textResult) {
            const int maxHunks = 20;
            const int maxLinesPerSide = 40;
            Console.Error.WriteLine($"Text conflicts in {description} ({textResult.conflicts.Length} hunk(s)):");
            int count = Math.Min(textResult.conflicts.Length, maxHunks);
            for (int i = 0; i < count; i++) {
                var conflict = textResult.conflicts[i];
                Console.Error.WriteLine(
                    $"  Hunk {i + 1}: old line {conflict.baseLine}, " +
                    $"local line {conflict.localLine}, upstream line {conflict.upstreamLine}");
                Console.Error.WriteLine($"    <<<<<<< LOCAL (line {conflict.localLine})");
                PrintConflictLines(conflict.localLines, maxLinesPerSide);
                Console.Error.WriteLine("    =======");
                PrintConflictLines(conflict.upstreamLines, maxLinesPerSide);
                Console.Error.WriteLine($"    >>>>>>> UPSTREAM (line {conflict.upstreamLine})");
            }
            if (count < textResult.conflicts.Length)
                Console.Error.WriteLine($"  ... {textResult.conflicts.Length - count} additional hunk(s) omitted.");
            Console.Error.WriteLine($"  Staged conflict file: {textResult.outputPath}");
        }

        private static void PrintConflictLines(string[] lines, int maximum) {
            int count = Math.Min(lines.Length, maximum);
            for (int i = 0; i < count; i++) Console.Error.WriteLine($"    {lines[i]}");
            if (count < lines.Length) Console.Error.WriteLine($"    ... {lines.Length - count} line(s) omitted.");
        }

        private static bool ReportRemainingConflictMarkers(string path) {
            const int maxLocations = 20;
            using var reader = File.OpenText(path);
            int count = 0;
            int lineNumber = 0;
            for (string? line; (line = reader.ReadLine()) != null;) {
                lineNumber++;
                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("<<<<<<<", StringComparison.Ordinal) ||
                    trimmed.StartsWith("=======", StringComparison.Ordinal) ||
                    trimmed.StartsWith(">>>>>>>", StringComparison.Ordinal)) {
                    if (count == 0)
                        Console.Error.WriteLine($"The edited file still contains conflict markers: {path}");
                    if (count < maxLocations)
                        Console.Error.WriteLine($"  line {lineNumber}: {trimmed}");
                    count++;
                }
            }
            if (count > maxLocations)
                Console.Error.WriteLine($"  ... {count - maxLocations} additional marker(s).");
            return count > 0;
        }

        private static void StageSelectedPair(Guid guid, string path, string asset, string meta, MergeAsset? local,
            MergeInventory localInventory, MergeSession session, MergeCommitPlan plan, HashSet<string> touched) {
            string folder = Path.Combine(session.resultRoot, guid.ToString("N"));
            Directory.CreateDirectory(folder);
            string assetOutput = Path.Combine(folder, Path.GetFileName(path));
            string metaOutput = assetOutput + ".meta";
            CopyAsset(asset, assetOutput);
            CopyAsset(meta, metaOutput);
            StageFinalPair(path, assetOutput, metaOutput, local, localInventory, plan, touched);
        }

        private static void StageFinalPair(string path, string stagedAsset, string stagedMeta, MergeAsset? local,
            MergeInventory localInventory, MergeCommitPlan plan, HashSet<string> touched) {
            if (local != null && !string.Equals(local.path, path, StringComparison.OrdinalIgnoreCase)) {
                AddDeletion(plan, touched, local.path, localInventory, null);
            }
            AddFileOperation(path, stagedAsset, plan, touched, localInventory);
            AddFileOperation($"{path}.meta", stagedMeta, plan, touched, localInventory);
        }

        private static void AddDeletion(MergeCommitPlan plan, HashSet<string> touched, string path,
            MergeInventory localInventory, MergeResult? result) {
            AddDeleteOperation(path, plan, touched, localInventory);
            AddDeleteOperation($"{path}.meta", plan, touched, localInventory);
            result?.AddMessage($"Deleted {path}");
        }

        private static void AddDeleteOperation(string path, MergeCommitPlan plan, HashSet<string> touched,
            MergeInventory localInventory) {
            if (!touched.Add(path)) return;
            bool isMeta = path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);
            string assetPath = isMeta ? path[..^5] : path;
            if (!localInventory.TryGetPath(assetPath, out var guid) ||
                !localInventory.TryGet(guid, out var asset)) {
                return;
            }
            string? hash = MergeFileComparer.Fingerprint(isMeta ? asset!.metaPath : asset!.assetPath);
            plan.Add(path, null, MergeAction.Deleted, hash);
        }

        private static void AddFileOperation(string path, string staged, MergeCommitPlan plan,
            HashSet<string> touched, MergeInventory localInventory) {
            if (!touched.Add(path)) return;
            bool isMeta = path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);
            string assetPath = isMeta ? path[..^5] : path;
            MergeAsset? existingAsset = null;
            if (localInventory.TryGetPath(assetPath, out var guid))
                localInventory.TryGet(guid, out existingAsset);
            if (existingAsset != null && isMeta &&
                MergeFileComparer.AreEqual(existingAsset.metaPath, staged)) return;
            if (existingAsset != null && !isMeta &&
                MergeAssetsEqual(existingAsset.assetPath, staged)) return;
            string? existingHash = existingAsset == null
                ? null
                : MergeFileComparer.Fingerprint(isMeta ? existingAsset.metaPath : existingAsset.assetPath);
            plan.Add(path, staged, existingAsset == null ? MergeAction.Added : MergeAction.Modified, existingHash);
        }

        private static bool AssetsEqual(MergeAsset left, MergeAsset right) =>
            string.Equals(left.path, right.path, StringComparison.OrdinalIgnoreCase) &&
            MergeAssetsEqual(left.assetPath, right.assetPath) &&
            MergeAssetsEqual(left.metaPath, right.metaPath);

        private static bool MergeAssetsEqual(string? left, string? right) {
            if (left == null || right == null) return left == right;
            bool leftDirectory = Directory.Exists(left);
            bool rightDirectory = Directory.Exists(right);
            if (leftDirectory || rightDirectory) return leftDirectory == rightDirectory;
            return MergeFileComparer.AreEqual(left, right);
        }

        private static void CopyAsset(string source, string output) {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            if (Directory.Exists(source)) {
                Directory.CreateDirectory(output);
            } else {
                File.Copy(source, output, true);
            }
        }

        private static int Report(MergeResult result) {
            foreach (string message in result.Messages) Console.WriteLine(message);
            foreach (string issue in result.Issues) Console.Error.WriteLine(issue);
            if (result.Issues.Count == 0) Console.WriteLine("Merge completed successfully.");
            return (int)result.ExitCode;
        }
    }
}
