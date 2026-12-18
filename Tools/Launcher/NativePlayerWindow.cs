using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace QiDao.Launcher;

internal static class NativePlayerWindow
{
    private const uint OwnerWindow = 4;
    private const int WindowOwnerIndex = -8;
    private const int WindowStyleIndex = -16;
    private const long ChildStyle = 0x40000000;
    private const long PopupStyle = 0x80000000;
    private const int ShowNormally = 5;

    public static HwndSource CreateStartupHost(nint launcher)
    {
        var monitor = MonitorFromWindow(launcher, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) throw new IOException("无法读取启动器所在屏幕。");
        var bounds = info.Monitor;
        return new HwndSource(new HwndSourceParameters("QiDao Startup Host")
        {
            WindowStyle = unchecked((int)PopupStyle),
            ExtendedWindowStyle = 0x80,
            PositionX = bounds.Left,
            PositionY = bounds.Top,
            Width = bounds.Right - bounds.Left,
            Height = bounds.Bottom - bounds.Top
        });
    }

    public static string LocalAppDataLow()
    {
        var id = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");
        var status = SHGetKnownFolderPath(ref id, 0, nint.Zero, out var path);
        try
        {
            Marshal.ThrowExceptionForHR(status);
            return Marshal.PtrToStringUni(path) ?? throw new IOException("无法定位游戏缓存目录。");
        }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    public static bool IsPipeClient(NamedPipeServerStream pipe, int processId)
        => GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint actual) && actual == processId;

    public static async Task PresentAsync(Process process, nint startupWindow, CancellationToken cancellation)
    {
        var watch = Stopwatch.StartNew();
        while (!process.HasExited && watch.Elapsed < TimeSpan.FromSeconds(8))
        {
            cancellation.ThrowIfCancellationRequested();
            var game = FindUnityWindow(process.Id, startupWindow);
            if (game != nint.Zero)
            {
                Detach(game, startupWindow);
                ShowWindowAsync(game, ShowNormally);
                if (IsWindowVisible(game))
                {
                    SetForegroundWindow(game);
                    return;
                }
            }
            await Task.Delay(50, cancellation);
        }
        throw new IOException("登录界面已加载，但游戏窗口未能显示。请重试。");
    }

    private static void Detach(nint game, nint startupWindow)
    {
        long style = GetWindowLongPtr(game, WindowStyleIndex).ToInt64();
        if ((style & ChildStyle) != 0)
        {
            if (!GetWindowRect(startupWindow, out var bounds) || SetParent(game, nint.Zero) == nint.Zero)
                throw new IOException("游戏窗口未能接管启动器，请重试。");
            SetWindowLongPtr(game, WindowStyleIndex, (nint)((style & ~ChildStyle) | PopupStyle));
            const uint placeWithoutActivation = 0x0020 | 0x0010 | 0x0004;
            if (!SetWindowPos(game, nint.Zero, bounds.Left, bounds.Top, bounds.Right - bounds.Left,
                    bounds.Bottom - bounds.Top, placeWithoutActivation))
                throw new IOException("无法调整游戏窗口位置，请重试。");
        }
        if (GetWindow(game, OwnerWindow) != nint.Zero)
        {
            SetWindowLongPtr(game, WindowOwnerIndex, nint.Zero);
            if (GetWindow(game, OwnerWindow) != nint.Zero)
                throw new IOException("游戏窗口未能接管启动器，请重试。");
        }
    }

    private static nint FindUnityWindow(int pid, nint startupWindow)
    {
        nint result = nint.Zero;
        bool Match(nint window, nint context)
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != pid) return true;
            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() != "UnityWndClass" || GetWindowTextLength(window) == 0) return true;
            result = window;
            return false;
        }
        EnumChildWindows(startupWindow, Match, nint.Zero);
        if (result == nint.Zero) EnumWindows(Match, nint.Zero);
        return result;
    }

    private delegate bool EnumWindow(nint window, nint context);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, WorkArea; public int Flags; }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid folder, uint flags, nint token, out nint path);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, nint context);
    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, EnumWindow callback, nint context);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")]
    private static extern nint SetParent(nint window, nint owner);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint placeAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(nint window, int show);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
}
