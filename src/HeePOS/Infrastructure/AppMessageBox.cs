using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace HeePOS.Infrastructure;

/// <summary>
/// MessageBox Windows yang muncul di tengah jendela aplikasi. Bawaan Windows menaruhnya di
/// tengah layar, sehingga meleset bila jendela tidak dimaksimalkan.
/// </summary>
public static class AppMessageBox
{
    private const int WhCbt = 5;
    private const int HcbtActivate = 5;
    private const uint MoveOnly = 0x0001 | 0x0004 | 0x0010; // NOSIZE | NOZORDER | NOACTIVATE
    private const uint NearestMonitor = 2;

    public static MessageBoxResult Show(string message, string caption,
        MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
        => Show(null, message, caption, button, icon);

    public static MessageBoxResult Show(Window? owner, string message, string caption,
        MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
    {
        if (owner is null && Application.Current?.Dispatcher.CheckAccess() == true) owner = AppWindows.Owner;
        // Belum ada jendela (mis. saat startup): tengah layar sudah tepat.
        if (owner is not null && (!owner.IsVisible || owner.WindowState == WindowState.Minimized)) owner = null;

        var ownerHandle = owner is null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
        var hook = IntPtr.Zero;
        HookProc proc = (code, wParam, lParam) =>
        {
            if (code == HcbtActivate && IsDialog(wParam))
            {
                if (ownerHandle != IntPtr.Zero) Center(wParam, ownerHandle);
                if (button != MessageBoxButton.OK) Translate(wParam);
                UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        };
        hook = SetWindowsHookEx(WhCbt, proc, IntPtr.Zero, GetCurrentThreadId());
        try
        {
            return owner is null
                ? MessageBox.Show(message, caption, button, icon)
                : MessageBox.Show(owner, message, caption, button, icon);
        }
        finally
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            GC.KeepAlive(proc);
        }
    }

    private static bool IsDialog(IntPtr window)
    {
        var name = new StringBuilder(16);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString() == "#32770";
    }

    // Teks tombol bawaan mengikuti bahasa Windows ("Yes"/"No"), sedangkan pesan aplikasi berbahasa Indonesia.
    private static void Translate(IntPtr dialog)
    {
        SetDlgItemText(dialog, 2, "Batal"); // IDCANCEL
        SetDlgItemText(dialog, 6, "&Ya");   // IDYES
        SetDlgItemText(dialog, 7, "&Tidak"); // IDNO
    }

    private static void Center(IntPtr dialog, IntPtr owner)
    {
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(dialog, out var box) || !GetWindowRect(owner, out var area)
            || !GetMonitorInfo(MonitorFromWindow(owner, NearestMonitor), ref monitor)) return;
        var width = box.Right - box.Left;
        var height = box.Bottom - box.Top;
        var work = monitor.Work;
        // Tetap utuh di layar walau jendela aplikasi sebagian berada di luar layar.
        var x = Math.Max(work.Left, Math.Min((area.Left + area.Right - width) / 2, work.Right - width));
        var y = Math.Max(work.Top, Math.Min((area.Top + area.Bottom - height) / 2, work.Bottom - height));
        SetWindowPos(dialog, IntPtr.Zero, x, y, 0, 0, MoveOnly);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetDlgItemText(IntPtr dialog, int id, string text);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
