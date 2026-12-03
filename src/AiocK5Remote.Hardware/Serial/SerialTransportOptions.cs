// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Serial;

/// <summary>Settings of the AIOC virtual serial port used by <see cref="SerialByteTransport"/>.</summary>
public sealed class SerialTransportOptions
{
    /// <summary>Gets the serial device path (for example <c>/dev/ttyACM0</c> or <c>COM3</c>). Default: <c>/dev/ttyACM0</c>.</summary>
    public string DevicePath { get; init; } = "/dev/ttyACM0";

    /// <summary>Gets the baud rate (8N1, no handshake). Default: 38400, the Quansheng UV-K5 rate.</summary>
    public int BaudRate { get; init; } = 38400;

    /// <summary>
    /// Gets the minimum gap between the end of one write and the start of the next. One write is one frame; a
    /// frame that arrives while the firmware is still parsing the previous one corrupts its receive ring.
    /// Default: 20 ms.
    /// </summary>
    public TimeSpan MinFrameInterval { get; init; } = TimeSpan.FromMilliseconds(20);

    /// <summary>Gets the largest buffer a single write may carry. Default: 256 bytes (the firmware's receive ring).</summary>
    public int MaxWriteLength { get; init; } = 256;

    /// <summary>Gets the read timeout of the port; it bounds how long the reader thread takes to notice a stop. Default: 100 ms.</summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Gets the write timeout of the port. A write that misses it faults the transport. Default: 1 s.</summary>
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Check the settings.</summary>
    /// <exception cref="ArgumentException">A setting is out of range.</exception>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(DevicePath))
        {
            throw new ArgumentException("The serial device path must not be empty.", nameof(DevicePath));
        }

        if (BaudRate <= 0)
        {
            throw new ArgumentException("The baud rate must be positive.", nameof(BaudRate));
        }

        if (MinFrameInterval < TimeSpan.Zero)
        {
            throw new ArgumentException("The minimum frame interval must not be negative.", nameof(MinFrameInterval));
        }

        if (MaxWriteLength <= 0)
        {
            throw new ArgumentException("The maximum write length must be positive.", nameof(MaxWriteLength));
        }

        if (ReadTimeout <= TimeSpan.Zero || WriteTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentException("The read and write timeouts must be positive.", nameof(ReadTimeout));
        }
    }
}
