using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using SharpHook;
using SharpHook.Native;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Desktop.Platform;

public sealed class SharpHookHotKeyService : IHotKeyService
{
    private readonly IGlobalHook? _hook;
    private readonly WindowsShortcutHook? _windowsHook;
    private readonly ConcurrentDictionary<ShortcutAction, (uint Modifiers, uint VirtualKey)> _registered = new();
    private enum KeyOwner { Foreground, Command, Pet }
    private readonly ConcurrentDictionary<uint, KeyOwner> _pressedKeys = new();
    private Func<uint, bool, bool>? _petKeyHandler;
    private int _disposed;

    public event EventHandler<ShortcutAction>? HotKeyPressed;
    public event EventHandler<uint>? CommandKeyPressed;
    internal event EventHandler<MouseHookEventArgs> DesktopMousePressed
    {
        add { if (_hook != null) _hook.MousePressed += value; }
        remove { if (_hook != null) _hook.MousePressed -= value; }
    }
    private volatile bool _isInCommandMode;
    public bool IsInCommandMode { get => _isInCommandMode; set => _isInCommandMode = value; }

    public SharpHookHotKeyService() : this(startHook: true) { }

    internal SharpHookHotKeyService(bool startHook)
    {
        if (!startHook) return;
        if (OperatingSystem.IsWindows())
        {
            _windowsHook = new WindowsShortcutHook(OnWindowsKey,
                ex => CrashLogger.LogRecoverable(ex, "WindowsShortcutHook.Run"));
            return;
        }
        _hook = new TaskPoolGlobalHook();
        _hook.KeyPressed += OnKeyPressed;
        _hook.KeyReleased += OnKeyReleased;
        _ = Task.Run(async () =>
        {
            try
            {
                await _hook.RunAsync();
            }
            catch (Exception ex)
            {
                CrashLogger.LogRecoverable(ex, "SharpHookHotKeyService.Run");
            }
        });
    }

    public bool RegisterHotKey(ShortcutAction action, uint modifiers, uint virtualKey)
    {
        if (virtualKey == 0 || Volatile.Read(ref _disposed) != 0)
            return false;

        _windowsHook?.EnsureStarted();
        _registered[action] = (modifiers, virtualKey);
        return true;
    }

    public void UnregisterHotKey(ShortcutAction action)
    {
        _registered.TryRemove(action, out _);
    }

    public void UnregisterAll()
    {
        _registered.Clear();
        IsInCommandMode = false;
    }

    internal bool TryCapturePetKeys(Func<uint, bool, bool> handler)
    {
        if (_windowsHook == null || Volatile.Read(ref _disposed) != 0) return false;
        try { _windowsHook.EnsureStarted(); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            CrashLogger.LogRecoverable(ex, "SharpHookHotKeyService.TryCapturePetKeys");
            return false;
        }
        Volatile.Write(ref _petKeyHandler, handler);
        return true;
    }

    internal void ReleasePetKeys(Func<uint, bool, bool> handler) =>
        Interlocked.CompareExchange(ref _petKeyHandler, null, handler);

    private void OnKeyPressed(object? sender, KeyboardHookEventArgs e)
    {
        uint vk = MapKeyCodeToVirtualKey(e.Data.KeyCode);
        if (vk == 0) return;
        uint mods = 0;
        var mask = e.RawEvent.Mask;
        // These masks contain BOTH left and right bits. HasFlag would require
        // both physical modifier keys to be held at once.
        if ((mask & ModifierMask.Ctrl) != 0) mods |= Shortcut.MOD_CONTROL;
        if ((mask & ModifierMask.Alt) != 0) mods |= Shortcut.MOD_ALT;
        if ((mask & ModifierMask.Shift) != 0) mods |= Shortcut.MOD_SHIFT;
        if ((mask & ModifierMask.Meta) != 0) mods |= Shortcut.MOD_WIN;

        e.SuppressEvent = Press((uint)e.Data.KeyCode, vk, mods);
    }

    private bool Press(uint key, uint vk, uint mods)
    {
        if (!_pressedKeys.TryAdd(key, KeyOwner.Foreground))
            return OperatingSystem.IsWindows() && _pressedKeys.TryGetValue(key, out var owner) && owner != KeyOwner.Foreground;

        foreach (var (action, binding) in _registered)
        {
            if (binding != (mods, vk)) continue;
            if (action is ShortcutAction.CommandLeader or ShortcutAction.NoteCommandLeader or ShortcutAction.PetCommandLeader)
                IsInCommandMode = true;
            HotKeyPressed?.Invoke(this, action);
            return false;
        }

        if (IsInCommandMode)
        {
            _pressedKeys[key] = KeyOwner.Command;
            CommandKeyPressed?.Invoke(this, vk);
            return OperatingSystem.IsWindows();
        }
        if (mods == 0 && Volatile.Read(ref _petKeyHandler)?.Invoke(vk, true) == true)
        {
            _pressedKeys[key] = KeyOwner.Pet;
            return true;
        }
        return false;
    }

    private bool Release(uint key)
    {
        if (!_pressedKeys.TryRemove(key, out var owner) || owner == KeyOwner.Foreground) return false;
        if (owner == KeyOwner.Pet) Volatile.Read(ref _petKeyHandler)?.Invoke(key, false);
        return OperatingSystem.IsWindows();
    }

    private void OnKeyReleased(object? sender, KeyboardHookEventArgs e) =>
        e.SuppressEvent = Release((uint)e.Data.KeyCode);

    private bool OnWindowsKey(uint key, bool down, uint mods)
    {
        // Leave modifier transitions and unrelated keys with the foreground application.
        if (key is not (0x08 or 0x09 or 0x0D or 0x1B or >= 0x20 and <= 0x28 or 0x2D or 0x2E
            or >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x69 or >= 0x70 and <= 0x87))
            return false;
        if (!down) return Release(key);
        uint vk = key is >= 0x60 and <= 0x69 ? key - 0x30 : key;
        return Press(key, vk, mods);
    }

    private static uint MapKeyCodeToVirtualKey(KeyCode code) => code switch
    {
        KeyCode.VcSpace => 0x20,
        KeyCode.VcEscape => 0x1B,
        KeyCode.VcTab => 0x09,
        KeyCode.VcEnter => 0x0D,
        KeyCode.VcBackspace => 0x08,
        KeyCode.VcInsert => 0x2D,
        KeyCode.VcDelete => 0x2E,
        KeyCode.VcHome => 0x24,
        KeyCode.VcEnd => 0x23,
        KeyCode.VcPageUp => 0x21,
        KeyCode.VcPageDown => 0x22,
        KeyCode.VcLeft => 0x25,
        KeyCode.VcUp => 0x26,
        KeyCode.VcRight => 0x27,
        KeyCode.VcDown => 0x28,
        KeyCode.VcF1 => 0x70,
        KeyCode.VcF2 => 0x71,
        KeyCode.VcF3 => 0x72,
        KeyCode.VcF4 => 0x73,
        KeyCode.VcF5 => 0x74,
        KeyCode.VcF6 => 0x75,
        KeyCode.VcF7 => 0x76,
        KeyCode.VcF8 => 0x77,
        KeyCode.VcF9 => 0x78,
        KeyCode.VcF10 => 0x79,
        KeyCode.VcF11 => 0x7A,
        KeyCode.VcF12 => 0x7B,
        KeyCode.VcF13 => 0x7C,
        KeyCode.VcF14 => 0x7D,
        KeyCode.VcF15 => 0x7E,
        KeyCode.VcF16 => 0x7F,
        KeyCode.VcF17 => 0x80,
        KeyCode.VcF18 => 0x81,
        KeyCode.VcF19 => 0x82,
        KeyCode.VcF20 => 0x83,
        KeyCode.VcF21 => 0x84,
        KeyCode.VcF22 => 0x85,
        KeyCode.VcF23 => 0x86,
        KeyCode.VcF24 => 0x87,
        KeyCode.VcA => 0x41,
        KeyCode.VcB => 0x42,
        KeyCode.VcC => 0x43,
        KeyCode.VcD => 0x44,
        KeyCode.VcE => 0x45,
        KeyCode.VcF => 0x46,
        KeyCode.VcG => 0x47,
        KeyCode.VcH => 0x48,
        KeyCode.VcI => 0x49,
        KeyCode.VcJ => 0x4A,
        KeyCode.VcK => 0x4B,
        KeyCode.VcL => 0x4C,
        KeyCode.VcM => 0x4D,
        KeyCode.VcN => 0x4E,
        KeyCode.VcO => 0x4F,
        KeyCode.VcP => 0x50,
        KeyCode.VcQ => 0x51,
        KeyCode.VcR => 0x52,
        KeyCode.VcS => 0x53,
        KeyCode.VcT => 0x54,
        KeyCode.VcU => 0x55,
        KeyCode.VcV => 0x56,
        KeyCode.VcW => 0x57,
        KeyCode.VcX => 0x58,
        KeyCode.VcY => 0x59,
        KeyCode.VcZ => 0x5A,
        KeyCode.Vc0 => 0x30,
        KeyCode.Vc1 => 0x31,
        KeyCode.Vc2 => 0x32,
        KeyCode.Vc3 => 0x33,
        KeyCode.Vc4 => 0x34,
        KeyCode.Vc5 => 0x35,
        KeyCode.Vc6 => 0x36,
        KeyCode.Vc7 => 0x37,
        KeyCode.Vc8 => 0x38,
        KeyCode.Vc9 => 0x39,
        KeyCode.VcNumPad0 => 0x60,
        KeyCode.VcNumPad1 => 0x61,
        KeyCode.VcNumPad2 => 0x62,
        KeyCode.VcNumPad3 => 0x63,
        KeyCode.VcNumPad4 => 0x64,
        KeyCode.VcNumPad5 => 0x65,
        KeyCode.VcNumPad6 => 0x66,
        KeyCode.VcNumPad7 => 0x67,
        KeyCode.VcNumPad8 => 0x68,
        KeyCode.VcNumPad9 => 0x69,
        KeyCode.VcNumPadEnter => 0x0D,
        _ => 0
    };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Volatile.Write(ref _petKeyHandler, null);
        _registered.Clear();
        _pressedKeys.Clear();
        _windowsHook?.Dispose();
        _hook?.Dispose();
    }
}
