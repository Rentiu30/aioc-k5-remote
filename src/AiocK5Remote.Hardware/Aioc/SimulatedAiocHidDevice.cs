// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from the AIOC firmware (https://github.com/skuep/AIOC, commit 159895a,
// stm32/aioc-fw/Src/usb_hid.c: tud_hid_get_report_cb, tud_hid_set_report_cb; Src/settings.h: read-only area),
// Copyright (c) 2022 Simon Kueppers, under the MIT license:
//
//   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
//   documentation files (the "Software"), to deal in the Software without restriction, including without limitation
//   the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
//   to permit persons to whom the Software is furnished to do so, subject to the following conditions:
//
//   The above copyright notice and this permission notice shall be included in all copies or substantial portions
//   of the Software.
//
//   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
//   THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
//   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
//   CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
//   IN THE SOFTWARE.
//
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: the firmware's feature-report handling re-implemented as an
// in-memory model (register map, flash copy, latched address) for development and tests; reboot is a no-op.

using System.Buffers.Binary;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// An in-memory AIOC that answers feature reports like the firmware: a set applies Defaults, Recall, WriteStrobe and
/// Store in that order and latches the address; a get returns <c>[0, 0, address, value]</c>. Registers at and above
/// 0xC0 are read-only. Thread-safe.
/// </summary>
public sealed class SimulatedAiocHidDevice : IHidrawDevice
{
    private readonly Lock _gate = new();
    private readonly uint[] _registers = new uint[256];
    private readonly uint[] _flash = new uint[256];
    private byte _latched;
    private bool _disposed;

    /// <summary>Create a simulated AIOC with the firmware defaults in its registers and in flash.</summary>
    /// <param name="path">Description shown as the device path.</param>
    public SimulatedAiocHidDevice(string path = "simulated AIOC")
    {
        Path = path;
        LoadDefaults(_registers);
        LoadDefaults(_flash);
    }

    /// <inheritdoc />
    public string Path { get; }

    /// <summary>Gets how many Store commands were received.</summary>
    public int StoreCount { get; private set; }

    /// <summary>Gets how many Defaults commands were received.</summary>
    public int DefaultsCount { get; private set; }

    /// <summary>Gets how many register writes were received.</summary>
    public int WriteCount { get; private set; }

    /// <summary>Gets or sets a value indicating whether every call fails with an <see cref="IOException"/> (device gone).</summary>
    public bool Fail { get; set; }

    /// <summary>Read a register directly.</summary>
    /// <param name="register">The register.</param>
    /// <returns>Its current value.</returns>
    public uint Peek(AiocRegister register)
    {
        lock (_gate)
        {
            return _registers[(byte)register];
        }
    }

    /// <summary>Set a register directly (also the read-only ones, for example a PTT state).</summary>
    /// <param name="register">The register.</param>
    /// <param name="value">The value.</param>
    public void Poke(AiocRegister register, uint value)
    {
        lock (_gate)
        {
            _registers[(byte)register] = value;
        }
    }

    /// <summary>Read a register from the simulated flash.</summary>
    /// <param name="register">The register.</param>
    /// <returns>Its stored value.</returns>
    public uint PeekFlash(AiocRegister register)
    {
        lock (_gate)
        {
            return _flash[(byte)register];
        }
    }

    /// <inheritdoc />
    public void SetFeature(ReadOnlySpan<byte> report)
    {
        if (report.Length != AiocFeatureReport.Length)
        {
            throw new IOException("The simulated AIOC expects 7-byte feature reports.");
        }

        lock (_gate)
        {
            ThrowIfUnavailable();
            var command = (AiocCommand)report[1];
            byte address = report[2];
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(report[3..]);
            if ((command & AiocCommand.Defaults) != 0)
            {
                LoadDefaults(_registers);
                DefaultsCount++;
            }

            if ((command & AiocCommand.Recall) != 0)
            {
                Array.Copy(_flash, _registers, _registers.Length);
            }

            if ((command & AiocCommand.WriteStrobe) != 0 && address < AiocRegisters.ReadOnlyStart)
            {
                _registers[address] = value;
                WriteCount++;
            }

            if ((command & AiocCommand.Store) != 0)
            {
                Array.Copy(_registers, _flash, AiocRegisters.ReadOnlyStart);
                StoreCount++;
            }

            // Reboot (0x20) is ignored by the simulation.
            _latched = address;
        }
    }

    /// <inheritdoc />
    public int GetFeature(Span<byte> buffer)
    {
        if (buffer.Length < AiocFeatureReport.Length)
        {
            throw new IOException("The simulated AIOC expects a 7-byte buffer.");
        }

        lock (_gate)
        {
            ThrowIfUnavailable();
            buffer[0] = 0;
            buffer[1] = 0;
            buffer[2] = _latched;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[3..], _registers[_latched]);
            return AiocFeatureReport.Length;
        }
    }

    /// <summary>Mark the device as closed.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
    }

    private static void LoadDefaults(uint[] target)
    {
        foreach (var (register, value) in AiocDefaults.Registers)
        {
            target[(byte)register] = value;
        }
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Fail)
        {
            throw new IOException("The simulated AIOC is gone.");
        }
    }
}
