using Microsoft.Win32;

namespace Quishot;

internal sealed class StartupRegistration(string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string Name = "Quishot";
    private static string CommandLine => $"\"{Environment.ProcessPath}\" --tray";

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return string.Equals(key?.GetValue(Name) as string, CommandLine, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (value) key.SetValue(Name, CommandLine, RegistryValueKind.String);
            else key.DeleteValue(Name, false);
        }
    }
}
