using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using EldenRingSaveOrganizer.Core;

namespace EldenRingSaveOrganizer.App;

/// <summary>
/// Raccourcis clavier globaux (fonctionnent même quand le jeu a le focus), via RegisterHotKey.
/// Rien n'est injecté dans le jeu : Windows envoie simplement un message à ce logiciel.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;
    private readonly Dictionary<int, HotkeyAction> _registered = [];
    private int _nextId = 1;

    public event Action<HotkeyAction>? Pressed;

    public HotkeyService()
    {
        // Fenêtre invisible « message-only » qui reçoit WM_HOTKEY.
        _source = new HwndSource(new HwndSourceParameters("EldenRingSaveOrganizerHotkeys") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
    }

    /// <summary>Enregistre les raccourcis. Renvoie les messages d'erreur (raccourci déjà pris par un autre logiciel…).</summary>
    public List<string> Apply(IEnumerable<HotkeyBinding> bindings)
    {
        UnregisterAll();
        var errors = new List<string>();
        foreach (var b in bindings.Where(b => b.IsBound))
        {
            int id = _nextId++;
            if (RegisterHotKey(_source.Handle, id, (uint)b.Modifiers | MOD_NOREPEAT, (uint)b.VirtualKey))
                _registered[id] = b.Action;
            else
                errors.Add($"{HotkeyText.Format(b)} ({HotkeyBinding.ActionLabel(b.Action)}) : déjà utilisé par un autre logiciel.");
        }
        return errors;
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _registered.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}

public static class HotkeyText
{
    public static string Format(HotkeyBinding b)
    {
        if (!b.IsBound) return "(aucun)";
        var parts = new List<string>();
        if (b.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Maj");
        if (b.Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(KeyName(KeyInterop.KeyFromVirtualKey(b.VirtualKey)));
        return string.Join(" + ", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Pavé " + (int)(key - Key.NumPad0),
        Key.Multiply => "Pavé *", Key.Add => "Pavé +", Key.Subtract => "Pavé -", Key.Divide => "Pavé /", Key.Decimal => "Pavé .",
        Key.PageUp => "Page préc.", Key.PageDown => "Page suiv.", Key.Insert => "Inser", Key.Delete => "Suppr",
        Key.Home => "Début", Key.End => "Fin", Key.Pause => "Pause", Key.Scroll => "Arrêt défil",
        _ => key.ToString(),
    };

    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None;

    public static HotkeyModifiers FromWpf(ModifierKeys m)
    {
        var r = HotkeyModifiers.None;
        if (m.HasFlag(ModifierKeys.Control)) r |= HotkeyModifiers.Control;
        if (m.HasFlag(ModifierKeys.Alt)) r |= HotkeyModifiers.Alt;
        if (m.HasFlag(ModifierKeys.Shift)) r |= HotkeyModifiers.Shift;
        if (m.HasFlag(ModifierKeys.Windows)) r |= HotkeyModifiers.Windows;
        return r;
    }
}
