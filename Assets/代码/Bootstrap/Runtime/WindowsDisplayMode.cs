using UnityEngine;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using System.Text;
#endif

internal sealed class WindowsDisplayMode : MonoBehaviour
{
    internal static void Begin()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (Application.isBatchMode || instance != null) return;
        var root = new GameObject(nameof(WindowsDisplayMode));
        DontDestroyOnLoad(root);
        instance = root.AddComponent<WindowsDisplayMode>();
#endif
    }

    // Optional entry points for the hot-updatable settings UI, which may run on an older base client.
    public static bool? GetWindowed()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (instance != null && instance.initialized) return instance.windowedFrame;
#endif
        return null;
    }

    public static bool TrySetWindowed(bool windowed)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        return instance != null && instance.initialized && instance.ChangeMode(windowed);
#else
        return false;
#endif
    }

    public static void SetShortcutBlocked(bool blocked)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (instance == null) return;
        instance.shortcutBlocked = blocked;
        instance.shortcutBlockedFrame = Time.frameCount;
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private const string WindowedPreference = "QiDao.Display.Windowed";
    private const int AspectWidth = 16;
    private const int AspectHeight = 9;
    // Match the launcher's default width in MainWindow.xaml, before DPI scaling.
    private const int DefaultOuterWidth = 960;
    private const int MinimumOuterWidth = 640;
    private const int DefaultDpi = 96;
    private const uint NearestMonitor = 2;
    private const uint WindowPositionChanging = 0x0046;
    private const uint CalculateClientArea = 0x0083;
    private const uint DestroyWindow = 0x0082;
    private const uint SystemCommand = 0x0112;
    private const uint Sizing = 0x0214;
    private const long SystemCommandMask = 0xfff0;
    private const long MaximizeCommand = 0xf030;
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const uint FrameChanged = 0x0020;
    private const int StyleIndex = -16;
    private const int OverlappedWindowStyle = 0x00cf0000;
    private const int PopupStyle = unchecked((int)0x80000000);

    private static readonly SubclassProcedure windowProcedure = HandleWindowMessage;
    private static WindowsDisplayMode instance;
    private IntPtr window;
    private bool initialized;
    private bool windowedFrame;
    private bool maximizeRequested;
    private bool shortcutBlocked;
    private int shortcutBlockedFrame = -1;
    private float nextAttachAttempt;

    private void Update()
    {
        if (window == IntPtr.Zero && !TryAttach()) return;
        if (!initialized)
        {
            initialized = ApplyMode(PlayerPrefs.GetInt(WindowedPreference) == 1);
            return;
        }

        bool shortcut = Application.isFocused && !shortcutBlocked && shortcutBlockedFrame != Time.frameCount
            && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
            && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
        bool maximize = maximizeRequested;
        maximizeRequested = false;
        if ((maximize && windowedFrame) || shortcut)
            ChangeMode(!windowedFrame);
    }

    private bool ChangeMode(bool windowed)
    {
        if (windowed == windowedFrame) return true;
        if (window == IntPtr.Zero || IsIconic(window) || !ApplyMode(windowed)) return false;

        try
        {
            PlayerPrefs.SetInt(WindowedPreference, windowed ? 1 : 0);
            PlayerPrefs.Save();
        }
        catch (PlayerPrefsException error)
        {
            Debug.LogWarning("[Display] The window mode could not be saved: " + error.Message);
        }
        return true;
    }

    private bool ApplyMode(bool windowed)
    {
        if (!TryGetMonitor(window, out MonitorInfo monitor)) return false;

        // Unity starts as a windowed renderer so a player detached from -parentHWND can resize its swap chain.
        // A popup covering the monitor gives fullscreen without asking Unity to change the display mode.
        int currentStyle = GetWindowLong(window, StyleIndex);
        int style = currentStyle & ~(PopupStyle | OverlappedWindowStyle);
        style |= windowed ? OverlappedWindowStyle : PopupStyle;
        Rect bounds = monitor.Bounds;
        if (windowed)
        {
            int units = DefaultUnits(window, monitor.WorkArea);
            Rect work = monitor.WorkArea;
            int width = units * AspectWidth;
            int height = units * AspectHeight;
            int left = work.Left + (work.Width - width) / 2;
            int top = work.Top + (work.Height - height) / 2;
            bounds = new Rect { Left = left, Top = top, Right = left + width, Bottom = top + height };
        }

        bool previousMode = windowedFrame;
        windowedFrame = windowed;
        bool styleApplied = style == currentStyle || SetWindowLong(window, StyleIndex, style) != 0;
        if (styleApplied && SetWindowPos(window, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                FrameChanged | NoZOrder | NoActivate)) return true;

        windowedFrame = previousMode;
        SetWindowLong(window, StyleIndex, currentStyle);
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, FrameChanged | NoMove | NoSize | NoZOrder | NoActivate);
        Debug.LogWarning("[Display] The requested window mode could not be applied.");
        return false;
    }

    private bool TryAttach()
    {
        float now = Time.realtimeSinceStartup;
        if (now < nextAttachAttempt) return false;
        nextAttachAttempt = now + 0.25f;
        window = FindPlayerWindow();
        if (window == IntPtr.Zero || !SetWindowSubclass(window, windowProcedure, UIntPtr.Zero, UIntPtr.Zero))
        {
            window = IntPtr.Zero;
            return false;
        }
        return true;
    }

    private static IntPtr FindPlayerWindow()
    {
        IntPtr found = IntPtr.Zero;
        var className = new StringBuilder(32);
        EnumThreadWindows(GetCurrentThreadId(), (candidate, _) =>
        {
            if (!IsWindowVisible(candidate) || GetClassName(candidate, className, className.Capacity) == 0
                || className.ToString() != "UnityWndClass") return true;
            found = candidate;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        if (window != IntPtr.Zero) RemoveWindowSubclass(window, windowProcedure, UIntPtr.Zero);
        instance = null;
    }

    [AOT.MonoPInvokeCallback(typeof(SubclassProcedure))]
    private static IntPtr HandleWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam,
        UIntPtr subclassId, UIntPtr referenceData)
    {
        WindowsDisplayMode controller = instance;
        if (ReferenceEquals(controller, null) || controller.window != hwnd)
            return DefSubclassProc(hwnd, message, wParam, lParam);

        if (message == DestroyWindow)
        {
            RemoveWindowSubclass(hwnd, windowProcedure, subclassId);
            controller.window = IntPtr.Zero;
            controller.initialized = false;
            controller.windowedFrame = false;
        }
        else if (controller.windowedFrame && !IsIconic(hwnd))
        {
            switch (message)
            {
                case SystemCommand when (wParam.ToInt64() & SystemCommandMask) == MaximizeCommand:
                    controller.maximizeRequested = true;
                    return IntPtr.Zero;
                case Sizing:
                    ConstrainDrag(hwnd, wParam.ToInt32(), lParam);
                    return new IntPtr(1);
                case WindowPositionChanging:
                    ConstrainWindowPosition(hwnd, lParam);
                    break;
                case CalculateClientArea:
                    IntPtr result = DefSubclassProc(hwnd, message, wParam, lParam);
                    return FitClientArea(lParam) ? IntPtr.Zero : result;
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private static bool TryGetMonitor(IntPtr hwnd, out MonitorInfo info)
    {
        info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(hwnd, NearestMonitor), ref info);
    }

    private static int FitUnits(int width, int height) => Math.Min(width / AspectWidth, height / AspectHeight);

    private static int UnitsForWidth(IntPtr hwnd, int logicalWidth)
    {
        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = DefaultDpi;
        return (int)Math.Round(logicalWidth * dpi / (double)(DefaultDpi * AspectWidth));
    }

    private static int DefaultUnits(IntPtr hwnd, Rect work) =>
        Math.Max(1, Math.Min(UnitsForWidth(hwnd, DefaultOuterWidth), FitUnits(work.Width, work.Height)));

    private static int ClampUnits(IntPtr hwnd, Rect work, int units)
    {
        int maximum = Math.Max(1, FitUnits(work.Width, work.Height));
        int minimum = Math.Min(maximum, UnitsForWidth(hwnd, MinimumOuterWidth));
        return Math.Min(maximum, Math.Max(minimum, units));
    }

    private static void ConstrainDrag(IntPtr hwnd, int edge, IntPtr pointer)
    {
        if (!TryGetMonitor(hwnd, out MonitorInfo monitor)) return;
        Rect rect = Marshal.PtrToStructure<Rect>(pointer);
        const int left = 1, right = 2, top = 3, topLeft = 4, topRight = 5, bottom = 6, bottomLeft = 7;
        double units;
        if (edge == left || edge == right) units = rect.Width / (double)AspectWidth;
        else if (edge == top || edge == bottom) units = rect.Height / (double)AspectHeight;
        else units = (rect.Width * AspectWidth + rect.Height * AspectHeight)
                / (double)(AspectWidth * AspectWidth + AspectHeight * AspectHeight);
        int size = ClampUnits(hwnd, monitor.WorkArea, (int)Math.Round(units));
        if (edge == left || edge == topLeft || edge == bottomLeft) rect.Left = rect.Right - size * AspectWidth;
        else rect.Right = rect.Left + size * AspectWidth;
        if (edge == top || edge == topLeft || edge == topRight) rect.Top = rect.Bottom - size * AspectHeight;
        else rect.Bottom = rect.Top + size * AspectHeight;
        Marshal.StructureToPtr(rect, pointer, false);
    }

    private static void ConstrainWindowPosition(IntPtr hwnd, IntPtr pointer)
    {
        WindowPosition position = Marshal.PtrToStructure<WindowPosition>(pointer);
        if ((position.Flags & NoSize) != 0 || position.Width <= 0 || position.Height <= 0
            || position.Width * AspectHeight == position.Height * AspectWidth
            || !TryGetMonitor(hwnd, out MonitorInfo monitor)) return;
        int units = ClampUnits(hwnd, monitor.WorkArea, FitUnits(position.Width, position.Height));
        position.Width = units * AspectWidth;
        position.Height = units * AspectHeight;
        Marshal.StructureToPtr(position, pointer, false);
    }

    private static bool FitClientArea(IntPtr pointer)
    {
        // Reserve the unused part as frame area so Unity renders and maps input in a 16:9 client rect.
        Rect rect = Marshal.PtrToStructure<Rect>(pointer);
        int units = FitUnits(rect.Width, rect.Height);
        if (units <= 0) return false;
        int width = units * AspectWidth;
        int height = units * AspectHeight;
        if (rect.Width == width && rect.Height == height) return false;
        rect.Left += (rect.Width - width) / 2;
        rect.Top += (rect.Height - height) / 2;
        rect.Right = rect.Left + width;
        rect.Bottom = rect.Top + height;
        Marshal.StructureToPtr(rect, pointer, false);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Bounds, WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public IntPtr Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    private delegate IntPtr SubclassProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam,
        UIntPtr subclassId, UIntPtr referenceData);
    private delegate bool EnumWindowProcedure(IntPtr hwnd, IntPtr parameter);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumWindowProcedure callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProcedure callback, UIntPtr id, UIntPtr data);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProcedure callback, UIntPtr id);
    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
#endif
}
