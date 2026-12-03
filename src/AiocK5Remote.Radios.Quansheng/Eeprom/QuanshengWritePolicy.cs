// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>A change the write policy refuses.</summary>
/// <param name="FieldId">The setting id (<c>vox</c>, <c>f1Short</c>, <c>rxMode</c>, <c>roger</c>, <c>upCode</c>, ...), <c>dtmfDecode</c>, <c>pttId</c> or <c>txBand</c> for a channel, or <c>eeprom</c> for bytes outside the allow-list.</param>
/// <param name="Message">Why the change is refused.</param>
/// <param name="Channel">0-based channel index for channel rules, otherwise <see langword="null"/>.</param>
public sealed record QuanshengPolicyViolation(string FieldId, string Message, int? Channel = null);

/// <summary>The result of <see cref="QuanshengWritePolicy.Overlay"/>.</summary>
/// <param name="Image">The proposed image with every refused change reset to the current bytes.</param>
/// <param name="Kept">The refused changes that were kept at their current value.</param>
public sealed record QuanshengOverlayResult(byte[] Image, IReadOnlyList<QuanshengPolicyViolation> Kept);

/// <summary>
/// Keeps TX-capable radio settings under aioc-k5-remote's control. Every proposed image (settings, channels, restores) is
/// checked against the current image before it is written; rules are evaluated on the values the firmware actually
/// uses (<c>SETTINGS_InitEEPROM</c>, <c>settings.c:40-279</c>), so rewriting an erased byte with its effective value
/// is not a change.
/// </summary>
public static class QuanshengWritePolicy
{
    private const int DtmfResponseRing = 1;

    /// <summary>Check a proposed image.</summary>
    /// <param name="current">The image read from the radio.</param>
    /// <param name="proposed">The image to write.</param>
    /// <param name="txRanges">The TX band allow-list (<see cref="TxGuardOptions"/>).</param>
    /// <returns>The violations; empty when the proposed image may be written.</returns>
    /// <exception cref="ArgumentException">An image is not 8 KiB.</exception>
    public static IReadOnlyList<QuanshengPolicyViolation> Check(byte[] current, byte[] proposed, IReadOnlyList<FrequencyRange> txRanges)
    {
        QuanshengSettingsFields.CheckImage(current);
        QuanshengSettingsFields.CheckImage(proposed);
        ArgumentNullException.ThrowIfNull(txRanges);

        var violations = new List<QuanshengPolicyViolation>();

        // (1) VOX: the switch may only become/stay off, the level may not change (settings.c:53-54).
        if (proposed[QuanshengSettingsFields.VoxSwitchOffset] != current[QuanshengSettingsFields.VoxSwitchOffset]
            && QuanshengSettingsFields.EffectiveVoxSwitch(proposed[QuanshengSettingsFields.VoxSwitchOffset]) != 0)
        {
            violations.Add(new("vox", "VOX cannot be turned on: radio VOX keys the transmitter outside aioc-k5-remote's TX guard"));
        }

        if (proposed[QuanshengSettingsFields.VoxLevelOffset] != current[QuanshengSettingsFields.VoxLevelOffset])
        {
            violations.Add(new("vox", "the VOX level cannot be changed"));
        }

        // (2) Side keys may not become the VOX action (settings.c:115-120, ACTION_OPT_VOX = 5).
        for (int key = 0; key < QuanshengSettingsFields.SideKeys.Count; key++)
        {
            int before = QuanshengSettingsFields.EffectiveSideKey(current, key);
            int after = QuanshengSettingsFields.EffectiveSideKey(proposed, key);
            if (after == QuanshengSettingsFields.ActionVox && before != QuanshengSettingsFields.ActionVox)
            {
                violations.Add(new(QuanshengSettingsFields.SideKeys[key].Id, "a side key cannot be set to VOX: radio VOX keys the transmitter outside aioc-k5-remote's TX guard"));
            }
        }

        // (3) Cross band may only be turned off (settings.c:66).
        CheckOnlyOff(
            violations, "rxMode", current, proposed, QuanshengSettingsFields.CrossBandOffset, QuanshengSettingsFields.EffectiveCrossBand,
            "cross band can only be turned off: the radio would transmit on the other VFO, not the one aioc-k5-remote's TX guard checked");

        // (4) RP STE may only be turned off (settings.c:151).
        CheckOnlyOff(
            violations, "rpSte", current, proposed, QuanshengSettingsFields.RpSteOffset, QuanshengSettingsFields.EffectiveRpSte,
            "RP STE can only be turned off: the radio keeps transmitting after aioc-k5-remote unkeys");

        // (5) DTMF response may not become REPLY/BOTH (settings.c:162).
        int responseBefore = QuanshengSettingsFields.EffectiveDtmfResponse(current[QuanshengSettingsFields.DtmfResponseOffset]);
        int responseAfter = QuanshengSettingsFields.EffectiveDtmfResponse(proposed[QuanshengSettingsFields.DtmfResponseOffset]);
        if (responseAfter != responseBefore && responseAfter > DtmfResponseRing)
        {
            violations.Add(new("dtmfResponse", "the DTMF response cannot be set to REPLY or BOTH: the radio would transmit on its own"));
        }

        // (6) Remote kill may only be turned off (settings.c:174; an erased byte permits).
        CheckOnlyOff(
            violations, "permitRemoteKill", current, proposed, QuanshengSettingsFields.PermitRemoteKillOffset, QuanshengSettingsFields.EffectivePermitRemoteKill,
            "remote kill can only be turned off");

        // (10) Roger beep / MDC may only be turned off (settings.c:150, driver/bk4819.c:1776-1783, radio.c:1061-1069).
        CheckOnlyOff(
            violations, "roger", current, proposed, QuanshengSettingsFields.RogerOffset, QuanshengSettingsFields.EffectiveRoger,
            "the roger beep can only be turned off: the radio transmits it on its own after aioc-k5-remote unkeys");

        // (11) The DTMF codes and times of the PTT ID tails may not change (app/dtmf.c:81-114, 466-503).
        foreach (var (id, _, _) in QuanshengSettingsFields.DtmfTailFields)
        {
            var d = QuanshengSettingsFields.ById[id];
            if (d.Decode(proposed).Value != d.Decode(current).Value)
            {
                violations.Add(new(id, $"{d.Label} cannot be changed: it sets how long the radio keeps transmitting on its own for a PTT ID"));
            }
        }

        // (7) + (8) + (12) Channels.
        for (int ch = 0; ch < QuanshengEepromMap.ChannelCount; ch++)
        {
            if (!QuanshengChannelCodec.ChannelBytesDiffer(current, proposed, ch))
            {
                continue;
            }

            var after = QuanshengChannelCodec.Decode(proposed, ch);
            if (after.IsEmpty)
            {
                continue;
            }

            var before = QuanshengChannelCodec.Decode(current, ch);
            bool decodeBefore = !before.IsEmpty && before.DtmfDecode;
            if (after.DtmfDecode && !decodeBefore && responseAfter > DtmfResponseRing)
            {
                violations.Add(new("dtmfDecode", $"CH-{ch + 1:000}: DTMF decode cannot be turned on while the DTMF response is REPLY or BOTH", ch));
            }

            // (12) PTT ID may only become Off or stay unchanged (an empty slot counts as Off). The decoded values are the
            // modes the firmware acts on: raw 5..7 decode as Up (radio.c:314, app/dtmf.c:464-470), so a raw image
            // (restore) cannot hide an up code behind an undefined value.
            var pttBefore = before.IsEmpty ? QuanshengPttId.Off : before.PttId;
            if (after.PttId != QuanshengPttId.Off && after.PttId != pttBefore)
            {
                violations.Add(new(
                    "pttId",
                    $"CH-{ch + 1:000}: PTT ID {after.PttId} cannot be set, only Off or the radio's current value ({pttBefore}): {QuanshengSettingsFields.PttIdReason}",
                    ch));
            }

            bool rxInBand = InBand(after.RxFrequency10Hz, txRanges);
            bool txInBand = InBand(after.TxFrequency10Hz, txRanges);
            if (rxInBand != txInBand)
            {
                violations.Add(new(
                    "txBand",
                    $"CH-{ch + 1:000}: RX {QuanshengBands.FormatMHz(after.RxFrequency10Hz)} MHz and TX {QuanshengBands.FormatMHz(after.TxFrequency10Hz)} MHz must both be inside or both outside the TX bands",
                    ch));
            }
        }

        // (9) Nothing outside the write allow-list may change.
        foreach (var (start, end) in ChangedSpansOutsideAllowList(current, proposed))
        {
            violations.Add(new("eeprom", $"bytes 0x{start:X4}-0x{end - 1:X4} cannot be written: {QuanshengEepromMap.DescribeRange(start)}"));
        }

        return violations;
    }

    /// <summary>
    /// Make a proposed image (typically a backup to restore) policy-clean: every refused setting is reset to its
    /// current bytes, a refused channel is reset as a whole (16 data + 16 name bytes + attribute), and bytes outside the
    /// allow-list are reset. Checking the result again yields no violations.
    /// </summary>
    /// <param name="current">The image read from the radio.</param>
    /// <param name="proposed">The image to write (not modified).</param>
    /// <param name="txRanges">The TX band allow-list.</param>
    /// <returns>The clean image and what was kept at the current value.</returns>
    /// <exception cref="ArgumentException">An image is not 8 KiB.</exception>
    public static QuanshengOverlayResult Overlay(byte[] current, byte[] proposed, IReadOnlyList<FrequencyRange> txRanges)
    {
        QuanshengSettingsFields.CheckImage(current);
        QuanshengSettingsFields.CheckImage(proposed);

        var image = (byte[])proposed.Clone();
        var kept = new List<QuanshengPolicyViolation>();

        // Settings first: rule 7 depends on the DTMF response, so channels are judged only once the settings are clean.
        for (int round = 0; round < 4; round++)
        {
            var violations = Check(current, image, txRanges);
            if (violations.Count == 0)
            {
                return new(image, kept);
            }

            var settings = violations.Where(v => v.Channel is null).ToArray();
            foreach (var v in settings.Length > 0 ? settings : violations)
            {
                Reset(current, image, v);
                kept.Add(v);
            }
        }

        throw new InvalidOperationException("The write policy overlay did not converge.");
    }

    private static void Reset(byte[] current, byte[] image, QuanshengPolicyViolation v)
    {
        if (v.Channel is int ch)
        {
            if (v.FieldId == "pttId")
            {
                ResetPttId(current, image, ch);
            }
            else
            {
                QuanshengChannelCodec.CopyChannelBytes(current, image, ch);
            }

            return;
        }

        var tail = QuanshengSettingsFields.DtmfTailFields.FirstOrDefault(f => f.Id == v.FieldId);
        if (tail.Id is not null)
        {
            current.AsSpan(tail.Offset, tail.Size).CopyTo(image.AsSpan(tail.Offset));
            return;
        }

        switch (v.FieldId)
        {
            case "roger":
                image[QuanshengSettingsFields.RogerOffset] = current[QuanshengSettingsFields.RogerOffset];
                break;
            case "vox":
                image[QuanshengSettingsFields.VoxSwitchOffset] = current[QuanshengSettingsFields.VoxSwitchOffset];
                image[QuanshengSettingsFields.VoxLevelOffset] = current[QuanshengSettingsFields.VoxLevelOffset];
                break;
            case "rxMode":
                image[QuanshengSettingsFields.CrossBandOffset] = current[QuanshengSettingsFields.CrossBandOffset];
                break;
            case "rpSte":
                image[QuanshengSettingsFields.RpSteOffset] = current[QuanshengSettingsFields.RpSteOffset];
                break;
            case "dtmfResponse":
                image[QuanshengSettingsFields.DtmfResponseOffset] = current[QuanshengSettingsFields.DtmfResponseOffset];
                break;
            case "permitRemoteKill":
                image[QuanshengSettingsFields.PermitRemoteKillOffset] = current[QuanshengSettingsFields.PermitRemoteKillOffset];
                break;
            case "eeprom":
                foreach (var (start, end) in ChangedSpansOutsideAllowList(current, image))
                {
                    current.AsSpan(start, end - start).CopyTo(image.AsSpan(start));
                }

                break;
            default:
                var side = QuanshengSettingsFields.SideKeys.First(k => k.Id == v.FieldId);
                int mask = side.Shift == 0 ? 0xFF : 0xFE; // M long keeps the beep bit (bit 0) of the proposed image.
                image[side.Offset] = (byte)((image[side.Offset] & ~mask) | (current[side.Offset] & mask));
                break;
        }
    }

    /// <summary>
    /// Keep only the PTT ID of a proposed channel at the radio's raw bits (Off for a slot that is empty now or whose
    /// byte 13 is erased); every other field of the proposal stays. Byte 13 = ((PTT ID &amp; 7) &lt;&lt; 1) | DTMF decode
    /// (<c>settings.c:626-630</c>, <c>radio.c:302-315</c>).
    /// </summary>
    private static void ResetPttId(byte[] current, byte[] image, int ch)
    {
        if (QuanshengChannelCodec.Decode(image, ch).IsEmpty)
        {
            return;
        }

        int offset = QuanshengChannelCodec.DataOffset(ch) + 13;
        int targetBits = 0;
        if (!QuanshengChannelCodec.Decode(current, ch).IsEmpty && current[offset] != 0xFF)
        {
            targetBits = current[offset] & 0x0E;
        }

        byte raw = image[offset];
        image[offset] = (byte)((raw & ~0x0E) | targetBits);
    }

    private static void CheckOnlyOff(
        List<QuanshengPolicyViolation> violations, string fieldId, byte[] current, byte[] proposed, int offset, Func<byte, int> effective,
        string message)
    {
        int before = effective(current[offset]);
        int after = effective(proposed[offset]);
        if (after != before && after != 0)
        {
            violations.Add(new(fieldId, message));
        }
    }

    private static bool InBand(uint frequency10Hz, IReadOnlyList<FrequencyRange> txRanges)
    {
        long hz = frequency10Hz * 10L;
        foreach (var range in txRanges)
        {
            if (range.Contains(hz))
            {
                return true;
            }
        }

        return false;
    }

    private static List<(int Start, int End)> ChangedSpansOutsideAllowList(byte[] current, byte[] proposed)
    {
        var spans = new List<(int Start, int End)>();
        int start = -1;
        for (int i = 0; i <= QuanshengEepromMap.Size; i++)
        {
            bool outside = i < QuanshengEepromMap.Size && current[i] != proposed[i] && !IsWritableByte(i);
            if (outside && start < 0)
            {
                start = i;
            }
            else if (!outside && start >= 0)
            {
                spans.Add((start, i));
                start = -1;
            }
        }

        return spans;
    }

    private static bool IsWritableByte(int offset)
    {
        foreach (var range in QuanshengEepromMap.WritableRanges)
        {
            if (range.Contains(offset))
            {
                return true;
            }
        }

        return false;
    }
}
