// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Xunit;
using PawnIoModule = LibreHardwareMonitor.KernelDriver.PawnIo.PawnIo;

namespace LibreHardwareMonitor.Tests;

public sealed class PawnIoHandleTests
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A pipe stands in for the driver. Windows runs one call at a time on such a handle, so a read without data makes the call of the module hang in the kernel.
    /// </summary>
    [Fact]
    public void ModuleThatClosesDuringACall_KeepsItsHandleUntilTheCallReturns()
    {
        string name = $"LibreHardwareMonitor.PawnIoHandleTests.{Guid.NewGuid():N}";
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut);
        SafeFileHandle handle = File.OpenHandle($@"\\.\pipe\{name}", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        server.WaitForConnection();
        IntPtr number = handle.DangerousGetHandle();
        var module = new PawnIoModule(handle);

        int result = 0;
        Thread reader = StartCallThatHangs(() => ReadFile(number, new byte[1], 1, out _, IntPtr.Zero));
        Thread caller = StartCallThatHangs(() => result = module.ExecuteHr("fixture", [], 0, new long[1], 1, out _));

        // Closing the handle itself would wait for the call.
        var closer = new Thread(module.Close) { IsBackground = true };
        closer.Start();
        bool closedAtOnce = closer.Join(TimeSpan.FromSeconds(2));
        bool isOpen = GetHandleInformation(number, out _);
        server.WriteByte(1);

        Assert.True(closedAtOnce, "Closing the module waited for the call.");
        Assert.True(isOpen, "The handle closed during the call.");
        Assert.True(reader.Join(_patience));
        Assert.True(caller.Join(_patience));
        Assert.NotEqual(0, result);

        // The pipe ends when its handle closes.
        Assert.False(module.IsLoaded);
        Assert.Equal(-1, server.ReadByte());
    }

    [Fact]
    public void ClosedModule_ReportsAnInvalidHandle()
    {
        string path = Path.GetTempFileName();
        try
        {
            var module = new PawnIoModule(File.OpenHandle(path));
            Assert.True(module.IsLoaded);
            module.Close();

            Assert.Equal(new long[] { 0, 0 }, module.Execute("fixture", [1], 2));
            Assert.Equal(unchecked((int)0x80070006), module.ExecuteHr("fixture", [1], 1, new long[1], 1, out _)); // ERROR_INVALID_HANDLE
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Runs a call on a thread of its own and returns when that thread waits in the kernel.
    /// </summary>
    private static Thread StartCallThatHangs(Action call)
    {
        uint id = 0;
        var thread = new Thread(() =>
        {
            Volatile.Write(ref id, GetCurrentThreadId());
            call();
        }) { IsBackground = true };
        thread.Start();

        Assert.True(SpinWait.SpinUntil(() =>
        {
            Thread.Sleep(10);
            using Process process = Process.GetCurrentProcess();
            return process.Threads.Cast<ProcessThread>().Any(item => item.Id == Volatile.Read(ref id) && item is { ThreadState: System.Diagnostics.ThreadState.Wait, WaitReason: ThreadWaitReason.Executive });
        }, _patience), "The call did not hang.");

        return thread;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(IntPtr handle, byte[] buffer, uint count, out uint read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetHandleInformation(IntPtr handle, out uint flags);
}
