using System.Runtime.InteropServices;
using System.Text;

namespace UtilLock.Desktop.Watch;

internal static class Native
{
    private const int SwMinimize = 6;
    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;
    private const ushort VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkW = 0x57;

    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        // The mouse member only gives the union the size Windows expects.
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    public static List<(nint Window, uint ProcessId)> VisibleWindows()
    {
        var windows = new List<(nint, uint)>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && !IsIconic(window))
            {
                GetWindowThreadProcessId(window, out var processId);
                windows.Add((window, processId));
            }
            return true;
        }, 0);
        return windows;
    }

    public static string Title(nint window)
    {
        var text = new StringBuilder(1024);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    public static void Minimize(nint window) => ShowWindow(window, SwMinimize);

    /// <summary>Sends Ctrl+W, only while <paramref name="window"/> is the one receiving the keyboard.</summary>
    public static bool CloseTab(nint window)
    {
        if (GetForegroundWindow() != window) return false;
        var inputs = new List<Input>();
        // A held Shift or Alt would turn the shortcut into something else (Ctrl+Shift+W closes the window).
        foreach (var modifier in new[] { VkShift, VkMenu })
            if ((GetAsyncKeyState(modifier) & 0x8000) != 0) inputs.Add(Key(modifier, up: true));
        inputs.Add(Key(VkControl, up: false));
        inputs.Add(Key(VkW, up: false));
        inputs.Add(Key(VkW, up: true));
        inputs.Add(Key(VkControl, up: true));
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    private static Input Key(ushort key, bool up) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion { Keyboard = new KeyboardInput { Key = key, Flags = up ? KeyUp : 0 } },
    };
}
