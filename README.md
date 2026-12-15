# UnityPackageUtil

This is a simple command line tool to extract / inspect / pack UnityPackage files.

## Usage

```batch
UnityPackageUtil verb [args...] [sources]
```

Where supported verbs (sub commands) and arguments are:
- `pack`, `p`: Pack/Merge Unity package
  - `--icon`: Icon file, must be a PNG file
  - `-l`, `--level`: Compression level 0-9
  - `-r`, `--replace`: Replace existing files if conflict
  - `-k`, `--keep`: Keep existing files if conflict
  - `-o`, `--output`: Destination directory or Unity package
  - `-n`, `--dryrun`: Do not write to disk
  - `-f`, `--filter`: Glob pattern to filter files
- `extract`, `e`, `unpack`: Extract Unity package
  - `-r`, `--replace`: Replace existing files if conflict
  - `-k`, `--keep`: Keep existing files if conflict
  - `-o`, `--output`: Destination directory or Unity package
  - `-n`, `--dryrun`: Do not write to disk
  - `-f`, `--filter`: Glob pattern to filter files
  - `--skip-guid-probing`: Skip probing GUIDs in the project
- `merge`, `m`: Three-way merge an upstream update into a Unity project
  - Syntax: `merge <old.unitypackage> <new.unitypackage> <destination-project>`
  - `--unity-yaml-merge`: Path to UnityYAMLMerge for Unity YAML assets
  - `--keep-local`: Resolve conflicts and locally modified upstream deletions in favor of the destination
  - `--keep-upstream`: Resolve conflicts and locally modified upstream deletions in favor of the new package
  - `-n`, `--dryrun`: Analyze and stage the merge without changing the destination

Examples:

To extract a unitypackage to project folder:
```batch
> UnityPackageUtil e -o Path\To\Project .\Package1.unitypackage .\Package2.unitypackage
```

To pack a directory within a project to a unitypackage:
```batch
> UnityPackageUtil p -o Output.unitypackage Path\To\Project\Assets\Resources
```

To merge multiple unitypackages into one, but only for .cs files:
```batch
> UnityPackageUtil p -o Output.unitypackage -f **/*.cs -- .\Package1.unitypackage .\Package2.unitypackage
```

To add/change preview icon for a unitypackage, but without creating a copy:
```batch
> UnityPackageUtil p -o .\Fancy.unitypackage --icon Path\To\Icon.png .\Fancy.unitypackage
```

To import an upstream package update while retaining project changes:

```batch
> UnityPackageUtil merge .\Package-v1.unitypackage .\Package-v2.unitypackage Path\To\Project
```

If UnityYAMLMerge is available, provide its executable path explicitly:

```batch
> UnityPackageUtil merge --unity-yaml-merge "C:\Program Files\Unity\Editor\Data\Tools\UnityYAMLMerge.exe" .\Package-v1.unitypackage .\Package-v2.unitypackage Path\To\Project
```

The merge uses Unity GUIDs to match assets across package and path changes. Local-only
changes are retained, upstream-only changes are applied, and bilateral text changes
are automatically merged when their line ranges do not overlap, similar to a normal
Git three-way merge. This applies to C# and other likely-text files; Unity YAML still
uses `UnityYAMLMerge` when one is supplied.

Overlapping text conflicts report the asset path, old/local/upstream line locations,
and a Git-style block:

```text
Hunk 1: old line 12, local line 12, upstream line 12
  <<<<<<< LOCAL (line 12)
  local text
  =======
  upstream text
  >>>>>>> UPSTREAM (line 12)
```

In an interactive terminal, choose the local or upstream side, edit the temporary
conflict file with the system-configured text editor/IDE, or abort. When the editor
opens, save and close it, then press Enter at the terminal prompt to validate the
file. If all conflict markers were removed, merging continues with the edited text.
If markers remain, their line locations and the prompt are shown again. The
temporary conflict file is never copied to the project while it still contains
markers.

When console input/output is redirected, unresolved conflicts fail safely unless
`--keep-local` or `--keep-upstream` is supplied. Binary conflicts require an
explicit side choice and cannot be manually auto-merged by the built-in text
strategy.

An upstream deletion is applied automatically only when the destination copy is
unchanged. A locally modified deleted asset follows the same prompt/policy rules.
Folder records and their metadata are supported. To protect local contents, folders
removed upstream are retained, and upstream folder moves require manual resolution.
All merge work is staged in a temporary directory. The destination is not modified
until staging succeeds, and a failed commit restores overwritten files. `--dryrun`
performs inventory, merge, and validation but never starts the destination commit.

## Releases

Releases are built by the **Build and release** GitHub Actions workflow. Run it
manually from the Actions tab and provide a semantic version without the leading
`v` (for example, `1.2.0` or `1.2.0-beta.1`). The workflow runs the tests, embeds
the version in each executable, publishes platform binaries, creates the matching
`v1.2.0` tag, and creates a GitHub Release with the archives attached.

## Licesnse

[MIT](LICENSE)