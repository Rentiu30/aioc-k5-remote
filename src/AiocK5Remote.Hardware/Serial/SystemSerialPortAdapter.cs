// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.IO.Ports;

namespace AiocK5Remote.Hardware.Serial;

/// <summary><see cref="ISerialPortAdapter"/> over <see cref="SerialPort"/> (38400 8N1, no handshake).</summary>
internal sealed class SystemSerialPortAdapter : ISerialPortAdapter
{
    private readonly SerialPort _port;

    public SystemSerialPortAdapter(SerialTransportOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Safe order: RTS high first, then DTR low, all before Open. The AIOC keys only
        // on DTR=1 AND RTS=0, so with RTS held high no ordering of the line-state updates during open can key the
        // radio. SerialByteTransport sets both lines again through this adapter before Open and re-checks DTR after.
        _port = new SerialPort(options.DevicePath, options.BaudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            RtsEnable = true,
            DtrEnable = false,
            ReadTimeout = (int)options.ReadTimeout.TotalMilliseconds,
            WriteTimeout = (int)options.WriteTimeout.TotalMilliseconds,
        };
    }

    public bool RtsEnable
    {
        get => _port.RtsEnable;
        set => _port.RtsEnable = value;
    }

    public bool DtrEnable
    {
        get => _port.DtrEnable;
        set => _port.DtrEnable = value;
    }

    public bool IsOpen => _port.IsOpen;

    public void Open() => _port.Open();

    public int Read(byte[] buffer, int offset, int count) => _port.Read(buffer, offset, count);

    public void Write(byte[] buffer, int offset, int count) => _port.Write(buffer, offset, count);

    public void Close() => _port.Close();

    public void Dispose() => _port.Dispose();
}
