using StartLauncher.Core;
using StartLauncher.Core.Generation;
using StartLauncher.Windows.ShellLink;

namespace StartLauncher.Windows.Regenerator;

/// <summary>One artifact that could not be written, renamed or deleted.</summary>
public sealed record RegenerationError(string Path, string Message);

/// <summary>Outcome of <see cref="Regenerator.Apply"/>.</summary>
public sealed class RegenerationResult
{
    /// <summary>Files created or rewritten (scripts, icons, links).</summary>
    public int Written { get; internal set; }
    /// <summary>Files that already matched and were left untouched.</summary>
    public int Unchanged { get; internal set; }
    /// <summary>Files and folders deleted because the plan does not contain them.</summary>
    public int Deleted { get; internal set; }
    /// <summary>Case-only renames performed (also counted in Written or Unchanged by their content check).</summary>
    public int Renamed { get; internal set; }
    public List<RegenerationError> Errors { get; } = new();
    public bool Success => Errors.Count == 0;

    public override string ToString() =>
        $"written={Written} unchanged={Unchanged} deleted={Deleted} renamed={Renamed} errors={Errors.Count}";
}

/// <summary>
/// Applies a <see cref="GenerationPlan"/> to the three owned folders (§7.3 step 2). Idempotent and stateless:
/// unchanged artifacts are not touched (byte compare for scripts/icons, descriptor compare for .lnk),
/// case-only renames are applied, everything else inside the owned folders is deleted. Per-artifact failures
/// are collected and the rest continues. Never logs to a file.
/// <para>
/// Callers must only pass a plan built from a successfully loaded library (§7.2). Runs synchronously on the
/// calling thread (STA or MTA); call it from a background thread to keep the UI responsive.
/// </para>
/// </summary>
public static class Regenerator
{
    public static RegenerationResult Apply(GenerationPlan plan, AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(paths);
        var result = new RegenerationResult();

        var dirs = new[] { paths.StartMenuOwnedDir, paths.ScriptsDir, paths.IconsDir }.Select(NormalizeDir).ToArray();
        // On-disk listing per owned dir: name (case-insensitive) → actual name, plus whether it is a directory.
        var listings = new Dictionary<string, Dictionary<string, (string Actual, bool IsDir)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            try
            {
                Directory.CreateDirectory(dir);
                listings[dir] = List(dir);
            }
            catch (Exception ex)
            {
                result.Errors.Add(new RegenerationError(dir, ex.Message));
                listings[dir] = new(StringComparer.OrdinalIgnoreCase);
            }
        }

        var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Scripts and icons first, so links never point at missing files (§7.3).
        foreach (var file in plan.Scripts.Concat(plan.Icons))
        {
            if (!desired.Add(Path.GetFullPath(file.FullPath))) continue;
            try { ApplyFile(file, listings, result); }
            catch (Exception ex) { result.Errors.Add(new RegenerationError(file.FullPath, ex.Message)); }
        }

        ApplyLinks(plan.Links.Where(l => desired.Add(Path.GetFullPath(l.FullPath))).ToList(), listings, result);

        // Delete everything else in the owned folders (files and subfolders).
        foreach (var dir in dirs)
        {
            foreach (var (_, (actual, isDir)) in listings[dir])
            {
                var full = Path.GetFullPath(Path.Combine(dir, actual));
                if (!isDir && desired.Contains(full)) continue;
                try
                {
                    if (isDir) DeleteDirectory(full);
                    else DeleteFile(full);
                    result.Deleted++;
                }
                catch (Exception ex)
                {
                    result.Errors.Add(new RegenerationError(full, ex.Message));
                }
            }
        }

        return result;
    }

    private static string NormalizeDir(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));

    private static Dictionary<string, (string Actual, bool IsDir)> List(string dir)
    {
        var map = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            map[info.Name] = (info.Name, (info.Attributes & FileAttributes.Directory) != 0);
        return map;
    }

    /// <summary>
    /// Ensures the artifact's file name exists on disk with exactly the desired case. Returns true if a file
    /// (any case) already exists at that path. A directory squatting on the name is removed.
    /// </summary>
    private static bool PrepareTarget(string fullPath, Dictionary<string, Dictionary<string, (string Actual, bool IsDir)>> listings,
        RegenerationResult result)
    {
        var dir = NormalizeDir(Path.GetDirectoryName(fullPath)!);
        var name = Path.GetFileName(fullPath);
        if (!listings.TryGetValue(dir, out var listing))
        {
            // Not inside an owned dir (should not happen with PlanBuilder output); check the disk directly.
            Directory.CreateDirectory(dir);
            return File.Exists(fullPath);
        }
        if (!listing.TryGetValue(name, out var entry)) return false;

        if (entry.IsDir)
        {
            DeleteDirectory(Path.Combine(dir, entry.Actual));
            result.Deleted++;
            listing.Remove(name);
            return false;
        }

        if (!string.Equals(entry.Actual, name, StringComparison.Ordinal))
        {
            // Case-only (or otherwise case-insensitively equal) rename: go through a temp name, because a
            // direct case-only move is a no-op on some file systems / APIs.
            var temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".renaming");
            File.Move(Path.Combine(dir, entry.Actual), temp);
            try
            {
                File.Move(temp, fullPath);
            }
            catch
            {
                try { File.Move(temp, Path.Combine(dir, entry.Actual)); } catch { /* best effort */ }
                throw;
            }
            listing[name] = (name, false);
            result.Renamed++;
        }
        return true;
    }

    private static void ApplyFile(FileArtifact file,
        Dictionary<string, Dictionary<string, (string Actual, bool IsDir)>> listings, RegenerationResult result)
    {
        var exists = PrepareTarget(file.FullPath, listings, result);
        if (exists && ContentEquals(file.FullPath, file.Content))
        {
            result.Unchanged++;
            return;
        }
        WriteAtomically(file.FullPath, file.Content);
        RecordCreated(file.FullPath, listings);
        result.Written++;
    }

    /// <summary>
    /// .lnk phase: fix name case (sequential), compare existing descriptors (parallel: reading through
    /// IShellLinkW costs ~0.5–1 ms per file, ShellLink is free-threaded), then rewrite the ones that differ.
    /// </summary>
    private static void ApplyLinks(List<LinkArtifact> links,
        Dictionary<string, Dictionary<string, (string Actual, bool IsDir)>> listings, RegenerationResult result)
    {
        var existing = new bool[links.Count];
        var failed = new bool[links.Count];
        for (int i = 0; i < links.Count; i++)
        {
            try { existing[i] = PrepareTarget(links[i].FullPath, listings, result); }
            catch (Exception ex)
            {
                failed[i] = true;
                result.Errors.Add(new RegenerationError(links[i].FullPath, ex.Message));
            }
        }

        var matches = new bool[links.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8) };
        Parallel.For(0, links.Count, options,
            () => (ShellLinkReader?)null,
            (i, _, reader) =>
            {
                if (!existing[i] || failed[i]) return reader;
                reader ??= new ShellLinkReader();
                try { matches[i] = links[i].Descriptor.Matches(reader.Read(links[i].FullPath)); }
                catch (Exception) { matches[i] = false; } // unreadable/corrupt .lnk: rewrite it
                return reader;
            },
            reader => reader?.Dispose());

        for (int i = 0; i < links.Count; i++)
        {
            if (failed[i]) continue;
            if (matches[i])
            {
                result.Unchanged++;
                continue;
            }
            var link = links[i];
            try
            {
                if (existing[i]) ClearReadOnly(link.FullPath);
                // Rewrite in place (same path) so pins referencing this file stay attached (§16 spike 2).
                ShellLinkFile.Write(link.FullPath, link.Descriptor);
                RecordCreated(link.FullPath, listings);
                result.Written++;
            }
            catch (Exception ex)
            {
                result.Errors.Add(new RegenerationError(link.FullPath, ex.Message));
            }
        }
    }

    private static void RecordCreated(string fullPath, Dictionary<string, Dictionary<string, (string Actual, bool IsDir)>> listings)
    {
        var dir = NormalizeDir(Path.GetDirectoryName(fullPath)!);
        if (listings.TryGetValue(dir, out var listing))
        {
            var name = Path.GetFileName(fullPath);
            listing[name] = (name, false);
        }
    }

    private static bool ContentEquals(string path, byte[] expected)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != expected.Length) return false;
        var actual = File.ReadAllBytes(path);
        return actual.AsSpan().SequenceEqual(expected);
    }

    /// <summary>Writes to a temp file in the same folder, then moves it over the target.</summary>
    private static void WriteAtomically(string path, byte[] content)
    {
        var dir = Path.GetDirectoryName(path)!;
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.None))
            {
                fs.Write(content);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) ClearReadOnly(path);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best effort; next run deletes it */ }
        }
    }

    private static void ClearReadOnly(string path)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
    }

    private static void DeleteFile(string path)
    {
        ClearReadOnly(path);
        File.Delete(path);
    }

    private static void DeleteDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            // Junction/symlink: remove the link itself, never the target's contents.
            info.Delete();
            return;
        }
        foreach (var child in info.EnumerateFileSystemInfos())
        {
            if ((child.Attributes & FileAttributes.Directory) != 0) DeleteDirectory(child.FullName);
            else DeleteFile(child.FullName);
        }
        if ((info.Attributes & FileAttributes.ReadOnly) != 0) info.Attributes &= ~FileAttributes.ReadOnly;
        info.Delete();
    }
}
