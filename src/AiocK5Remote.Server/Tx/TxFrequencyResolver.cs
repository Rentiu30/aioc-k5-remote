// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Server.Memory;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Realtime;

namespace AiocK5Remote.Server.Tx;

/// <summary>The key-time TX frequency and, when the radio state refuses PTT before the guard, why.</summary>
/// <param name="FrequencyHz">The TX frequency for the guard (or the best known value for the audit), or <see langword="null"/>.</param>
/// <param name="Refusal">The refusal before the guard, or <see cref="TxRefusalReason.None"/>.</param>
/// <param name="ErrorCode">The ack error code of the refusal, or <see langword="null"/>.</param>
/// <param name="Detail">The audit detail of the refusal, or <see langword="null"/>.</param>
internal sealed record TxFrequencyDecision(long? FrequencyHz, TxRefusalReason Refusal, string? ErrorCode, string? Detail);

/// <summary>
/// Resolves the key-time TX frequency from the radio display (the Quansheng driver readout) and the channels of the
/// last memory read (see <see cref="QuanshengTxFrequency.Check"/>).
/// </summary>
/// <param name="radio">The radio host.</param>
/// <param name="memory">The channels of the last memory read.</param>
internal sealed class TxFrequencyResolver(RadioHost radio, RadioMemoryChannels memory)
{
    /// <summary>Decide the key-time TX frequency now.</summary>
    /// <returns>The decision.</returns>
    public TxFrequencyDecision Check()
    {
        if (radio.QuanshengDriver is not { } driver)
        {
            return new(radio.FrequencySource?.TxFrequencyHz, TxRefusalReason.None, null, null);
        }

        var read = memory.Current;
        var check = QuanshengTxFrequency.Check(driver.ActiveVfo, read?.Channels);
        var (refusal, code) = check.Result switch
        {
            QuanshengTxCheck.Ok => (TxRefusalReason.None, (string?)null),
            QuanshengTxCheck.NotFm => (TxRefusalReason.ModulationNotFm, ControlProtocol.NotFm),
            QuanshengTxCheck.ChannelNotIdentified => (TxRefusalReason.ChannelNotIdentified, ControlProtocol.ChannelUnknown),
            QuanshengTxCheck.ChannelFrequencyNotShown => (TxRefusalReason.ChannelFrequencyNotShown, ControlProtocol.ChannelFrequencyHidden),
            QuanshengTxCheck.MemoryNotRead => (TxRefusalReason.MemoryNotRead, ControlProtocol.MemoryNotRead),
            QuanshengTxCheck.MemoryMismatch => (TxRefusalReason.MemoryMismatch, ControlProtocol.MemoryMismatch),
            _ => (TxRefusalReason.None, null),
        };
        string? detail = check.Detail;
        if (read is not null && detail is not null && detail.Contains("memory read", StringComparison.Ordinal))
        {
            detail += string.Create(CultureInfo.InvariantCulture, $" (memory read {read.ReadUtc:O})");
        }

        return new(check.FrequencyHz, refusal, code, detail);
    }
}
