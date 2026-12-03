// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>A HID device that exchanges feature reports (a Linux hidraw node or a simulation). Calls block.</summary>
public interface IHidrawDevice : IDisposable
{
    /// <summary>Gets the device path (for example <c>/dev/hidraw0</c>) or a description of the simulation.</summary>
    string Path { get; }

    /// <summary>Send a feature report (<c>HIDIOCSFEATURE</c>).</summary>
    /// <param name="report">The report, starting with the report number byte.</param>
    /// <exception cref="IOException">The device rejected the report or is gone.</exception>
    void SetFeature(ReadOnlySpan<byte> report);

    /// <summary>Get a feature report (<c>HIDIOCGFEATURE</c>).</summary>
    /// <param name="buffer">In: the report number in byte 0. Out: the report, starting with the report number byte.</param>
    /// <returns>Number of bytes returned.</returns>
    /// <exception cref="IOException">The device failed or is gone.</exception>
    int GetFeature(Span<byte> buffer);
}
