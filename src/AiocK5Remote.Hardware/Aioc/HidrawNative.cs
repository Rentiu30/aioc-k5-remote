// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Runtime.InteropServices;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>libc calls and Linux hidraw ioctl numbers (<c>linux/hidraw.h</c>) used by <see cref="NativeHidrawDevice"/>.</summary>
internal static unsafe partial class HidrawNative
{
    /// <summary><c>O_RDWR</c>.</summary>
    public const int ReadWrite = 0x2;

    /// <summary><c>O_CLOEXEC</c> (the same value on x86-64 and arm64).</summary>
    public const int CloseOnExec = 0x80000;

    /// <summary><c>HIDIOCSFEATURE(7)</c> = <c>_IOC(_IOC_WRITE|_IOC_READ, 'H', 0x06, 7)</c>.</summary>
    public const uint SetFeature7 = 0xC0074806;

    /// <summary><c>HIDIOCGFEATURE(7)</c> = <c>_IOC(_IOC_WRITE|_IOC_READ, 'H', 0x07, 7)</c>.</summary>
    public const uint GetFeature7 = 0xC0074807;

    /// <summary><c>HIDIOCGRAWINFO</c> = <c>_IOR('H', 0x03, struct hidraw_devinfo)</c> (8 bytes).</summary>
    public const uint GetRawInfo = 0x80084803;

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    public static partial int Close(int fd);

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    public static partial int Ioctl(int fd, nuint request, byte* argument);
}
