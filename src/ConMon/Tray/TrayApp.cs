using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using ConMon.Controllers;
using ConMon.Interop;
using ConMon.Settings;

namespace ConMon.Tray;

/// <summary>
/// The tray application: a hidden window that owns the notification icon, a Win32 message loop,
/// and a background thread that scans controllers. Plain Win32 (no WinForms) keeps memory tiny.
/// </summary>
internal sealed class TrayApp
{
    private const uint WM_APP_TRAY = NativeMethods.WM_APP + 1;      // tray icon mouse events
    private const uint WM_APP_SCANNED = NativeMethods.WM_APP + 2;   // background scan finished

    private const int TimerPoll = 1, TimerDeviceChange = 2;
    private const int PollIntervalMs = 30_000;
    private const int DeviceChangeDelayMs = 2_000;  // let a newly connected controller settle
    private const int HoverRefreshSeconds = 10;
    private const int LowBatteryPercent = 15, LowBatteryResetPercent = 20;

    private const int MenuRefresh = 100, MenuStartWithWindows = 101, MenuPlayStationReports = 102, MenuExit = 103, MenuRainbow = 104;
    private const string WindowClassName = "ConMonTrayWindow";

    private readonly ControllerScanner scanner = new();
    private readonly RainbowLightbar rainbow = new();
    private readonly AutoResetEvent scanRequested = new(false);
    private readonly object sync = new();
    private readonly HashSet<string> lowBatteryWarned = new();
    private readonly NativeMethods.WndProc wndProc; // kept alive for the native window

    private IntPtr hwnd;
    private TrayIcon trayIcon;
    private uint taskbarCreatedMessage;
    private List<ControllerStatus> latestScan = new();   // written by the scan thread
    private List<ControllerStatus> controllers = new();  // what the UI shows
    private DateTime lastScanRequestUtc = DateTime.MinValue;
    private string shownIconKey;                         // icon file + theme + size currently shown

    public TrayApp()
    {
        wndProc = WndProc;
    }

    public void Run()
    {
        AppSettings.Initialize();
        scanner.EnablePlayStationFullReports = AppSettings.EnablePlayStationFullReports;

        CreateWindow();
        trayIcon = new TrayIcon(hwnd, (int)WM_APP_TRAY);
        RefreshIcon(forceAdd: true);
        RegisterForDeviceChanges();

        new Thread(ScanLoop, maxStackSize: 256 * 1024) { IsBackground = true, Name = "Scanner" }.Start();
        NativeMethods.SetTimer(hwnd, (IntPtr)TimerPoll, PollIntervalMs, IntPtr.Zero);
        RequestScan();
        if (AppSettings.RainbowLightbar) rainbow.Start();

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }
        rainbow.Stop();
        trayIcon.Dispose();
    }

    private void CreateWindow()
    {
        IntPtr instance = NativeMethods.GetModuleHandle(null);
        var windowClass = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = instance,
            lpszClassName = WindowClassName,
        };
        NativeMethods.RegisterClassEx(ref windowClass);

        // A never-shown popup window: it receives tray, timer and device messages.
        hwnd = NativeMethods.CreateWindowEx(NativeMethods.WS_EX_TOOLWINDOW, WindowClassName, "ConMon", NativeMethods.WS_POPUP,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    }

    private void RegisterForDeviceChanges()
    {
        var filter = new NativeMethods.DEV_BROADCAST_DEVICEINTERFACE
        {
            dbcc_size = Marshal.SizeOf<NativeMethods.DEV_BROADCAST_DEVICEINTERFACE>(),
            dbcc_devicetype = NativeMethods.DBT_DEVTYP_DEVICEINTERFACE,
        };
        NativeMethods.HidD_GetHidGuid(out filter.dbcc_classguid);
        NativeMethods.RegisterDeviceNotification(hwnd, ref filter, NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
    }

    // ---- scanning (background thread) ------------------------------------------------------

    private void ScanLoop()
    {
        while (true)
        {
            scanRequested.WaitOne();
            List<ControllerStatus> result;
            try { result = scanner.Scan(); }
            catch { result = new List<ControllerStatus>(); }
            lock (sync) latestScan = result;
            NativeMethods.PostMessage(hwnd, WM_APP_SCANNED, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void RequestScan()
    {
        lastScanRequestUtc = DateTime.UtcNow;
        scanRequested.Set();
    }

    // ---- window messages -------------------------------------------------------------------

    private IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_APP_TRAY:
                uint mouse = (uint)lParam.ToInt64() & 0xFFFF;
                if (mouse is NativeMethods.WM_LBUTTONUP or NativeMethods.WM_RBUTTONUP)
                    ShowMenu();
                else if (mouse == NativeMethods.WM_MOUSEMOVE && (DateTime.UtcNow - lastScanRequestUtc).TotalSeconds > HoverRefreshSeconds)
                    RequestScan(); // hovering: refresh so the tooltip is current
                return IntPtr.Zero;

            case WM_APP_SCANNED:
                lock (sync) controllers = latestScan;
                rainbow.DevicesChanged();
                RefreshIcon();
                WarnAboutLowBatteries();
                TrimMemory();
                return IntPtr.Zero;

            case NativeMethods.WM_TIMER:
                if (wParam.ToInt64() == TimerDeviceChange) NativeMethods.KillTimer(h, (IntPtr)TimerDeviceChange);
                RequestScan();
                return IntPtr.Zero;

            case NativeMethods.WM_DEVICECHANGE:
                int change = (int)wParam.ToInt64();
                if (change is NativeMethods.DBT_DEVICEARRIVAL or NativeMethods.DBT_DEVICEREMOVECOMPLETE or NativeMethods.DBT_DEVNODES_CHANGED)
                    NativeMethods.SetTimer(h, (IntPtr)TimerDeviceChange, DeviceChangeDelayMs, IntPtr.Zero); // debounce
                return (IntPtr)1;

            case NativeMethods.WM_SETTINGCHANGE: // light/dark theme switch
                RefreshIcon();
                break;

            case NativeMethods.WM_DESTROY:
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;
        }

        if (taskbarCreatedMessage != 0 && msg == taskbarCreatedMessage)
        {
            RefreshIcon(forceAdd: true); // Explorer restarted: the icon is gone, add it again
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProc(h, msg, wParam, lParam);
    }

    // ---- icon, tooltip, notifications ------------------------------------------------------

    private void RefreshIcon(bool forceAdd = false)
    {
        // The icon shows the controller with the lowest battery.
        ControllerStatus lowest = controllers.OrderBy(c => c.Percent).FirstOrDefault();
        string name = IconLibrary.NameFor(lowest?.Percent ?? -1, charging: lowest != null && lowest.Charging && !lowest.Full);
        bool light = AppSettings.LightTaskbar;
        int size = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
        if (size <= 0) size = 16;

        // Only load an icon when what it shows changes; otherwise just refresh the tooltip.
        string key = $"{name}|{light}|{size}";
        IntPtr icon = IntPtr.Zero;
        if (key != shownIconKey || forceAdd)
        {
            icon = IconLibrary.Load(name, light, size);
            shownIconKey = key;
        }
        trayIcon.Update(icon, BuildTooltip(), forceAdd);
    }

    private string BuildTooltip() => controllers.Count == 0
        ? "ConMon\nNo controllers connected"
        : string.Join("\n", controllers.Select(c => c.Describe()));

    private void WarnAboutLowBatteries()
    {
        foreach (ControllerStatus c in controllers)
        {
            if (c.Charging || c.Percent > LowBatteryResetPercent)
            {
                lowBatteryWarned.Remove(c.Key);
                continue;
            }
            if (c.Percent <= LowBatteryPercent && lowBatteryWarned.Add(c.Key))
                trayIcon.ShowWarning("Controller battery low", c.Describe());
        }
    }

    // ---- menu ------------------------------------------------------------------------------

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (controllers.Count == 0)
            NativeMethods.AppendMenu(menu, NativeMethods.MF_GRAYED, 0, "No controllers connected");
        foreach (ControllerStatus c in controllers)
            NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, 0, c.Describe());
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, null);
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, MenuRefresh, "Refresh now");
        NativeMethods.AppendMenu(menu, Checked(AppSettings.StartWithWindows), MenuStartWithWindows, "Start with Windows");
        NativeMethods.AppendMenu(menu, Checked(scanner.EnablePlayStationFullReports), MenuPlayStationReports,
            "Enable PlayStation battery reports over Bluetooth");
        NativeMethods.AppendMenu(menu, Checked(rainbow.IsRunning), MenuRainbow, "Rainbow Road (Playstation)");
        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, null);
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, MenuExit, "Exit");

        NativeMethods.GetCursorPos(out var point);
        NativeMethods.SetForegroundWindow(hwnd); // so the menu closes when clicking elsewhere
        int command = NativeMethods.TrackPopupMenu(menu,
            NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_NONOTIFY,
            point.X, point.Y, 0, hwnd, IntPtr.Zero);
        NativeMethods.PostMessage(hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        NativeMethods.DestroyMenu(menu);

        switch (command)
        {
            case MenuRefresh:
                RequestScan();
                break;
            case MenuStartWithWindows:
                AppSettings.StartWithWindows = !AppSettings.StartWithWindows;
                break;
            case MenuPlayStationReports:
                bool enable = !scanner.EnablePlayStationFullReports;
                AppSettings.EnablePlayStationFullReports = enable;
                scanner.EnablePlayStationFullReports = enable;
                RequestScan();
                break;
            case MenuRainbow:
                bool on = !rainbow.IsRunning;
                AppSettings.RainbowLightbar = on;
                if (on) rainbow.Start();
                else rainbow.Stop();
                break;
            case MenuExit:
                NativeMethods.DestroyWindow(hwnd);
                break;
        }
        TrimMemory();
    }

    private static uint Checked(bool on) => on ? NativeMethods.MF_CHECKED : NativeMethods.MF_STRING;

    /// <summary>Hand unused pages back to Windows; the app idles at well under 1 MB working set.</summary>
    private static void TrimMemory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        NativeMethods.SetProcessWorkingSetSize(NativeMethods.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
    }
}
