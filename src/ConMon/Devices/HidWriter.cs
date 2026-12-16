using System;
using System.Runtime.InteropServices;
using ConMon.Interop;

namespace ConMon.Devices;

/// <summary>
/// Writes HID output reports with a timeout, using overlapped I/O on an unmanaged buffer
/// (a write to a controller that just went out of range must not block forever).
/// </summary>
internal sealed class HidWriter : IDisposable
{
    private readonly IntPtr handle, completedEvent, overlapped, nativeBuffer;
    private readonly int capacity;

    private HidWriter(IntPtr handle, int capacity)
    {
        this.handle = handle;
        this.capacity = capacity;
        nativeBuffer = Marshal.AllocHGlobal(capacity);
        overlapped = Marshal.AllocHGlobal(32); // sizeof(OVERLAPPED) on 64-bit; 20 on 32-bit
        completedEvent = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
    }

    /// <summary>Opens a device for writing, shared with other apps. Null if it cannot be opened.</summary>
    public static HidWriter Open(string path, int reportLength)
    {
        IntPtr handle = HidEnumerator.Open(path, NativeMethods.GENERIC_WRITE, overlapped: true);
        if (handle == NativeMethods.INVALID_HANDLE_VALUE) return null;
        return new HidWriter(handle, Math.Max(reportLength, 64));
    }

    /// <summary>Writes one report (report[0] = report id). Returns false on error or timeout.</summary>
    public bool Write(byte[] report, int length, int timeoutMs)
    {
        length = Math.Min(length, capacity);
        Marshal.Copy(report, 0, nativeBuffer, length);

        // OVERLAPPED: Internal, InternalHigh (ULONG_PTR), Offset, OffsetHigh (DWORD), hEvent (HANDLE)
        int p = IntPtr.Size;
        Marshal.WriteIntPtr(overlapped, 0, IntPtr.Zero);
        Marshal.WriteIntPtr(overlapped, p, IntPtr.Zero);
        Marshal.WriteInt32(overlapped, 2 * p, 0);
        Marshal.WriteInt32(overlapped, 2 * p + 4, 0);
        Marshal.WriteIntPtr(overlapped, 2 * p + 8, completedEvent);
        NativeMethods.ResetEvent(completedEvent);

        int transferred;
        if (!NativeMethods.WriteFile(handle, nativeBuffer, length, IntPtr.Zero, overlapped))
        {
            if (Marshal.GetLastWin32Error() != NativeMethods.ERROR_IO_PENDING) return false;
            if (NativeMethods.WaitForSingleObject(completedEvent, timeoutMs) != NativeMethods.WAIT_OBJECT_0)
            {
                // Cancel and wait for the cancellation, so the buffer is no longer in use.
                NativeMethods.CancelIo(handle);
                NativeMethods.GetOverlappedResult(handle, overlapped, out transferred, true);
                return false;
            }
        }
        return NativeMethods.GetOverlappedResult(handle, overlapped, out transferred, false);
    }

    /// <summary>Sends the report over the control channel instead (a fallback for drivers that refuse WriteFile).</summary>
    public bool SetOutputReport(byte[] report, int length) => NativeMethods.HidD_SetOutputReport(handle, report, length);

    public void Dispose()
    {
        NativeMethods.CloseHandle(handle);
        NativeMethods.CloseHandle(completedEvent);
        Marshal.FreeHGlobal(overlapped);
        Marshal.FreeHGlobal(nativeBuffer);
    }
}
