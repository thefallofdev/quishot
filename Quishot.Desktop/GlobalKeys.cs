using Avalonia.Input;
using Avalonia.Threading;

namespace Quishot.Desktop;

internal sealed record MenuEntry(int Id, string Title, bool Enabled, string Shortcut);

internal sealed class GlobalKeys(NativeShell native, PreviewPreferences prefs, Action<BarAction> dispatch)
{
    private readonly Dictionary<int, BarAction> active = [];
    private int nextId = 200;
    internal readonly HashSet<BarAction> Conflicts = [];
    internal bool Listening { get; private set; }

    internal void Receive(int id)
    {
        // Resolve only on the dispatcher, after any simultaneous remap or shutdown.
        Dispatcher.UIThread.Post(() =>
        {
            if (active.TryGetValue(id, out var action)) dispatch(action);
        });
    }

    internal void Suspend()
    {
        Listening = true;
        foreach (var id in active.Keys) native.Unregister(id);
        active.Clear();
        Conflicts.Clear();
    }

    internal void Apply()
    {
        Suspend();
        foreach (var (action, binding) in prefs.Keys)
        {
            if (binding.IsOff || (action == BarAction.Repeat && !prefs.RememberRegion)) continue;
            if (++nextId >= 0xBFFF) nextId = 201;
            if (binding.Valid && native.Register(nextId, binding)) active.Add(nextId, action);
            else Conflicts.Add(action);
        }
        Listening = false;
    }

    internal string? Assign(BarAction action, KeyBinding binding)
    {
        if (!binding.Valid) return OperatingSystem.IsMacOS()
            ? "Use ⌘, ⌃ or ⌥ with a letter, number or function key."
            : "Use Ctrl or Alt with a letter, number or F1–F11.";
        if (!binding.IsOff && prefs.Keys.Any(pair => pair.Key != action && pair.Value == binding))
            return "Quishot already uses that shortcut. Choose another.";
        var previous = prefs.Keys[action];
        prefs.Keys[action] = binding;
        Apply();
        if (!Conflicts.Contains(action)) return null;
        // An unassigned quick menu can opt back into the guided setup. Never
        // silently trade a working shortcut for one that still belongs to macOS.
        if (action == BarAction.Quick && previous.IsOff && binding == KeyBinding.MacQuick && NativeShell.SystemOwns(binding))
            return null;
        prefs.Keys[action] = previous;
        Suspend();
        return "Already in use. Choose another shortcut or press Esc.";
    }

    internal string Hint(BarAction action)
    {
        if (action == BarAction.Stop) action = BarAction.Record;
        return active.ContainsValue(action) ? prefs.Keys[action].ToString() : "";
    }
    internal int Registration(BarAction action) => active.FirstOrDefault(p => p.Value == action).Key;
}
