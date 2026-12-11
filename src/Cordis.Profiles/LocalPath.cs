using Cordis.Loading;

namespace Cordis.Application;

internal static class LocalPath
{
    internal static bool SameSource(string left, string right) =>
        Same(left, right, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());

    internal static bool SameFeed(string left, string right) => Same(left, right, OperatingSystem.IsWindows());

    private static bool Same(string left, string right, bool checkCaseAliases)
    {
        if (left == right)
            return true;
        if (!checkCaseAliases || !string.Equals(left, right, StringComparison.OrdinalIgnoreCase) ||
            !Path.Exists(left) || !Path.Exists(right))
            return false;

        // Disambiguate each component on the actual volume. Case-sensitive directories can
        // contain two distinct entries even when another component is case-insensitive.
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
