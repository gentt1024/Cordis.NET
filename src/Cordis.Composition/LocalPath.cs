namespace Cordis.Composition;

internal static class LocalPath
{
    internal static bool Same(string left, string right)
    {
        if (left == right)
            return true;
        if (!OperatingSystem.IsWindows() || !string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
            !Path.Exists(left) || !Path.Exists(right))
            return false;

        // Check each spelling against the directory that owns it. An NTFS directory or UNC
        // server can contain distinct case variants even when its parent is case-insensitive.
        var first = new DirectoryInfo(left);
        var second = new DirectoryInfo(right);
        while (first.Parent is { } parent && second.Parent is { } otherParent)
        {
            if (first.Name != second.Name && parent
                    .EnumerateFileSystemInfos()
                    .Count(entry => string.Equals(entry.Name, first.Name, StringComparison.OrdinalIgnoreCase)) != 1)
                return false;
            first = parent;
            second = otherParent;
        }

        // Drive letters are case-insensitive. Keep the server/share spelling for UNC roots.
        return first.FullName == second.FullName || (first.FullName.Length == 3 && first.FullName[1] == ':');
    }
}
