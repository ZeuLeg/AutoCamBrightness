using System.Runtime.InteropServices;
using System.Text;

namespace AutoCamBrightness;

/// <summary>
/// Detects whether the app runs as an MSIX-packaged (Microsoft Store) app and resolves
/// a writable data directory plus the stable execution-alias path used by scheduled tasks.
/// </summary>
internal static class PackageHelper
{
    private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);

    public static bool IsPackaged { get; } = DetectPackaged();

    /// <summary>Folder for config.json, state.json and last_runs.log.</summary>
    private static readonly Lazy<string> DataPath = new(ResolveDataDirectory);
    public static string DataDirectory => DataPath.Value;

    /// <summary>
    /// Stable launch path for packaged apps. The real install folder changes with every
    /// Store update, but the execution alias in WindowsApps never does.
    /// </summary>
    public static string AliasExePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "WindowsApps", "AutoCamBrightness.exe");

    private static bool DetectPackaged()
    {
        try
        {
            int length = 0;
            return GetCurrentPackageFullName(ref length, null) != APPMODEL_ERROR_NO_PACKAGE;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveDataDirectory()
    {
        string localAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AutoCamBrightness");

        // Store installs live in a read-only folder, so always use LocalAppData there.
        if (IsPackaged)
        {
            return EnsureDirectory(localAppData);
        }

        // Portable/standalone exe: keep files next to the exe when that folder is writable
        // (e.g. a user-chosen folder), otherwise fall back to LocalAppData (e.g. Program Files).
        string exeDir = AppContext.BaseDirectory;
        return IsWritable(exeDir) ? exeDir : EnsureDirectory(localAppData);
    }

    private static bool IsWritable(string directory)
    {
        try
        {
            string probe = Path.Combine(directory, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string EnsureDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch
        {
            // Caller will surface IO errors when it tries to write
        }
        return path;
    }
}
