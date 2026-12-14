#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Microsoft.Win32;
using ScreenRecorderLib;

namespace Quishot.Desktop;

internal sealed class NativeShell : IDisposable
{
    private readonly Window owner;
    private readonly nint hwnd;
    private readonly Action<int> key;
    private readonly Action<BarAction> menu;
    private readonly Dictionary<int, int> registered = [];
    private readonly TrayIcon tray;
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, int flags, int key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PixelPoint point);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    internal bool InvokeKey(int id) => registered.TryGetValue(id, out int keyData) && PostMessage(hwnd, 0x0312, id, keyData);
    internal bool InvokeMenu(BarAction action)
    {
        var entry = tray.Menu?.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.CommandParameter is BarAction a && a == action);
        if (entry?.Command == null || !entry.IsEnabled) return false;
        entry.Command.Execute(action);
        return true;
    }

    private sealed class TrayCommand(Action<BarAction> send) : System.Windows.Input.ICommand
    {
        public bool CanExecute(object? parameter) => parameter is BarAction;
        public void Execute(object? parameter) { if (parameter is BarAction action) send(action); }
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }

    internal NativeShell(Window owner, Action<int> key, Action<BarAction> menu)
    {
        this.owner = owner;
        this.key = key;
        this.menu = menu;
        hwnd = owner.TryGetPlatformHandle()!.Handle;
        Win32Properties.AddWndProcHookCallback(owner, Hook);
        tray = new TrayIcon { Icon = owner.Icon, ToolTipText = "Quishot Preview", IsVisible = true };
        tray.Clicked += (_, _) => menu(BarAction.Panel);
    }

    private nint Hook(nint window, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x0312 && registered.TryGetValue((int)wParam, out int expected) &&
            ((int)lParam & ~0x4000) == expected)
        {
            handled = true;
            key((int)wParam);
        }
        return 0;
    }

    internal bool Register(int id, KeyBinding binding)
    {
        int vk = binding.Key switch
        {
            >= Key.A and <= Key.Z => 65 + (binding.Key - Key.A),
            >= Key.D0 and <= Key.D9 => 48 + (binding.Key - Key.D0),
            >= Key.F1 and <= Key.F11 => 112 + (binding.Key - Key.F1),
            _ => 0
        };
        int flags = (binding.Mods.HasFlag(KeyModifiers.Control) ? 2 : 0) |
            (binding.Mods.HasFlag(KeyModifiers.Alt) ? 1 : 0) | (binding.Mods.HasFlag(KeyModifiers.Shift) ? 4 : 0);
        if (vk == 0 || !RegisterHotKey(hwnd, id, flags | 0x4000, vk)) return false;
        registered.Add(id, (vk << 16) | flags);
        return true;
    }
    internal void Unregister(int id)
    {
        registered.Remove(id);
        UnregisterHotKey(hwnd, id);
    }
    internal static bool SystemOwns(KeyBinding key) => false;
    internal static void Activate() { }
    internal static PixelPoint CursorPosition() => GetCursorPos(out var p) ? p : default;
    internal bool SetMenu(List<MenuEntry> entries, bool recording)
    {
        var items = new NativeMenu();
        foreach (var entry in entries)
        {
            if (entry.Id < 0) { items.Items.Add(new NativeMenuItemSeparator()); continue; }
            var title = entry.Title + (entry.Shortcut.Length > 0 ? "     " + entry.Shortcut : "");
            var item = new NativeMenuItem(title)
            {
                CommandParameter = (BarAction)entry.Id, Command = new TrayCommand(menu), IsEnabled = entry.Enabled
            };
            items.Items.Add(item);
        }
        tray.Menu = items;
        tray.ToolTipText = recording ? "Quishot Preview • Recording" : "Quishot Preview";
        return tray.IsVisible;
    }

    internal static int Login(int change = -1)
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\Run", name = "Quishot Preview";
        var command = $"\"{Environment.ProcessPath}\" --tray";
        try
        {
            if (change >= 0)
            {
                using var edit = Registry.CurrentUser.CreateSubKey(path);
                if (change == 1) edit.SetValue(name, command, RegistryValueKind.String);
                else edit.DeleteValue(name, false);
            }
            using var key = Registry.CurrentUser.OpenSubKey(path);
            return key?.GetValue(name) as string == command ? 1 : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return -1; }
    }

    internal static Task<InputDevice[]> Inputs() => Task.FromResult(Recorder.GetSystemAudioCaptureDevices()
        .Select(d => new InputDevice(d.DeviceName, d.FriendlyName)).ToArray());

    public void Dispose()
    {
        Win32Properties.RemoveWndProcHookCallback(owner, Hook);
        tray.Dispose();
    }
}
#endif
