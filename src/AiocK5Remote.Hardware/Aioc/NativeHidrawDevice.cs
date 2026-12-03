// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>A Linux hidraw node (<c>/dev/hidrawN</c>), opened read-write. Linux only.</summary>
public sealed class NativeHidrawDevice : IHidrawDevice
{
    private readonly Lock _gate = new();
    private int _fd;

    private NativeHidrawDevice(string path, int fd)
    {
        Path = path;
        _fd = fd;
    }

    /// <inheritdoc />
    public string Path { get; }

    /// <summary>Open a hidraw node.</summary>
    /// <param name="path">The device path.</param>
    /// <returns>The open device.</returns>
    /// <exception cref="PlatformNotSupportedException">Not running on Linux.</exception>
    /// <exception cref="IOException">The node cannot be opened (missing, permission denied).</exception>
    public static NativeHidrawDevice Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("hidraw devices exist on Linux only.");
        }

        int fd = HidrawNative.Open(path, HidrawNative.ReadWrite | HidrawNative.CloseOnExec);
        if (fd < 0)
        {
            throw new IOException($"Cannot open {path}: {Marshal.GetLastPInvokeErrorMessage()}");
        }

        return new NativeHidrawDevice(path, fd);
    }

    /// <summary>Read the bus type and USB ids of the device (<c>HIDIOCGRAWINFO</c>).</summary>
    /// <returns>The bus type, vendor id and product id.</returns>
    /// <exception cref="IOException">The ioctl failed.</exception>
    public unsafe (uint BusType, ushort Vendor, ushort Product) GetRawInfo()
    {
        Span<byte> info = stackalloc byte[8];
        fixed (byte* p = info)
        {
            Call(HidrawNative.GetRawInfo, p, "HIDIOCGRAWINFO");
        }

        return (BinaryPrimitives.ReadUInt32LittleEndian(info), BinaryPrimitives.ReadUInt16LittleEndian(info[4..]), BinaryPrimitives.ReadUInt16LittleEndian(info[6..]));
    }

    /// <inheritdoc />
    public unsafe void SetFeature(ReadOnlySpan<byte> report)
    {
        if (report.Length != AiocFeatureReport.Length)
        {
            throw new ArgumentException($"Only {AiocFeatureReport.Length}-byte feature reports are supported.", nameof(report));
        }

        Span<byte> copy = stackalloc byte[AiocFeatureReport.Length];
        report.CopyTo(copy);
        fixed (byte* p = copy)
        {
            Call(HidrawNative.SetFeature7, p, "HIDIOCSFEATURE");
        }
    }

    /// <inheritdoc />
    public unsafe int GetFeature(Span<byte> buffer)
    {
        if (buffer.Length != AiocFeatureReport.Length)
        {
            throw new ArgumentException($"Only {AiocFeatureReport.Length}-byte feature reports are supported.", nameof(buffer));
        }

        fixed (byte* p = buffer)
        {
            return Call(HidrawNative.GetFeature7, p, "HIDIOCGFEATURE");
        }
    }

    /// <summary>Close the node.</summary>
    public void Dispose()
    {
        int fd;
        lock (_gate)
        {
            fd = _fd;
            _fd = -1;
        }

        if (fd >= 0)
        {
            _ = HidrawNative.Close(fd);
        }
    }

    private unsafe int Call(uint request, byte* argument, string name)
    {
        int fd;
        lock (_gate)
        {
            fd = _fd;
        }

        ObjectDisposedException.ThrowIf(fd < 0, this);
        int result = HidrawNative.Ioctl(fd, request, argument);
        if (result < 0)
        {
            throw new IOException($"{name} on {Path} failed: {Marshal.GetLastPInvokeErrorMessage()}");
        }

        return result;
    }
}
