using System.IO;
using System.Runtime.InteropServices;

namespace Veil;

internal static class WindowsStartup
{
    public static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Veil.lnk");

    public static bool TryCreateShortcut(string shortcutPath, string executable)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            var directory = Path.GetDirectoryName(shortcutPath);
            if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(shortcutPath) || !File.Exists(executable))
                return false;
            Directory.CreateDirectory(directory);
            var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
            shell = Activator.CreateInstance(shellType)!;
            shortcut = ((dynamic)shell).CreateShortcut(shortcutPath);
            dynamic link = shortcut;
            link.TargetPath = executable;
            link.WorkingDirectory = Path.GetDirectoryName(executable);
            link.Description = "Start Veil when you sign in to Windows";
            link.Save();
            return File.Exists(shortcutPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or COMException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }
}
