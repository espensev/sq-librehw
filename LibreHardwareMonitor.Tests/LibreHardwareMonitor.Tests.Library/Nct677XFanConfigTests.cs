// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using LibreHardwareMonitor.KernelDriver;
using Xunit;

namespace LibreHardwareMonitor.Tests;

/// <summary>
/// Drives the NCT6687DR fan-configuration handshake against a simulated embedded controller.
/// </summary>
public sealed class Nct677XFanConfigTests
{
    private const byte BiosPwm = 77;
    private const byte ManualPwm = 128;

    [Fact]
    public void SetControl_StartTimeoutStopsWithoutApplying()
    {
        var controller = new FakeFanController { AcceptsRequests = false };
        Nct677X chip = CreateChip(controller);

        chip.SetControl(0, ManualPwm);

        Assert.Equal(1, controller.RequestCount);
        Assert.Equal(0, controller.CommitCount);
        Assert.Equal(BiosPwm, controller.Pwm);
        Assert.False(controller.IsManual);
    }

    [Fact]
    public void SetControl_RejectedCommitIsRetriedThreeTimes()
    {
        var controller = new FakeFanController { RejectedCommits = int.MaxValue };
        Nct677X chip = CreateChip(controller);

        chip.SetControl(0, ManualPwm);

        Assert.Equal(3, controller.RequestCount);
        Assert.Equal(3, controller.CommitCount);
    }

    [Fact]
    public void SetControl_AcceptedCommitStopsRetrying()
    {
        var controller = new FakeFanController { RejectedCommits = 1 };
        Nct677X chip = CreateChip(controller);

        chip.SetControl(0, ManualPwm);

        Assert.Equal(2, controller.CommitCount);
        Assert.Equal(ManualPwm, controller.Pwm);
        Assert.True(controller.IsManual);
    }

    [Fact]
    public void RestoreDefault_FailedRestoreStaysPendingUntilTheControllerAccepts()
    {
        var controller = new FakeFanController();
        Nct677X chip = CreateChip(controller);
        chip.SetControl(0, ManualPwm);
        Assert.True(controller.IsManual);

        controller.AcceptsRequests = false;
        chip.SetControl(0, null);
        Assert.Equal(ManualPwm, controller.Pwm);

        // The fan must not stay on a manual value because one restore attempt failed.
        controller.AcceptsRequests = true;
        controller.ReleaseRequest();
        chip.SetControl(0, null);
        Assert.Equal(BiosPwm, controller.Pwm);
        Assert.False(controller.IsManual);

        int commits = controller.CommitCount;
        chip.SetControl(0, null);
        Assert.Equal(commits, controller.CommitCount);
    }

    private static Nct677X CreateChip(FakeFanController controller) => new(null, Chip.NCT6687DR, 0, 0xA20, controller);

    private sealed class FakeFanController : ISuperIoRegister
    {
        private const ushort EngineStatus = 0xCF8;
        private const ushort Mode = 0xA00;
        private const ushort PwmCommand = 0xA28;
        private const ushort Request = 0xA01;

        private const byte Locked = 1 << 6;
        private const byte ConfigurationPhase = 1 << 3;
        private const byte Invalid = 1 << 4;
        private const byte CheckDone = 1 << 5;
        private const byte RequestFlag = 0x80;
        private const byte DoneFlag = 0x40;

        private readonly Dictionary<ushort, byte> _registers = new()
        {
            [EngineStatus] = Locked,
            [PwmCommand] = BiosPwm
        };

        internal bool AcceptsRequests { get; set; } = true;

        internal int RejectedCommits { get; set; }

        internal int RequestCount { get; private set; }

        internal int CommitCount { get; private set; }

        internal byte Pwm => _registers[PwmCommand];

        internal bool IsManual => (_registers.GetValueOrDefault(Mode) & 1) != 0;

        internal void ReleaseRequest() => _registers[Request] = 0;

        public bool TryReadRegister(ushort address, out byte value)
        {
            value = _registers.GetValueOrDefault(address);
            return true;
        }

        public void WriteRegister(ushort address, byte value)
        {
            _registers[address] = value;
            if (address != Request)
                return;

            if ((value & DoneFlag) != 0)
            {
                CommitCount++;
                bool rejected = CommitCount <= RejectedCommits;
                _registers[EngineStatus] = (byte)(Locked | CheckDone | (rejected ? Invalid : 0));
                _registers[Request] = 0;
            }
            else if ((value & RequestFlag) != 0)
            {
                RequestCount++;
                if (AcceptsRequests)
                    _registers[EngineStatus] = ConfigurationPhase;
            }
        }

        public byte ReadRegister(ushort address) => _registers.GetValueOrDefault(address);

        public byte ReadRegister(byte bank, byte register) => ReadRegister((ushort)((bank << 8) | register));

        public bool TryReadRegister(byte bank, byte register, out byte value) => TryReadRegister((ushort)((bank << 8) | register), out value);

        public void WriteRegister(byte bank, byte register, byte value) => WriteRegister((ushort)((bank << 8) | register), value);

        public void Close() { }

        public void Dispose() { }
    }
}
