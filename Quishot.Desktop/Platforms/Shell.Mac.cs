#if !WINDOWS
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Quishot.Desktop;

internal sealed class NativeShell : IDisposable
{
    private delegate void Handler(int action);
    private readonly Handler onKey, onMenu;
    private const string Lib = PlatformCapture.Library;

    [DllImport(Lib, EntryPoint = "quishot_register")]
    private static extern int Install(int id, int code, int flags, Handler callback);
    [DllImport(Lib, EntryPoint = "quishot_unregister")]
    private static extern void Remove(int id);
    [DllImport(Lib, EntryPoint = "quishot_system_key")]
    private static extern int SystemKey(int code, int flags);
    [DllImport(Lib, EntryPoint = "quishot_status")]
    private static extern int Status([MarshalAs(UnmanagedType.LPUTF8Str)] string json, int recording, Handler callback);
    [DllImport(Lib, EntryPoint = "quishot_remove_status")]
    private static extern void RemoveStatus();
    [DllImport(Lib, EntryPoint = "quishot_check_menu")]
    private static extern int TestMenu(BarAction action);
    [DllImport(Lib, EntryPoint = "quishot_check_key")]
    private static extern int TestKey(int id);
    internal bool InvokeMenu(BarAction action) => TestMenu(action) == 1;
    internal bool InvokeKey(int id) => TestKey(id) == 1;
    [DllImport(Lib, EntryPoint = "quishot_about")]
    internal static extern void ShowAbout();
    [DllImport(Lib, EntryPoint = "quishot_check_about")]
    internal static extern int CheckAbout();
    [DllImport(Lib, EntryPoint = "quishot_activate")]
    internal static extern void Activate();
    [DllImport(Lib, EntryPoint = "quishot_pointer")]
    private static extern void Pointer(out int x, out int y);
    [DllImport(Lib, EntryPoint = "quishot_login")]
    internal static extern int Login(int change = -1);
    [DllImport(Lib, EntryPoint = "quishot_inputs")]
    private static extern void ReadInputs(nint context, PlatformCapture.Receive receive);

    internal NativeShell(Window owner, Action<int> key, Action<BarAction> menu)
    {
        onKey = id => key(id);
        onMenu = id => menu((BarAction)id);
    }

    // Carbon virtual codes in ANSI letter, digit and function-key order.
    private static readonly int[] Letters = [0,11,8,2,14,3,5,4,34,38,40,37,46,45,31,35,12,15,1,17,32,9,13,7,16,6];
    private static readonly int[] Numbers = [29,18,19,20,21,23,22,26,28,25];
    private static readonly int[] Functions = [122,120,99,118,96,97,98,100,101,109,103,111];
    private static int Code(Key key) => key switch
    {
        >= Key.A and <= Key.Z => Letters[key - Key.A],
        >= Key.D0 and <= Key.D9 => Numbers[key - Key.D0],
        >= Key.F1 and <= Key.F12 => Functions[key - Key.F1],
        _ => -1
    };
    private static int Flags(KeyModifiers mods) =>
        (mods.HasFlag(KeyModifiers.Meta) ? 256 : 0) | (mods.HasFlag(KeyModifiers.Shift) ? 512 : 0) |
        (mods.HasFlag(KeyModifiers.Alt) ? 2048 : 0) | (mods.HasFlag(KeyModifiers.Control) ? 4096 : 0);

    internal bool Register(int id, KeyBinding key) => Install(id, Code(key.Key), Flags(key.Mods), onKey) == 0;
    internal void Unregister(int id) => Remove(id);
    internal static bool SystemOwns(KeyBinding key) => !key.IsOff && SystemKey(Code(key.Key), Flags(key.Mods)) == 1;
    internal bool SetMenu(List<MenuEntry> entries, bool recording) =>
        Status(JsonSerializer.Serialize(entries), recording ? 1 : 0, onMenu) == 1;
    internal static PixelPoint CursorPosition()
    {
        Pointer(out var x, out var y);
        return new(x, y);
    }
    internal static async Task<InputDevice[]> Inputs() => JsonSerializer.Deserialize<InputDevice[]>(
        await PlatformCapture.Invoke(ctx => ReadInputs(ctx, PlatformCapture.Callback))) ?? [];
    public void Dispose()
    {
        RemoveStatus();
        GC.KeepAlive(this);
    }
}
#endif
