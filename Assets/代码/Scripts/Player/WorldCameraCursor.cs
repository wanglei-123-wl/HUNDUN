#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;
#endif
using UnityEngine;

internal sealed class WorldCameraCursor
{
    public bool IsCaptured { get; private set; }
    public bool IsLocked { get; private set; }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private IntPtr capturedWindow;
    private ScreenPoint capturedPosition;
#endif

    public void Capture()
    {
        if (IsCaptured) return;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        IntPtr window = GetForegroundWindow();
        if (GetCursorPos(out capturedPosition) && IsInClientArea(window, capturedPosition))
            capturedWindow = window;
#endif
        Cursor.visible = false;
        IsCaptured = true;
    }

    public void Lock()
    {
        if (!IsCaptured || IsLocked) return;
        Cursor.lockState = CursorLockMode.Locked;
        IsLocked = true;
    }

    public bool Release(bool restorePosition)
    {
        if (!IsCaptured) return false;

        IsCaptured = false;
        if (IsLocked)
        {
            Cursor.lockState = CursorLockMode.None;
            IsLocked = false;
        }
        bool restored = false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        IntPtr window = capturedWindow;
        capturedWindow = IntPtr.Zero;
        if (restorePosition && Application.isFocused && window == GetForegroundWindow()
            && IsInClientArea(window, capturedPosition) && GetCursorPos(out ScreenPoint currentPosition)
            && (currentPosition.X != capturedPosition.X || currentPosition.Y != capturedPosition.Y))
            restored = SetCursorPos(capturedPosition.X, capturedPosition.Y);
#endif
        Cursor.visible = true;
        return restored;
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private static bool IsInClientArea(IntPtr window, ScreenPoint position)
    {
        return window != IntPtr.Zero && ScreenToClient(window, ref position)
            && GetClientRect(window, out ClientRect bounds)
            && position.X >= bounds.Left && position.X < bounds.Right
            && position.Y >= bounds.Top && position.Y < bounds.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out ScreenPoint position);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref ScreenPoint position);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out ClientRect bounds);
#endif
}
