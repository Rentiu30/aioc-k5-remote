// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>An AIOC setting that can key the transmitter on its own.</summary>
/// <param name="Id">Stable identifier: <c>ptt1-source</c>, <c>ptt2-source</c> or <c>foxhunt-interval</c>.</param>
/// <param name="Description">What changes, for example <c>PTT1 source: NONE -&gt; VPTT</c>.</param>
public sealed record AiocTxRiskItem(string Id, string Description);

/// <summary>
/// Finds AIOC settings that can transmit without the TX guard: virtual PTT as a PTT source, any PTT source the active
/// radio profile does not key through, and a fox hunt interval above 0 (gated by the TX enable stages); PTT sources
/// the radio profile refuses outright (never granted); and read-back states that key the radio outside the guard.
/// </summary>
public static class AiocTxRisk
{
    /// <summary>Identifier of the PTT1 source item.</summary>
    public const string Ptt1Source = "ptt1-source";

    /// <summary>Identifier of the PTT2 source item.</summary>
    public const string Ptt2Source = "ptt2-source";

    /// <summary>Identifier of the fox hunt interval item.</summary>
    public const string FoxhuntInterval = "foxhunt-interval";

    /// <summary>Identifier of a refused PTT1 source (set, or newly set by a change).</summary>
    public const string Ptt1SourceRefused = "ptt1-source-refused";

    /// <summary>Identifier of a refused PTT2 source (set, or newly set by a change).</summary>
    public const string Ptt2SourceRefused = "ptt2-source-refused";

    /// <summary>Identifier of an active PTT1 output the radio profile does not key through.</summary>
    public const string Ptt1Active = "ptt1-active";

    /// <summary>Identifier of an active PTT2 output the radio profile does not key through.</summary>
    public const string Ptt2Active = "ptt2-active";

    /// <summary>List every transmit-capable item a change newly enables. Bits that are already set are not listed.</summary>
    /// <param name="current">The settings now.</param>
    /// <param name="proposed">The settings after the change.</param>
    /// <param name="usedByProfile">PTT sources the active radio profile keys through (<see cref="AiocPttSource.None"/> for the Quansheng mirror path).</param>
    /// <returns>The newly enabled items; empty when the change cannot transmit on its own.</returns>
    public static IReadOnlyList<AiocTxRiskItem> TransmitCapableChanges(AiocSettings current, AiocSettings proposed, AiocPttSource usedByProfile)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(proposed);
        var items = new List<AiocTxRiskItem>();
        AddPtt(items, Ptt1Source, "PTT1", current.Ptt1Source, proposed.Ptt1Source, usedByProfile);
        AddPtt(items, Ptt2Source, "PTT2", current.Ptt2Source, proposed.Ptt2Source, usedByProfile);
        if (current.FoxhuntInterval == 0 && proposed.FoxhuntInterval > 0)
        {
            items.Add(new AiocTxRiskItem(
                FoxhuntInterval,
                string.Create(CultureInfo.InvariantCulture, $"Fox hunt interval: 0 -> {proposed.FoxhuntInterval} s")));
        }

        return items;
    }

    /// <summary>List the transmit-capable items that are active in a settings set (shown as flags, not refused).</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="usedByProfile">PTT sources the active radio profile keys through.</param>
    /// <returns>The active items.</returns>
    public static IReadOnlyList<AiocTxRiskItem> ActiveTransmitCapable(AiocSettings settings, AiocPttSource usedByProfile)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var items = new List<AiocTxRiskItem>();
        if (Risky(settings.Ptt1Source, usedByProfile) is { } ptt1 && ptt1 != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(Ptt1Source, $"PTT1 source: {AiocSourceNames.Format(ptt1)}"));
        }

        if (Risky(settings.Ptt2Source, usedByProfile) is { } ptt2 && ptt2 != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(Ptt2Source, $"PTT2 source: {AiocSourceNames.Format(ptt2)}"));
        }

        if (settings.FoxhuntInterval > 0)
        {
            items.Add(new AiocTxRiskItem(
                FoxhuntInterval,
                string.Create(CultureInfo.InvariantCulture, $"Fox hunt interval: {settings.FoxhuntInterval} s")));
        }

        return items;
    }

    /// <summary>
    /// List every PTT source the radio profile refuses that a change newly sets. Unlike
    /// <see cref="TransmitCapableChanges"/>, these are never granted, whatever the TX enable stages say. Clearing a
    /// refused source, or keeping one that is already set while changing something else, is not listed.
    /// </summary>
    /// <param name="before">The settings now (for "store to flash": the firmware defaults).</param>
    /// <param name="after">The settings after the change (for "store to flash": the settings now).</param>
    /// <param name="refusedByProfile">PTT sources the active radio profile refuses.</param>
    /// <returns>The refused items; empty when the change sets no refused source.</returns>
    public static IReadOnlyList<AiocTxRiskItem> RefusedChanges(AiocSettings before, AiocSettings after, AiocPttSource refusedByProfile)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var items = new List<AiocTxRiskItem>();
        AddRefused(items, Ptt1SourceRefused, "PTT1", before.Ptt1Source, after.Ptt1Source, refusedByProfile);
        AddRefused(items, Ptt2SourceRefused, "PTT2", before.Ptt2Source, after.Ptt2Source, refusedByProfile);
        return items;
    }

    /// <summary>
    /// List the states read back from the AIOC that key, or can key, the radio outside the TX guard: a refused PTT
    /// source that is set, and a PTT output that is active while the radio profile never keys through the AIOC.
    /// </summary>
    /// <param name="settings">The settings read back.</param>
    /// <param name="refusedByProfile">PTT sources the active radio profile refuses.</param>
    /// <param name="usedByProfile">PTT sources the active radio profile keys through.</param>
    /// <returns>The alerts; empty when nothing is wrong.</returns>
    public static IReadOnlyList<AiocTxRiskItem> KeyingAlerts(AiocSettings settings, AiocPttSource refusedByProfile, AiocPttSource usedByProfile)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var items = new List<AiocTxRiskItem>();
        var ptt1 = settings.Ptt1Source & refusedByProfile;
        if (ptt1 != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(Ptt1SourceRefused, $"PTT1 source {AiocSourceNames.Format(ptt1)} is set"));
        }

        var ptt2 = settings.Ptt2Source & refusedByProfile;
        if (ptt2 != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(Ptt2SourceRefused, $"PTT2 source {AiocSourceNames.Format(ptt2)} is set"));
        }

        // A profile that keys through an AIOC output has its own TX guard path for it; one that never does must
        // never see an active output.
        if (usedByProfile == AiocPttSource.None)
        {
            if (settings.Ptt1Active)
            {
                items.Add(new AiocTxRiskItem(Ptt1Active, "the AIOC reports PTT1 active"));
            }

            if (settings.Ptt2Active)
            {
                items.Add(new AiocTxRiskItem(Ptt2Active, "the AIOC reports PTT2 active"));
            }
        }

        return items;
    }

    private static void AddRefused(List<AiocTxRiskItem> items, string id, string name, AiocPttSource before, AiocPttSource after, AiocPttSource refused)
    {
        var newlySet = after & ~before & refused;
        if (newlySet != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(
                id,
                $"{name} source: {AiocSourceNames.Format(before)} -> {AiocSourceNames.Format(after)} ({AiocSourceNames.Format(newlySet)} is refused for this radio profile)"));
        }
    }

    // Virtual PTT always counts: it keys on audio, not on a line the profile controls.
    private static AiocPttSource Risky(AiocPttSource bits, AiocPttSource usedByProfile) =>
        bits & (~usedByProfile | AiocPttSource.Vptt);

    private static void AddPtt(List<AiocTxRiskItem> items, string id, string name, AiocPttSource current, AiocPttSource proposed, AiocPttSource usedByProfile)
    {
        var newlySet = proposed & ~current;
        if (Risky(newlySet, usedByProfile) != AiocPttSource.None)
        {
            items.Add(new AiocTxRiskItem(id, $"{name} source: {AiocSourceNames.Format(current)} -> {AiocSourceNames.Format(proposed)}"));
        }
    }
}
