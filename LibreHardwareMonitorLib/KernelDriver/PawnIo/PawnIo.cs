using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using PInvoke = Windows.Win32.PInvoke;

namespace LibreHardwareMonitor.KernelDriver.PawnIo;

public class PawnIo
{
    private const uint DEVICE_TYPE = 41394u << 16;
    private const int FN_NAME_LENGTH = 32;
    private const uint IOCTL_PIO_EXECUTE_FN = 0x841 << 2;
    private const uint IOCTL_PIO_LOAD_BINARY = 0x821 << 2;

    private readonly SafeFileHandle _handle;

    /// <summary>
    /// Reads the installed PawnIO version from the registry. PawnIO is a Windows driver interface, so Unix skips the probe: registry access throws
    /// <see cref="PlatformNotSupportedException" /> there.
    /// </summary>
    internal static Version FindInstalledVersion(bool isUnix)
    {
        if (isUnix)
            return null;

        using RegistryKey subKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");

        if (Version.TryParse(subKey?.GetValue("DisplayVersion") as string, out Version version))
        {
            return version;
        }
        using RegistryKey registryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey subKeyWow64 = registryKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");

        return Version.TryParse(subKeyWow64?.GetValue("DisplayVersion") as string, out version) ? version : null;
    }

    internal PawnIo(SafeFileHandle handle) => _handle = handle;

    /// <summary>
    /// Gets a value indicating whether PawnIO is installed on the system.
    /// </summary>
    public static bool IsInstalled => Version is not null;

    /// <summary>
    /// Retrieves the version information for the installed PawnIO.
    /// </summary>
    public static Version Version => FindInstalledVersion(Software.OperatingSystem.IsUnix);

    /// <summary>
    /// Gets a value indicating whether the underlying handle is currently valid and open.
    /// </summary>
    public bool IsLoaded => _handle is
    {
        IsInvalid: false,
        IsClosed: false
    };

    public void Close()
    {
        _handle?.Dispose();
    }

    public unsafe long[] Execute(string name, long[] input, int outLength)
    {
        if (IsLoaded)
        {
            byte[] output = new byte[outLength * sizeof(long)];
            byte[] totalInput = new byte[(input.Length * sizeof(long)) + FN_NAME_LENGTH];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes(name), 0, totalInput, 0, Math.Min(FN_NAME_LENGTH - 1, name.Length));
            Buffer.BlockCopy(input, 0, totalInput, FN_NAME_LENGTH, input.Length * sizeof(long));

            uint read = 0;

            fixed (byte* pIn = totalInput, pOut = output)
            {
                if (TryExecute(pIn, (uint)totalInput.Length, pOut, (uint)output.Length, &read, out _))
                {
                    long[] outp = new long[read / sizeof(long)];
                    Buffer.BlockCopy(output, 0, outp, 0, (int)read);
                    return outp;
                }
            }
        }

        return new long[outLength];
    }

    public unsafe int ExecuteHr(string name, long[] inBuffer, uint inSize, long[] outBuffer, uint outSize, out uint returnSize)
    {
        if (inBuffer.Length < inSize)
            throw new ArgumentOutOfRangeException(nameof(inSize));

        if (outBuffer.Length < outSize)
            throw new ArgumentOutOfRangeException(nameof(outSize));

        if (!IsLoaded)
        {
            returnSize = 0;
            return unchecked((int)0x80070006); // HRESULT_FROM_WIN32(ERROR_INVALID_HANDLE)
        }

        uint read = 0;
        byte[] output = new byte[outSize * sizeof(long)];

        int inputByteCount = checked((int)inSize * sizeof(long));
        byte[] totalInput = new byte[checked(FN_NAME_LENGTH + inputByteCount)];

        Buffer.BlockCopy(Encoding.ASCII.GetBytes(name), 0, totalInput, 0, Math.Min(FN_NAME_LENGTH - 1, name.Length));
        Buffer.BlockCopy(inBuffer, 0, totalInput, FN_NAME_LENGTH, inputByteCount);

        fixed (byte* pIn = totalInput, pOut = output)
        {
            if (TryExecute(pIn, (uint)totalInput.Length, pOut, (uint)output.Length, &read, out WIN32_ERROR error))
            {
                Buffer.BlockCopy(output, 0, outBuffer, 0, Math.Min((int)read, outBuffer.Length * sizeof(long)));
                returnSize = read / sizeof(long);
                return 0;
            }

            returnSize = 0;
            return PInvoke.HRESULT_FROM_WIN32(error);
        }
    }

    /// <summary>
    /// Calls the module. The handle stays open until the call returns, also if another thread closes the module meanwhile. Otherwise Windows could give its number to another file.
    /// </summary>
    private unsafe bool TryExecute(byte* input, uint inputSize, byte* output, uint outputSize, uint* read, out WIN32_ERROR error)
    {
        bool isHeld = false;

        try
        {
            _handle.DangerousAddRef(ref isHeld);

            bool succeeded = PInvoke.DeviceIoControl((HANDLE)_handle.DangerousGetHandle(), (uint)ControlCode.Execute, input, inputSize, output, outputSize, read, null);
            error = succeeded ? WIN32_ERROR.ERROR_SUCCESS : (WIN32_ERROR)Marshal.GetLastWin32Error();
            return succeeded;
        }
        catch (ObjectDisposedException)
        {
            error = WIN32_ERROR.ERROR_INVALID_HANDLE;
            return false;
        }
        finally
        {
            if (isHeld)
                _handle.DangerousRelease();
        }
    }

    /// <summary>
    /// Checks whether the current process can open the PawnIO device on Windows.
    /// </summary>
    /// <returns>Whether the device handle opened successfully.</returns>
    public static bool CanOpenDevice()
    {
        if (Software.OperatingSystem.IsUnix)
            return false;

        using SafeFileHandle handle = OpenDevice();
        return !handle.IsInvalid;
    }

    private static SafeFileHandle OpenDevice() =>
        PInvoke.CreateFile(@"\\?\GLOBALROOT\Device\PawnIO",
                           (uint)FileAccess.ReadWrite,
                           FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
                           null,
                           FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                           FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL);

    internal static PawnIo LoadModuleFromResource(Assembly assembly, string resourceName) =>
        LoadModuleFromResource(assembly, resourceName, Software.OperatingSystem.IsUnix);

    internal static unsafe PawnIo LoadModuleFromResource(Assembly assembly, string resourceName, bool isUnix)
    {
        // Opening the device is a Windows P/Invoke and throws DllNotFoundException on Unix.
        // Return a not-loaded module, exactly like a Windows machine without PawnIO.
        if (isUnix)
            return new PawnIo(null);

        SafeFileHandle handle = OpenDevice();

        if (handle.IsInvalid)
        {
            handle.Dispose();
            return new PawnIo(null);
        }

        byte[] bin;
        try
        {
            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    handle.Dispose();
                    return new PawnIo(null);
                }

                using MemoryStream memory = new();
                stream.CopyTo(memory);
                bin = memory.ToArray();
            }
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        fixed (byte* pIn = bin)
        {
            if (PInvoke.DeviceIoControl((HANDLE)handle.DangerousGetHandle(), (uint)ControlCode.LoadBinary, pIn, (uint)bin.Length, null, 0u, null, null))
                return new PawnIo(handle);
        }

        handle.Dispose();
        return new PawnIo(null);
    }

    private enum ControlCode : uint
    {
        LoadBinary = DEVICE_TYPE | IOCTL_PIO_LOAD_BINARY,
        Execute = DEVICE_TYPE | IOCTL_PIO_EXECUTE_FN
    }
}
