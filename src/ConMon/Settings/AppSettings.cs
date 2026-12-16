using System;
using System.Reflection;
using Microsoft.Win32;

namespace ConMon.Settings;

/// <summary>User settings, stored in the registry under HKCU.</summary>
internal static class AppSettings
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppKeyPath = @"Software\ConMon";
    private const string RunValueName = "ConMon";
    private const string ThemeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static string ExePath => Assembly.GetEntryAssembly().Location;

    /// <summary>
    /// First run: enable start with Windows. Later runs: keep the startup entry pointing at the
    /// current exe in case it was moved or rebuilt elsewhere.
    /// </summary>
    public static void Initialize()
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(AppKeyPath);
        if (key.GetValue("Initialized") == null)
        {
            StartWithWindows = true;
            key.SetValue("Initialized", 1, RegistryValueKind.DWord);
        }
        else if (StartWithWindows)
        {
            StartWithWindows = true;
        }
    }

    public static bool StartWithWindows
    {
        get
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) != null;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (value) key.SetValue(RunValueName, $"\"{ExePath}\"");
            else key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Switch PlayStation controllers on Bluetooth to full reports so their battery can be read.</summary>
    public static bool EnablePlayStationFullReports
    {
        get
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(AppKeyPath);
            object value = key?.GetValue("WakeSony");
            return value == null || Convert.ToInt32(value) != 0;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(AppKeyPath);
            key.SetValue("WakeSony", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    /// <summary>"Rainbow road": cycle the lightbar colour of PlayStation controllers.</summary>
    public static bool RainbowLightbar
    {
        get
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(AppKeyPath);
            object value = key?.GetValue("RainbowLightbar");
            return value != null && Convert.ToInt32(value) != 0;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(AppKeyPath);
            key.SetValue("RainbowLightbar", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    /// <summary>Whether the taskbar uses the light theme.</summary>
    public static bool LightTaskbar
    {
        get
        {
            try
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(ThemeKeyPath);
                object value = key?.GetValue("SystemUsesLightTheme");
                return value != null && Convert.ToInt32(value) != 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
