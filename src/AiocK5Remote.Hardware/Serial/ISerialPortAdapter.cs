// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Serial;

/// <summary>Seam over a serial port so <see cref="SerialByteTransport"/> can be tested without hardware.</summary>
internal interface ISerialPortAdapter : IDisposable
{
    /// <summary>Gets or sets the RTS line. On the AIOC, RTS high means the serial PTT can never key.</summary>
    bool RtsEnable { get; set; }

    /// <summary>Gets or sets the DTR line. The AIOC keys on DTR=1 with RTS=0.</summary>
    bool DtrEnable { get; set; }

    /// <summary>Gets a value indicating whether the port is open.</summary>
    bool IsOpen { get; }

    /// <summary>Open the port.</summary>
    void Open();

    /// <summary>Read available bytes, blocking up to the read timeout.</summary>
    /// <returns>Number of bytes read.</returns>
    /// <exception cref="TimeoutException">No byte arrived within the read timeout.</exception>
    int Read(byte[] buffer, int offset, int count);

    /// <summary>Write bytes, blocking up to the write timeout.</summary>
    void Write(byte[] buffer, int offset, int count);

    /// <summary>Close the port. Closing drops DTR and RTS together.</summary>
    void Close();
}
