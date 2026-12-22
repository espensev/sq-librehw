// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using HidSharp;

namespace LibreHardwareMonitor.Hardware.Psu.Corsair;

/*
 * Other programs read the same PSU, and some of them do not take the shared lock. Every open handle gets every reply, so their replies arrive here too. The rail that they select
 * is the one that we read. When two requests meet, the PSU answers only one of them. To a command that it does not have, the HX1500i repeats its last reply, or says nothing.
 *
 * A reply proves only that the PSU answered this command, for someone. It names neither the rail nor the program that asked.
 */
internal static class UsbApi
{
    // A reply takes 3 ms. Measured on an HX1500i that two other programs read as well: 1243 of 1254 commands were answered at once, and the other 11 when they were sent again.
    private const int ReplyTimeout = 50;
    private const int WriteTimeout = 250;
    private const int MaxSends = 3;
    private const int MaxRepliesPerSend = 32;
    private const int MaxRailTries = 8;
    private const int MaxFitTries = 3;

    public enum Command : byte
    {
        SELECT_RAIL = 0x00, /* expects length 2 */
        RAIL_VOLTS_HCRIT = 0x40, /* the rest of the commands expect length 3 */
        RAIL_VOLTS_LCRIT = 0x44,
        RAIL_AMPS_HCRIT = 0x46,
        TEMP_HCRIT = 0x4F,
        IN_VOLTS = 0x88,
        IN_AMPS = 0x89,
        RAIL_VOLTS = 0x8B,
        RAIL_AMPS = 0x8C,
        TEMP0 = 0x8D,
        TEMP1 = 0x8E,
        FAN_RPM = 0x90,
        RAIL_WATTS = 0x96,
        VEND_STR = 0x99,
        PROD_STR = 0x9A,
        TOTAL_UPTIME = 0xD1,
        UPTIME = 0xD2,
        OCPMODE = 0xD8,
        TOTAL_WATTS = 0xEE,
        INIT = 0xFE
    }

    [Flags]
    public enum OptionalCommands
    {
        None = 0x0,
        InputCurrent = 0x1
    }

    public static void Init(Connection psu)
    {
        /*
         * PSU_CMD_INIT uses swapped length/command and expects 2 parameter bytes, this command
         * actually generates a reply, but we don't need it
         */
        SendCommand(psu, (byte)Command.INIT, (Command)3);
    }

    /// <summary>
    /// Reads a value of the whole PSU. It is the same value if another program asked for it. A PSU that says nothing is taken for unreachable, unless it may lack the command.
    /// </summary>
    public static float? GetValue(Connection psu, Command cmd, bool optional = false)
    {
        return ToValue(cmd, SendCommand(psu, 3, cmd, 0, optional).Data);
    }

    /// <summary>
    /// Reads the voltage, the current and the power of one rail. Current and power are null if they cannot confirm each other, and all three if the rail cannot be read undisturbed.
    /// </summary>
    /// <remarks>
    /// <see cref="GetRailValues" /> can still take a value of another rail: the PSU loses our request, and a late reply to the same command of another program arrives in its place. Then amps
    /// and watts hardly ever fit each other.
    /// </remarks>
    public static float?[] GetRail(Connection psu, byte rail)
    {
        float? volts = null;
        for (int i = 0; i < MaxFitTries; i++)
        {
            float?[] values = GetRailValues(psu, rail, Command.RAIL_AMPS, Command.RAIL_WATTS);
            volts = values[0];
            if (values[0] is not { } ownVolts || values[1] is not { } amps || values[2] is not { } watts)
                break;

            if (Fit(rail, ownVolts * amps, watts))
                return values;
        }

        return [volts, null, null];
    }

    /// <summary>
    /// Tells whether volts x amps and watts can be from the same rail. They are two readings, 3 ms apart, and the load can change in between.
    /// </summary>
    /// <remarks>
    /// The limits come from logs of an HX1500i. In 15,443 rows of this driver the smaller one was never below 55% of the larger one on +12V, and never below 90% on the other rails. In 2.0
    /// million rows before it, 0.08% of the +12V readings lay below 50%. Each of those costs another try. Below 12 W and 2 W the steps of the readings are too coarse to tell.
    /// </remarks>
    private static bool Fit(byte rail, float voltsTimesAmps, float watts)
    {
        (float share, float difference) = rail == 0 ? (0.5f, 12f) : (0.75f, 2f);

        return Math.Abs(voltsTimesAmps - watts) <= difference || Math.Min(voltsTimesAmps, watts) >= share * Math.Max(voltsTimesAmps, watts);
    }

    /// <summary>
    /// Reads the voltage of one rail, and then the values of the given commands. All of them are null if other programs disturb every try.
    /// </summary>
    /// <remarks>
    /// A reply does not name its rail, but the voltage tells the rails apart. So it is read before and after the other values. They count only if both voltages are this rail's and no other
    /// reply arrived in between. That shows which rail was selected. It does not show who asked for a value.
    /// </remarks>
    private static float?[] GetRailValues(Connection psu, byte rail, params Command[] commands)
    {
        for (int i = 0; i < MaxRailTries; i++)
        {
            SendCommand(psu, 2, Command.SELECT_RAIL, rail);
            Reply first = SendCommand(psu, 3, Command.RAIL_VOLTS);
            Reply[] replies = Array.ConvertAll(commands, command => SendCommand(psu, 3, command, 0, true));
            Reply last = SendCommand(psu, 3, Command.RAIL_VOLTS);

            if (IsRail(first) && IsRail(last) && replies.All(reply => reply.Data == null || reply.CameAlone))
                return [ToValue(Command.RAIL_VOLTS, first.Data), .. replies.Select((reply, index) => ToValue(commands[index], reply.Data))];

            if (first.Data == null || last.Data == null)
                break;
        }

        return new float?[commands.Length + 1];

        // The borders lie halfway between 12 V, 5 V and 3.3 V. So a rail that is far off its nominal voltage still counts and is shown.
        bool IsRail(Reply voltage) => voltage.CameAlone && ToValue(Command.RAIL_VOLTS, voltage.Data) is { } volts && (volts > 8.5f ? 0 : volts > 4.15f ? 1 : 2) == rail;
    }

    private static float? ToValue(Command cmd, byte[] data)
    {
        if (data == null)
            return null;

        /*
         * the biggest value here comes from the uptime command and to exceed MAXINT total uptime
         * needs to be about 68 years, the rest are u16 values and the biggest value coming out of
         * the LINEAR11 conversion are the watts values which are about 1200 for the strongest psu
         * supported (HX1200i)
         */
        int tmp = BitConverter.ToInt32(data, 0); // ((int)data[3] << 24) + (data[2] << 16) + (data[1] << 8) + data[0];
        return cmd switch
        {
            Command.RAIL_VOLTS_HCRIT or Command.RAIL_VOLTS_LCRIT or Command.RAIL_AMPS_HCRIT or Command.TEMP_HCRIT or Command.IN_VOLTS or Command.IN_AMPS or Command.RAIL_VOLTS or Command.RAIL_AMPS
                or Command.TEMP0 or Command.TEMP1 or Command.FAN_RPM or Command.RAIL_WATTS or Command.TOTAL_WATTS => Linear11ToFloat32((ushort)tmp), // Linear11ToInt((ushort)tmp, 1000000);
            Command.TOTAL_UPTIME or Command.UPTIME or Command.OCPMODE => tmp,
            _ => null
        };
    }

    public static Criticals GetCriticals(Connection psu)
    {
        Criticals res = new();
        const byte tempCount = 2;
        res.TempMax = new float?[tempCount];

        for (byte rail = 0; rail < tempCount; rail++)
            res.TempMax[rail] = GetValue(psu, Command.TEMP_HCRIT, optional: true);

        const byte railCount = 3; /* 3v + 5v + 12v */
        res.VoltageMin = new float?[railCount];
        res.VoltageMax = new float?[railCount];
        res.CurrentMax = new float?[railCount];

        for (byte rail = 0; rail < railCount; rail++)
        {
            float?[] limits = GetRailValues(psu, rail, Command.RAIL_VOLTS_HCRIT, Command.RAIL_VOLTS_LCRIT, Command.RAIL_AMPS_HCRIT);
            res.VoltageMax[rail] = limits[1];
            res.VoltageMin[rail] = limits[2];
            res.CurrentMax[rail] = limits[3];
        }

        return res;
    }

    public static OptionalCommands GetOptionalCommands(Connection psu)
    {
        OptionalCommands res = OptionalCommands.None;

        if (GetValue(psu, Command.IN_AMPS, optional: true).HasValue)
            res |= OptionalCommands.InputCurrent;

        return res;
    }

    public static FirmwareInfo FwInfo(Connection psu)
    {
        byte[] vendorArr = SendCommand(psu, 3, Command.VEND_STR).Data ?? throw new ProtocolError(psu.Device, "Can't read vendor string");
        byte[] productArr = SendCommand(psu, 3, Command.PROD_STR).Data ?? throw new ProtocolError(psu.Device, "Can't read product");

        static string ArrayToString(byte[] ar)
        {
            return Encoding.ASCII.GetString(ar.TakeWhile(x => x != 0).ToArray());
        }

        return new FirmwareInfo { Vendor = ArrayToString(vendorArr), Product = ArrayToString(productArr) };
    }

    /// <summary>
    /// Sends a command and skips the replies to others until its own arrives. The reply has no data if there was none.
    /// </summary>
    /// <exception cref="TimeoutException">There was no reply at all, and the command is not optional. Or the time of the connection is up.</exception>
    private static Reply SendCommand(Connection psu, byte length, Command cmd, byte arg = 0, bool optional = false)
    {
        /*
         * Corsair protocol for PSUs
         *
         * message size = 64 bytes (request and response, little endian)
         * request:
         *	[length][command][param0][param1][paramX]...
         * reply:
         *	[echo of length][echo of command][data0][data1][dataX]...
         *
         *	- commands are byte sized opcodes
         *	- length is the sum of all bytes of the commands/params
         *	- the micro-controller of most of these PSUs support concatenation in the request and reply,
         *	  but it is better to not rely on this (it is also hard to parse)
         *	- the driver uses raw events to be accessible from userspace (though this is not really
         *	  supported, it is just there for convenience, may be removed in the future)
         *	- a reply always start with the length and command in the same order the request used it
         *	- length of the reply data is specific to the command used
         *	- some of the commands work on a rail and can be switched to a specific rail (0 = 12v,
         *	  1 = 5v, 2 = 3.3v)
         *	- the format of the init command 0xFE is swapped length/command bytes
         *	- parameter bytes amount and values are specific to the command (rail setting is the only
         *	  for now that uses non-zero values)
         *	- there are much more commands, especially for configuring the device, but they are not
         *	  supported because a wrong command/length can lockup the micro-controller
         *	- the driver supports debugfs for values not fitting into the hwmon class
         *	- not every device class (HXi, RMi or AXi) supports all commands
         *	- it is a pure sensors reading driver (will not support configuring)
         */

        const int cmdBufferSize = 64;
        const int replySize = 16;

        byte[] cmdBuffer = new byte[cmdBufferSize + 1];
        cmdBuffer[0] = 0; // report id
        cmdBuffer[1] = length;
        cmdBuffer[2] = (byte)cmd;
        cmdBuffer[3] = arg;

        bool cameAlone = true;
        bool silent = true;
        for (int send = 1; send <= MaxSends; send++)
        {
            psu.Write(cmdBuffer);
            for (int i = 0; i < MaxRepliesPerSend && psu.TryRead(out byte[] reply); i++)
            {
                if (reply.Length >= 3 + replySize && reply[1] == length && reply[2] == (byte)cmd)
                {
                    byte[] data = new byte[replySize];
                    Array.Copy(reply, 3, data, 0, replySize);
                    return new Reply { Data = data, CameAlone = cameAlone };
                }

                cameAlone = silent = false;
            }

            cameAlone = false;
        }

        if (silent && !optional)
            throw new TimeoutException("The Corsair PSU does not answer.");

        return default;
    }

    private static float Linear11ToFloat32(ushort val)
    {
        int exp = (short)val >> 11;
        int mant = (short)(val & 0x7ff) << 5 >> 5;
        return mant * (float)Math.Pow(2, exp);
    }

    /// <summary>
    /// An open PSU, and the time in which everything on it must be done: opening, writes, replies and repeats.
    /// </summary>
    public sealed class Connection : IDisposable
    {
        private readonly Func<TimeSpan> _clock;
        private readonly TimeSpan _end;
        private readonly HidStream _stream;

        /// <param name="device">The PSU to open.</param>
        /// <param name="millisecondsTimeout">The time for everything.</param>
        /// <param name="clock">A time that never goes back. Tests replace it.</param>
        public Connection(HidDevice device, int millisecondsTimeout, Func<TimeSpan> clock = null)
        {
            _clock = clock ?? StartClock();
            _end = _clock() + TimeSpan.FromMilliseconds(millisecondsTimeout);
            _stream = device.Open();

            static Func<TimeSpan> StartClock()
            {
                var watch = Stopwatch.StartNew();
                return () => watch.Elapsed;
            }
        }

        public HidDevice Device => _stream.Device;

        /// <exception cref="TimeoutException">The time is up.</exception>
        public void Write(byte[] buffer)
        {
            _stream.WriteTimeout = LimitToTimeLeft(WriteTimeout);
            _stream.Write(buffer);
        }

        /// <returns>Whether a reply came in time.</returns>
        /// <exception cref="TimeoutException">The time for everything is up.</exception>
        public bool TryRead(out byte[] reply)
        {
            _stream.ReadTimeout = LimitToTimeLeft(ReplyTimeout);
            try
            {
                reply = _stream.Read();
                return true;
            }
            catch (TimeoutException)
            {
                reply = null;
                return false;
            }
        }

        /// <exception cref="TimeoutException">The time is up.</exception>
        public void ThrowIfLate() => LimitToTimeLeft(0);

        public void Dispose() => _stream.Dispose();

        private int LimitToTimeLeft(int milliseconds)
        {
            double left = (_end - _clock()).TotalMilliseconds;
            if (left <= 0)
                throw new TimeoutException("The Corsair PSU takes too long to answer.");

            return Math.Min(milliseconds, (int)Math.Ceiling(left));
        }
    }

    private struct Reply
    {
        /// <summary>The payload, or null without a reply.</summary>
        public byte[] Data;

        /// <summary>Whether it came at once, without the reply to another command before it.</summary>
        public bool CameAlone;
    }

    public struct FirmwareInfo
    {
        public string Vendor;
        public string Product;
    }

    public struct Criticals
    {
        public float?[] TempMax;

        public float?[] VoltageMin;
        public float?[] VoltageMax;

        public float?[] CurrentMax;
    }
}
