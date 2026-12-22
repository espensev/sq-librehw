// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HidSharp;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Psu.Corsair;
using Xunit;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// A PSU as the driver meets it. It has one selected rail, whoever selected it, and every open stream gets every reply, whoever asked.
/// </summary>
public static class CorsairPsuTestFixture
{
    /// <summary>Volts of the +12V, +5V and +3.3V rail.</summary>
    public static readonly float[] RailVoltages = [12f, 5f, 3.25f];

    /// <summary>Amps of the +12V, +5V and +3.3V rail, close to those of the HX1500i on SND-DESK.</summary>
    public static readonly float[] RailCurrents = [20f, 8f, 4f];

    public enum Failure { None, VendorReply, ProductReply, ReadIo, ReadTimeout, OpenDenied, Unexpected, StaleIdentityReply, UnsupportedInputCurrent }

    internal sealed class TestDevice(string path, Failure failure = Failure.None) : HidDevice
    {
        private byte[] _lastReply;

        public Failure Failure { get; set; } = failure;
        public Action OnAccess { get; set; }
        public int ReplyLength { get; set; } = 65;
        public int ProductId { get; set; } = 0x1c1f;
        public ushort NumericValue { get; set; }
        public UsbApi.Command? RejectedCommand { get; set; }

        /// <summary>The rail that the next rail command reads.</summary>
        public byte SelectedRail { get; set; }

        /// <summary>When set, currents, powers and limits differ from rail to rail, as <see cref="RailValue"/> says.</summary>
        public bool DistinctRails { get; set; }

        /// <summary>The time of the test. It runs on only when the test says so, and while the driver waits for a reply that does not come.</summary>
        public TimeSpan Now { get; set; } = TimeSpan.FromDays(1);

        /// <summary>The latest moment until which the driver was ready to wait.</summary>
        public TimeSpan LatestWait { get; set; }

        /// <summary>Amps of the rails with <see cref="DistinctRails"/>.</summary>
        public float[] Currents { get; set; } = RailCurrents;

        /// <summary>Changes the watts of a rail, as a load that changes between two requests does.</summary>
        public Func<byte, float> WattsFactor { get; set; } = _ => 1;

        /// <summary>Runs before the PSU handles a command of the driver, with that command's opcode.</summary>
        public Action<UsbApi.Command> BeforeCommand { get; set; }

        /// <summary>Runs before the driver gets a reply, while it already waits for it.</summary>
        public Action BeforeReply { get; set; }

        /// <summary>Tells whether a command of the driver gets lost, because the PSU answers only one of two requests that meet.</summary>
        public Func<UsbApi.Command, bool> Loses { get; set; }

        public List<TestStream> Streams { get; } = [];
        public override string DevicePath => path;
        public override int VendorID => 0x1b1c;
        public override int ProductID => ProductId;
        public override int ReleaseNumberBcd => 0;
        public override string GetFileSystemName() => path;
        public override int GetMaxInputReportLength() => 65;
        public override int GetMaxOutputReportLength() => 65;
        public override int GetMaxFeatureReportLength() => 0;

        protected override DeviceStream OpenDeviceDirectly(OpenConfiguration configuration)
        {
            OnAccess?.Invoke();
            if (Failure == Failure.OpenDenied)
                throw new UnauthorizedAccessException("device access denied");

            var stream = new TestStream(this);
            Streams.Add(stream);
            return stream;
        }

        /// <summary>Handles one command, from the driver or from another program, and sends the reply to every open stream.</summary>
        public void Handle(byte length, UsbApi.Command command, byte argument = 0)
        {
            if (command == UsbApi.Command.VEND_STR)
            {
                if (Failure == Failure.ReadIo)
                    throw new IOException("device disconnected");
                if (Failure == Failure.ReadTimeout)
                    return;
                if (Failure == Failure.Unexpected)
                    throw new InvalidOperationException("unexpected programming error");
            }

            if (command == UsbApi.Command.SELECT_RAIL && length == 2)
                SelectedRail = argument;

            if (Failure == Failure.StaleIdentityReply && command is UsbApi.Command.VEND_STR or UsbApi.Command.PROD_STR)
            {
                // Replay the previous command echo observed on the live HX1500i.
                bool first = command == UsbApi.Command.VEND_STR;
                Send(Reply(first ? (byte)0xfe : (byte)3, first ? (UsbApi.Command)3 : UsbApi.Command.VEND_STR, Encoding.ASCII.GetBytes("STALE")));
            }

            if (Failure == Failure.UnsupportedInputCurrent && command == UsbApi.Command.IN_AMPS)
            {
                // Observed on the live HX1500i: it repeats its last reply, whoever that was for.
                if (_lastReply != null)
                    Send(_lastReply);
                return;
            }

            bool rejected = command == RejectedCommand;
            bool refused = (Failure == Failure.VendorReply && command == UsbApi.Command.VEND_STR) ||
                           (Failure == Failure.ProductReply && command == UsbApi.Command.PROD_STR);
            Send(Reply(length, rejected ? (UsbApi.Command)0xff : refused ? 0 : command, Payload(command, SelectedRail)));
        }

        /// <summary>Sends a reply that was on its way since <paramref name="rail"/> was selected.</summary>
        public void SendLate(UsbApi.Command command, byte rail) => Send(Reply(3, command, Payload(command, rail)));

        private void Send(byte[] reply)
        {
            _lastReply = reply;
            foreach (TestStream stream in Streams)
            {
                if (!stream.IsDisposed)
                    stream.Replies.Enqueue(reply);
            }
        }

        private static byte[] Reply(byte length, UsbApi.Command command, byte[] payload)
        {
            var reply = new byte[65];
            reply[1] = length;
            reply[2] = (byte)command;
            payload.CopyTo(reply, 3);
            return reply;
        }

        private byte[] Payload(UsbApi.Command command, byte rail)
        {
            float amps = DistinctRails ? Currents[rail] : NumericValue;

            return command switch
            {
                UsbApi.Command.VEND_STR => Encoding.ASCII.GetBytes("CORSAIR"),
                UsbApi.Command.PROD_STR => Encoding.ASCII.GetBytes("HX1500i"),
                UsbApi.Command.RAIL_VOLTS => BitConverter.GetBytes(Linear11(RailVoltages[rail])),
                UsbApi.Command.RAIL_AMPS => BitConverter.GetBytes(Linear11(amps)),
                UsbApi.Command.RAIL_WATTS => BitConverter.GetBytes(Linear11(WattsFactor(rail) * RailVoltages[rail] * amps)),
                UsbApi.Command.RAIL_VOLTS_HCRIT or UsbApi.Command.RAIL_VOLTS_LCRIT or UsbApi.Command.RAIL_AMPS_HCRIT when DistinctRails => BitConverter.GetBytes((ushort)RailValue(command, rail)),
                _ => BitConverter.GetBytes(NumericValue)
            };
        }
    }

    /// <summary>What <see cref="TestDevice.DistinctRails"/> makes a rail command read.</summary>
    internal static float RailValue(UsbApi.Command command, byte rail) => command switch
    {
        UsbApi.Command.RAIL_AMPS => RailCurrents[rail],
        UsbApi.Command.RAIL_WATTS => RailVoltages[rail] * RailCurrents[rail],
        _ => ((byte)command & 0x0f) * 10 + rail
    };

    /// <summary>
    /// What a sensor of a device with one <see cref="TestDevice.NumericValue"/> reads. Rail voltages do not follow it, because they tell the rails apart, and the power of a rail is its
    /// voltage times that value.
    /// </summary>
    internal static float Expected(ISensor sensor, float value)
    {
        int rail = Array.IndexOf(["+12V", "+5V", "+3.3V"], sensor.Name);
        return sensor.SensorType switch
        {
            SensorType.Voltage when rail >= 0 => RailVoltages[rail],
            SensorType.Power when rail >= 0 => RailVoltages[rail] * value,
            _ => value
        };
    }

    // Four binary places if they fit, and fewer for large values.
    private static ushort Linear11(float value)
    {
        int exponent = -4;
        while (value * Math.Pow(2, -exponent) > 1023)
            exponent++;

        return (ushort)((exponent << 11 & 0xf800) | ((int)(value * Math.Pow(2, -exponent)) & 0x7ff));
    }

    internal sealed class TestStream(TestDevice device) : HidStream(device)
    {
        public bool IsDisposed { get; private set; }
        public int ReadCount { get; private set; }
        public int WriteCount { get; private set; }
        public Queue<byte[]> Replies { get; } = [];
        public override int ReadTimeout { get; set; }
        public override int WriteTimeout { get; set; }
        public override void GetFeature(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void SetFeature(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            device.OnAccess?.Invoke();
            NoteWait(WriteTimeout);
            WriteCount++;
            var command = (UsbApi.Command)buffer[offset + 2];
            device.BeforeCommand?.Invoke(command);
            if (device.Loses?.Invoke(command) != true)
                device.Handle(buffer[offset + 1], command, buffer[offset + 3]);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            device.OnAccess?.Invoke();
            NoteWait(ReadTimeout);
            ReadCount++;
            if (Replies.Count == 0)
            {
                device.Now += TimeSpan.FromMilliseconds(ReadTimeout);
                throw new TimeoutException("read timed out");
            }

            device.BeforeReply?.Invoke();

            Assert.True(count >= device.ReplyLength);
            Array.Copy(Replies.Dequeue(), 0, buffer, offset, device.ReplyLength);
            return device.ReplyLength;
        }

        private void NoteWait(int milliseconds)
        {
            TimeSpan end = device.Now + TimeSpan.FromMilliseconds(milliseconds);
            device.LatestWait = end > device.LatestWait ? end : device.LatestWait;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
