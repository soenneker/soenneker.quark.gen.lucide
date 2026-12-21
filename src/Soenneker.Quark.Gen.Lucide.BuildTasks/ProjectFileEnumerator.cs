using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Threading;

namespace Soenneker.Quark.Gen.Lucide.BuildTasks;

internal static class ProjectFileEnumerator
{
    private static readonly HashSet<string> _excludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "node_modules", "packages", "TestResults", "coverage", "dist", "out", "output",
        ".git", ".hg", ".svn", ".vs", ".vscode", ".idea", ".cache", ".nuget", ".playwright", ".playwright-cli",
        "BenchmarkDotNet.Artifacts"
    };

    private static readonly EnumerationOptions _options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true
    };

    public static IEnumerable<string> EnumerateByExtension(string rootDirectory, string extension, CancellationToken cancellationToken = default) =>
        EnumerateByExtensions(rootDirectory, [extension], cancellationToken);

    public static IEnumerable<string> EnumerateByExtensions(string rootDirectory, string[] extensions, CancellationToken cancellationToken = default) =>
        Enumerate(rootDirectory, extensions, static (ref FileSystemEntry entry) => entry.ToFullPath(), cancellationToken);

    internal static IEnumerable<string?> EnumerateMetadata(string rootDirectory, string[] extensions,
        CancellationToken cancellationToken = default) =>
        Enumerate(rootDirectory, extensions, (ref FileSystemEntry entry) => MetadataEntry(rootDirectory, extensions, ref entry), cancellationToken);

    private static string? MetadataEntry(string root, string[] extensions, ref FileSystemEntry entry)
    {
        ReadOnlySpan<char> actual = Path.GetExtension(entry.FileName);
        string? extension = null;
        foreach (string candidate in extensions)
        {
            if (!actual.Equals(candidate, StringComparison.OrdinalIgnoreCase)) continue;
            extension = candidate;
            break;
        }
        if (extension is null) return null;

        int capacity = entry.Directory.Length + entry.FileName.Length + 1;
        Span<char> path = capacity <= 512 ? stackalloc char[capacity] : new char[capacity];
        if (!Path.TryJoin(entry.Directory, entry.FileName, path, out int written))
            throw new PathTooLongException();
        path = path[..written];
        if (IsExcludedProjectPath(path)) return null;

        if (path.StartsWith(root, StringComparison.Ordinal) && path.Length > root.Length && path[root.Length] == Path.DirectorySeparatorChar)
            path = path[(root.Length + 1)..];
        else
        {
            string relative = Path.GetRelativePath(root, path.ToString());
            if (relative.Length > path.Length) path = new char[relative.Length];
            relative.CopyTo(path);
            path = path[..relative.Length];
        }

        path.Replace('\\', '/');
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{extension}|{path}|{entry.Length}|{entry.LastWriteTimeUtc.UtcTicks}");
    }

    private static bool IsExcludedProjectPath(ReadOnlySpan<char> path)
    {
        return path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("/obj/", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<T> Enumerate<T>(string rootDirectory, string[] extensions, FileSystemEnumerable<T>.FindTransform transform,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(rootDirectory))
            yield break;

        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(rootDirectory);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // Filter before creating full paths, and reuse attributes supplied by the directory scan.
        var excluded = _excludedDirectoryNames.GetAlternateLookup<ReadOnlySpan<char>>();
        bool Include(ref FileSystemEntry entry)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsDirectory)
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    !excluded.Contains(entry.FileName) &&
                    !entry.FileName.StartsWith(".codex", StringComparison.OrdinalIgnoreCase))
                    pendingDirectories.Push(entry.ToFullPath());

                return false;
            }

            foreach (string extension in extensions)
            {
                if (entry.FileName.EndsWith(extension, comparison))
                    return true;
            }

            return false;
        }

        FileSystemEnumerable<T>.FindPredicate include = Include;
        while (pendingDirectories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IEnumerator<T> enumerator;
            try
            {
                var entries = new FileSystemEnumerable<T>(pendingDirectories.Pop(), transform, _options)
                {
                    ShouldIncludePredicate = include
                };
                enumerator = entries.GetEnumerator();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            using (enumerator)
            {
                while (TryMoveNext(enumerator))
                    yield return enumerator.Current;
            }
        }
    }

    private static bool TryMoveNext<T>(IEnumerator<T> enumerator)
    {
        try
        {
            return enumerator.MoveNext();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
