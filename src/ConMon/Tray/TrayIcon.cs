using System;
using System.Runtime.InteropServices;
using ConMon.Interop;

namespace ConMon.Tray;

/// <summary>A notification-area icon (Shell_NotifyIcon). Owns the HICON it displays.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int TooltipMaxLength = 127;

    private readonly IntPtr hwnd;
    private readonly int callbackMessage;
    private IntPtr currentIcon;

    public TrayIcon(IntPtr hwnd, int callbackMessage)
    {
        this.hwnd = hwnd;
        this.callbackMessage = callbackMessage;
    }

    /// <summary>Updates the tooltip and, if <paramref name="icon"/> is not zero, the icon (taking ownership).</summary>
    /// <param name="forceAdd">Re-add the icon, e.g. after Explorer restarted.</param>
    public void Update(IntPtr icon, string tooltip, bool forceAdd = false)
    {
        IntPtr previous = IntPtr.Zero;
        if (icon != IntPtr.Zero && icon != currentIcon)
        {
            previous = currentIcon;
            currentIcon = icon;
        }

        var data = NewData();
        data.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
        data.uCallbackMessage = callbackMessage;
        data.hIcon = currentIcon;
        data.szTip = tooltip.Length > TooltipMaxLength ? tooltip.Substring(0, TooltipMaxLength - 3) + "..." : tooltip;
        if (forceAdd || !NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data))
            NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref data);

        if (previous != IntPtr.Zero) NativeMethods.DestroyIcon(previous);
    }

    /// <summary>Shows a Windows notification from the icon.</summary>
    public void ShowWarning(string title, string text)
    {
        var data = NewData();
        data.uFlags = NativeMethods.NIF_INFO;
        data.dwInfoFlags = NativeMethods.NIIF_WARNING;
        data.szInfoTitle = title;
        data.szInfo = text;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        var data = NewData();
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref data);
        if (currentIcon != IntPtr.Zero) NativeMethods.DestroyIcon(currentIcon);
        currentIcon = IntPtr.Zero;
    }

    private NativeMethods.NOTIFYICONDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
        hWnd = hwnd,
        uID = 1,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };
}
