using System;
using System.Threading;
using ConMon.Controllers;
using ConMon.Diagnostics;
using ConMon.Interop;
using ConMon.Tray;

namespace ConMon;

internal static class Program
{
    private const string SingleInstanceMutex = @"Local\ConMon.SingleInstance";

    /// <summary>
    /// <c>ConMon.exe</c>         run in the tray (one instance per user)<br/>
    /// <c>ConMon.exe --dump</c>  print detected controllers and diagnostics
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--dump") return Dump();

        using var mutex = new Mutex(true, SingleInstanceMutex, out bool firstInstance);
        if (!firstInstance) return 0;
        new TrayApp().Run();
        return 0;
    }

    private static int Dump()
    {
        NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
        DebugLog.Start();
        var controllers = new ControllerScanner().Scan();

        Console.Write(DebugLog.Text);
        Console.WriteLine("---");
        if (controllers.Count == 0) Console.WriteLine("No controllers with battery info found.");
        foreach (ControllerStatus c in controllers) Console.WriteLine(c.Describe());
        return 0;
    }
}
