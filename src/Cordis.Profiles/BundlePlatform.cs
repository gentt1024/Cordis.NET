using Cordis.Loading;

namespace Cordis.Application;

internal sealed class UnsupportedBundlePlatformException(string message) : PlatformNotSupportedException(message);

internal static class BundlePlatform
{
    internal static void Assert(object? declaration)
    {
        if (declaration is not IReadOnlyList<object?> { Count: > 0 } platforms ||
            platforms.Any(value => value is not ("aix" or "android" or "darwin" or "freebsd" or "haiku" or
                "linux" or "openbsd" or "sunos" or "win32" or "cygwin" or "netbsd" or "wsl")))
            throw new FormatException("dsh.bundle.platforms must be a nonempty list of Node platform names or wsl.");
        var host = OperatingSystem.IsWindows() ? "win32" :
            OperatingSystem.IsMacOS() ? "darwin" :
            OperatingSystem.IsAndroid() ? "android" :
            OperatingSystem.IsLinux() ? "linux" :
            OperatingSystem.IsFreeBSD() ? "freebsd" : Environment.OSVersion.Platform.ToString();
        if (platforms.Contains(host) || (platforms.Contains("wsl") && IsWsl()))
            return;
        throw new UnsupportedBundlePlatformException(
            $"Bundle supports Host platforms {string.Join(", ", platforms)}; the Cordis Host is running {host}.");
    }

    internal static bool IsWsl()
    {
        if (!OperatingSystem.IsLinux())
            return false;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_INTEROP")))
            return true;
        try
        {
            return File
                .ReadAllText("/proc/sys/kernel/osrelease")
                .Contains("microsoft", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
