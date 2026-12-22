using System;
using System.Collections.Generic;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace LibreHardwareMonitor.KernelDriver;

public static class HardwareDriver
{
    private static readonly object _syncRoot = new();

    // Every open driver. One whose session has closed stays here while a read still uses it.
    private static readonly List<OpenDriver> _openDrivers = new();
    private static OpenDriver _instance;
    private static int _computerSessions;
    private static Computer _switchingComputer;
    private static HardwareDriverKind _kind;

    static HardwareDriver()
    {
        // A read that hangs ends with the process. HAWK would then leave its service running, and could not open at the next start.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CloseLeftovers();
    }

    /// <summary>
    /// Gets or sets the driver selected for computer sessions.
    /// </summary>
    /// <exception cref="InvalidOperationException">The selection changes during an open computer session.</exception>
    public static HardwareDriverKind Kind
    {
        get
        {
            lock (_syncRoot)
            {
                return _kind;
            }
        }
        set
        {
            lock (_syncRoot)
            {
                if (value == _kind)
                    return;

                ThrowIfAnyComputerSession(null);
                SetKind(value);
            }
        }
    }

    internal static IHardwareDriver Instance
    {
        get
        {
            lock (_syncRoot)
            {
                return GetInstance().Driver;
            }
        }
    }

    /// <summary>
    /// Gets or sets what creates a driver. Tests replace it.
    /// </summary>
    internal static Func<HardwareDriverKind, IHardwareDriver> Factory { get; set; } = CreateDriver;

    /// <summary>
    /// Keeps the current driver open for a user that can outlive the session. The last one to let go closes it.
    /// </summary>
    /// <param name="driver">The current driver.</param>
    /// <returns>The user's share, to dispose when it is done.</returns>
    internal static IDisposable Share(out IHardwareDriver driver)
    {
        lock (_syncRoot)
        {
            OpenDriver instance = GetInstance();
            instance.Users++;

            driver = instance.Driver;
            return new DriverShare(instance);
        }
    }

    internal static Hawk.DeviceHost GetStorageDeviceHost()
    {
        lock (_syncRoot)
        {
            return !Software.OperatingSystem.IsUnix && Instance is Hawk.HardwareDriver hawk
                ? hawk.StorageDeviceHost
                : null;
        }
    }

    internal static void BeginComputerDriverSwitch(Computer computer)
    {
        lock (_syncRoot)
        {
            if (_switchingComputer != null || _computerSessions != 1)
                throw new InvalidOperationException("Close other computer sessions before switching the hardware driver.");

            _switchingComputer = computer;
        }
    }

    internal static bool IsCurrentDriverAvailable()
    {
        lock (_syncRoot)
            return _instance?.Driver.TryOpen() == true;
    }

    internal static void ResetFailedOpen()
    {
        lock (_syncRoot)
        {
            if (_instance?.Driver is Hawk.HardwareDriver hawk)
                hawk.ResetFailedOpen();
        }
    }

    internal static void SetComputerDriverKind(Computer computer, HardwareDriverKind kind)
    {
        lock (_syncRoot)
        {
            ThrowIfAnyComputerSession(computer);
            SetKind(kind);
        }
    }

    internal static void EndComputerDriverSwitch()
    {
        lock (_syncRoot)
        {
            _switchingComputer = null;
        }
    }

    internal static void OpenComputerSession(Computer computer)
    {
        lock (_syncRoot)
        {
            if (_switchingComputer != null && _switchingComputer != computer)
                throw new InvalidOperationException("A computer session is switching the hardware driver.");

            if (_computerSessions == 0)
            {
                try
                {
                    if (Software.OperatingSystem.IsWindows8OrGreater)
                        Mutexes.Open();

                    OpCode.Open();
                }
                catch
                {
                    CloseComputerResources();
                    throw;
                }
            }

            ++_computerSessions;
        }
    }

    internal static void CloseComputerSession()
    {
        lock (_syncRoot)
        {
            if (--_computerSessions == 0)
                CloseComputerResources();
        }
    }

    /// <summary>
    /// Releases the selected driver after all computer sessions have closed.
    /// </summary>
    /// <exception cref="InvalidOperationException">A computer session is still open.</exception>
    public static void Close()
    {
        lock (_syncRoot)
        {
            ThrowIfAnyComputerSession(null);
            DisposeDriver();
        }
    }

    private static void ThrowIfAnyComputerSession(Computer computer)
    {
        if (_computerSessions != 0 || (_switchingComputer != null && _switchingComputer != computer))
            throw new InvalidOperationException("Close all computer sessions before changing or closing the hardware driver.");
    }

    private static void SetKind(HardwareDriverKind kind)
    {
        if (_kind == kind)
            return;

        DisposeDriver();
        _kind = kind;
    }

    private static void CloseComputerResources()
    {
        try
        {
            DisposeDriver();
        }
        finally
        {
            try
            {
                OpCode.Close();
            }
            finally
            {
                Mutexes.Close();
            }
        }
    }

    private static OpenDriver GetInstance()
    {
        if (_instance == null)
        {
            // HAWK opens only once in a process. So a session that starts while an old read still uses the driver takes it over.
            _instance = _openDrivers.Find(driver => driver.Kind == _kind);

            if (_instance == null)
            {
                _instance = new OpenDriver(_kind, Factory(_kind));
                _openDrivers.Add(_instance);
            }

            _instance.Users++;
        }

        return _instance;
    }

    private static void DisposeDriver()
    {
        OpenDriver driver = _instance;
        _instance = null;

        if (driver != null)
            Release(driver);
    }

    // A driver closes under the lock, so that no session opens it again before it is gone.
    private static void Release(OpenDriver driver)
    {
        if (--driver.Users > 0)
            return;

        _openDrivers.Remove(driver);
        driver.Driver.Dispose();
    }

    internal static IHardwareDriver CreateDriver(HardwareDriverKind driverKind)
    {
        return driverKind switch
        {
            HardwareDriverKind.PawnIo => new PawnIo.HardwareDriver(),
            _ => new Hawk.HardwareDriver()
        };
    }

    /// <summary>
    /// Closes the drivers that a read still uses although their session has closed. Only the end of the process calls this.
    /// </summary>
    internal static void CloseLeftovers()
    {
        // Never hold up the end of the process.
        if (!Monitor.TryEnter(_syncRoot, 1000))
            return;

        try
        {
            foreach (OpenDriver driver in _openDrivers)
            {
                if (driver != _instance)
                    driver.Driver.Dispose();
            }
        }
        catch
        {
            // The process ends anyway.
        }
        finally
        {
            Monitor.Exit(_syncRoot);
        }
    }

    private sealed class OpenDriver
    {
        public OpenDriver(HardwareDriverKind kind, IHardwareDriver driver)
        {
            Kind = kind;
            Driver = driver;
        }

        public HardwareDriverKind Kind { get; }

        public IHardwareDriver Driver { get; }

        /// <summary>
        /// Gets or sets the number of shares. The open sessions have one together.
        /// </summary>
        public int Users { get; set; }
    }

    private sealed class DriverShare : IDisposable
    {
        private OpenDriver _driver;

        public DriverShare(OpenDriver driver) => _driver = driver;

        public void Dispose()
        {
            lock (_syncRoot)
            {
                OpenDriver driver = _driver;
                _driver = null;

                if (driver != null)
                    Release(driver);
            }
        }
    }
}
