namespace Axiom.Runtime;

/// <summary>Selected packaged assets overlay the logical executable directory on reads.
/// Ordinary writes remain on disk. This is not a security sandbox.</summary>
public sealed class ReadOnlyResourceOverlay
{
    private readonly string _logicalRoot;
    private readonly string _resourceRoot;
    private static StringComparer Comparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public ReadOnlyResourceOverlay(string logicalRoot, string resourceRoot)
    {
        _logicalRoot = Path.GetFullPath(logicalRoot);
        _resourceRoot = Path.GetFullPath(resourceRoot);
    }

    private static string? RelativeInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? null : relative;
    }

    private string? Map(string logicalPath) => RelativeInside(_logicalRoot, logicalPath) is { } relative
        ? Path.Combine(_resourceRoot, relative) : null;

    // An embedded file shadows the whole external subtree at that logical name.
    private bool HasEmbeddedFileAncestor(string embeddedPath)
    {
        for (var parent = Path.GetDirectoryName(embeddedPath);
             parent is not null && RelativeInside(_resourceRoot, parent) is not null;
             parent = Path.GetDirectoryName(parent))
            if (File.Exists(parent)) return true;
        return false;
    }

    public bool IsEmbeddedFile(string logicalPath) => File.Exists(Map(logicalPath));

    public string ResolveReadPath(string logicalPath)
    {
        var embedded = Map(logicalPath);
        return embedded is not null && (File.Exists(embedded) || Directory.Exists(embedded) || HasEmbeddedFileAncestor(embedded)) ? embedded : logicalPath;
    }

    public string ResolveWritePath(string logicalPath, bool directory = false)
    {
        if (RelativeInside(_resourceRoot, logicalPath) is not null)
            throw new UnauthorizedAccessException("Встроенные ресурсы доступны только для чтения.");
        var embedded = Map(logicalPath);
        if (embedded is not null && (File.Exists(embedded) || HasEmbeddedFileAncestor(embedded) || (!directory && Directory.Exists(embedded))))
            throw new UnauthorizedAccessException("Встроенные ресурсы доступны только для чтения.");
        return logicalPath;
    }

    public long GetDirectorySize(string path, Action? checkCancellation = null)
    {
        long size = 0;
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.TryPop(out var current))
        {
            checkCancellation?.Invoke();
            foreach (var file in Enumerate(current, "*", directories: false))
            {
                checkCancellation?.Invoke();
                var resolved = ResolveReadPath(file);
                if ((File.GetAttributes(resolved) & FileAttributes.ReparsePoint) == 0)
                    size = checked(size + new FileInfo(resolved).Length);
            }
            foreach (var directory in Enumerate(current, "*", directories: true))
            {
                checkCancellation?.Invoke();
                if ((File.GetAttributes(ResolveReadPath(directory)) & FileAttributes.ReparsePoint) == 0)
                    pending.Push(directory);
            }
        }
        return size;
    }

    public IEnumerable<string> Enumerate(string logicalDirectory, string pattern, bool directories)
    {
        var seen = new HashSet<string>(Comparer);
        var embeddedDirectory = Map(logicalDirectory);
        if (embeddedDirectory is not null && (File.Exists(embeddedDirectory) || HasEmbeddedFileAncestor(embeddedDirectory))) yield break;
        if (Directory.Exists(embeddedDirectory))
        {
            foreach (var item in Entries(embeddedDirectory!, pattern, directories))
            {
                var logical = Path.Combine(logicalDirectory, Path.GetFileName(item));
                if (seen.Add(logical)) yield return logical;
            }
        }
        if (Directory.Exists(logicalDirectory) && (embeddedDirectory is null || !Directory.Exists(embeddedDirectory) || (File.GetAttributes(logicalDirectory) & FileAttributes.ReparsePoint) == 0))
        {
            foreach (var item in Entries(logicalDirectory, pattern, directories))
            {
                var mapped = Map(item);
                if ((directories && File.Exists(mapped)) || (!directories && Directory.Exists(mapped))) continue;
                if (seen.Add(item)) yield return item;
            }
        }
    }

    private static IEnumerable<string> Entries(string directory, string pattern, bool directories) =>
        directories ? Directory.EnumerateDirectories(directory, pattern) : Directory.EnumerateFiles(directory, pattern);
}
