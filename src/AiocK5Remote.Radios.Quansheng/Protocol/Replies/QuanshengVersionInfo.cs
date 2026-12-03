// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>Version reply (0x0515) to <see cref="QuanshengCommandId.Hello"/>.</summary>
/// <param name="Version">Firmware version string (ASCII up to the first NUL of the 16-byte field).</param>
/// <param name="HasCustomAesKey">The radio has a custom AES key.</param>
/// <param name="IsInLockScreen">The radio shows its lock screen.</param>
/// <param name="Challenge">The four 32-bit challenge words.</param>
public sealed record QuanshengVersionInfo(
    string Version,
    bool HasCustomAesKey,
    bool IsInLockScreen,
    IReadOnlyList<uint> Challenge)
{
    private const int PayloadLength = 40;
    private const int VersionOffset = 4;
    private const int VersionLength = 16;

    /// <summary>Gets a value indicating whether the version ends with <see cref="QuanshengProtocol.SupportedFirmwareSuffix"/>.</summary>
    public bool IsSupportedFirmware => Version.EndsWith(QuanshengProtocol.SupportedFirmwareSuffix, StringComparison.Ordinal);

    /// <summary>Parse a version reply.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete version reply.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out QuanshengVersionInfo? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload.Span;
        if (frame.RawId != (ushort)QuanshengReplyId.Version || p.Length < PayloadLength)
        {
            return false;
        }

        var field = p.Slice(VersionOffset, VersionLength);
        int nul = field.IndexOf((byte)0);
        string version = Encoding.ASCII.GetString(nul < 0 ? field : field[..nul]);
        var challenge = new uint[4];
        for (int i = 0; i < challenge.Length; i++)
        {
            challenge[i] = BinaryPrimitives.ReadUInt32LittleEndian(p[(24 + (4 * i))..]);
        }

        reply = new QuanshengVersionInfo(version, p[20] != 0, p[21] != 0, challenge);
        return true;
    }
}
