// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System.Collections.Generic;
using LibreHardwareMonitor.Hardware.Motherboard.Lpc;
using LibreHardwareMonitor.KernelDriver;
using Xunit;

namespace LibreHardwareMonitor.Tests;

public sealed class Nct6701TemperatureFreshnessTests
{
    [Theory]
    [InlineData(0x00)]
    [InlineData(0xA0)]
    [InlineData(0x7E)]
    [InlineData(0x7F)]
    [InlineData(0x80)]
    public void Update_InvalidOrRemappedSourceClearsPreviousTemperatureAndRecovers(byte invalidTemperature)
    {
        var port = new FakeRegisters();
        var chip = new Nct677X(null, Chip.NCT6701D, 0, 0x290, port);
        port.Registers[0x100] = 16; // PECI_0 source selector.
        port.Registers[0x073] = 60;
        port.Registers[0x491] = 48; // Independent CPUTIN source.
        chip.Update();
        Assert.Equal(60f, chip.Temperatures[0]);
        Assert.Equal(48f, chip.Temperatures[1]);

        port.Registers[0x073] = invalidTemperature;
        chip.Update();
        Assert.Null(chip.Temperatures[0]);
        Assert.Equal(48f, chip.Temperatures[1]);

        port.Registers[0x073] = 62;
        chip.Update();
        Assert.Equal(62f, chip.Temperatures[0]);

        // The same physical register now reports CPUTIN. The old PECI slot must clear,
        // and CPUTIN's own fixed register outranks the source-selected reading.
        port.Registers[0x100] = 2;
        port.Registers[0x073] = 66;
        chip.Update();
        Assert.Null(chip.Temperatures[0]);
        Assert.Equal(48f, chip.Temperatures[1]);

        // Without a valid fixed reading the source-selected one fills the slot.
        port.Registers[0x491] = invalidTemperature;
        chip.Update();
        Assert.Null(chip.Temperatures[0]);
        Assert.Equal(66f, chip.Temperatures[1]);
        port.Registers[0x491] = 48;

        // An unknown selector cannot preserve either the former source or value.
        port.Registers[0x100] = 0xFF;
        chip.Update();
        Assert.Null(chip.Temperatures[0]);
        Assert.Equal(48f, chip.Temperatures[1]);

        port.Registers[0x100] = 16;
        port.Registers[0x073] = 64;
        chip.Update();
        Assert.Equal(64f, chip.Temperatures[0]);
        Assert.Equal(48f, chip.Temperatures[1]);
    }

    private sealed class FakeRegisters : ISuperIoRegister
    {
        internal readonly Dictionary<ushort, byte> Registers = new()
        {
            // Vendor ID 0x5CA3: a readable ID means the I/O space lock needs no handling.
            [0x804F] = 0x5C,
            [0x004F] = 0xA3
        };

        public byte ReadRegister(ushort address) => Registers.GetValueOrDefault(address);

        public bool TryReadRegister(ushort address, out byte value)
        {
            value = ReadRegister(address);
            return true;
        }

        public void WriteRegister(ushort address, byte value) => Registers[address] = value;

        public byte ReadRegister(byte bank, byte register) => ReadRegister((ushort)((bank << 8) | register));

        public bool TryReadRegister(byte bank, byte register, out byte value) => TryReadRegister((ushort)((bank << 8) | register), out value);

        public void WriteRegister(byte bank, byte register, byte value) => WriteRegister((ushort)((bank << 8) | register), value);

        public void Close() { }

        public void Dispose() { }
    }
}
