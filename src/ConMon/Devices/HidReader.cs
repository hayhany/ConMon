using System;
using System.Runtime.InteropServices;
using ConMon.Interop;

namespace ConMon.Devices;

/// <summary>
/// Reads HID input reports with a timeout, using overlapped I/O on unmanaged buffers
/// (so nothing is pinned or moved by the GC while a read is pending).
/// </summary>
internal sealed class HidReader : IDisposable
{
    private readonly IntPtr handle, completedEvent, overlapped, nativeBuffer;
    private readonly int length;

    /// <summary>The last report read (valid up to the length <see cref="Read"/> returned).</summary>
    public byte[] Buffer { get; }

    /// <param name="handle">A handle opened with FILE_FLAG_OVERLAPPED; owned (closed) by the reader.</param>
    public HidReader(IntPtr handle, int reportLength)
    {
        this.handle = handle;
        length = Math.Max(reportLength, 64);
        Buffer = new byte[length];
        nativeBuffer = Marshal.AllocHGlobal(length);
        overlapped = Marshal.AllocHGlobal(32); // sizeof(OVERLAPPED) on 64-bit; 20 on 32-bit
        completedEvent = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
    }

    /// <summary>Reads one report. Returns its length, 0 on timeout, -1 on error.</summary>
    public int Read(int timeoutMs)
    {
        // OVERLAPPED: Internal, InternalHigh (ULONG_PTR), Offset, OffsetHigh (DWORD), hEvent (HANDLE)
        int p = IntPtr.Size;
        Marshal.WriteIntPtr(overlapped, 0, IntPtr.Zero);
        Marshal.WriteIntPtr(overlapped, p, IntPtr.Zero);
        Marshal.WriteInt32(overlapped, 2 * p, 0);
        Marshal.WriteInt32(overlapped, 2 * p + 4, 0);
        Marshal.WriteIntPtr(overlapped, 2 * p + 8, completedEvent);
        NativeMethods.ResetEvent(completedEvent);

        int transferred;
        if (!NativeMethods.ReadFile(handle, nativeBuffer, length, IntPtr.Zero, overlapped))
        {
            if (Marshal.GetLastWin32Error() != NativeMethods.ERROR_IO_PENDING) return -1;
            if (NativeMethods.WaitForSingleObject(completedEvent, timeoutMs) != NativeMethods.WAIT_OBJECT_0)
            {
                // Cancel and wait for the cancellation, so the buffer is no longer in use.
                NativeMethods.CancelIo(handle);
                NativeMethods.GetOverlappedResult(handle, overlapped, out transferred, true);
                return 0;
            }
        }
        if (!NativeMethods.GetOverlappedResult(handle, overlapped, out transferred, false)) return -1;
        Marshal.Copy(nativeBuffer, Buffer, 0, Math.Min(transferred, length));
        return transferred;
    }

    public void Dispose()
    {
        NativeMethods.CloseHandle(handle);
        NativeMethods.CloseHandle(completedEvent);
        Marshal.FreeHGlobal(overlapped);
        Marshal.FreeHGlobal(nativeBuffer);
    }
}
