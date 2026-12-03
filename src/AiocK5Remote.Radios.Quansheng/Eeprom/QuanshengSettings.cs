// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Collections.ObjectModel;
using System.Globalization;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>How a setting is edited.</summary>
public enum QuanshengSettingKind
{
    /// <summary>One of <see cref="QuanshengSettingField.Options"/>; the value is the option's <see cref="QuanshengSettingOption.Value"/>.</summary>
    Select,

    /// <summary>An integer between <see cref="QuanshengSettingField.Min"/> and <see cref="QuanshengSettingField.Max"/>.</summary>
    Number,

    /// <summary>Text of <see cref="QuanshengSettingField.MinLength"/>..<see cref="QuanshengSettingField.MaxLength"/> characters from <see cref="QuanshengSettingField.AllowedChars"/>.</summary>
    Text,

    /// <summary>On/off; the value is <c>true</c> or <c>false</c>.</summary>
    Toggle,
}

/// <summary>One choice of a <see cref="QuanshengSettingKind.Select"/> setting.</summary>
/// <param name="Value">The value sent back in a change.</param>
/// <param name="Label">The label, as the radio shows it where possible.</param>
/// <param name="Disabled">The option is shown but cannot be selected.</param>
/// <param name="DisabledReason">Why it cannot be selected.</param>
public sealed record QuanshengSettingOption(string Value, string Label, bool Disabled = false, string? DisabledReason = null);

/// <summary>A setting with its current value decoded from an EEPROM image.</summary>
public sealed record QuanshengSettingField
{
    /// <summary>Gets the camelCase id used in changes.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the id of the group the setting belongs to.</summary>
    public required string Group { get; init; }

    /// <summary>Gets the radio menu name (<c>ui/menu.c</c> <c>MenuList</c>), or <see langword="null"/> when the radio has no menu for it.</summary>
    public string? Menu { get; init; }

    /// <summary>Gets the human-readable label.</summary>
    public required string Label { get; init; }

    /// <summary>Gets how the setting is edited.</summary>
    public required QuanshengSettingKind Kind { get; init; }

    /// <summary>Gets the current value as the radio uses it (the firmware fallback when the stored value is invalid).</summary>
    public required string Value { get; init; }

    /// <summary>Gets the choices of a select.</summary>
    public IReadOnlyList<QuanshengSettingOption> Options { get; init; } = [];

    /// <summary>Gets the smallest number.</summary>
    public int? Min { get; init; }

    /// <summary>Gets the largest number.</summary>
    public int? Max { get; init; }

    /// <summary>Gets the shortest text.</summary>
    public int? MinLength { get; init; }

    /// <summary>Gets the longest text.</summary>
    public int? MaxLength { get; init; }

    /// <summary>Gets the characters a text may contain, or <see langword="null"/> for printable ASCII.</summary>
    public string? AllowedChars { get; init; }

    /// <summary>Gets the unit of a number, for example <c>s</c> or <c>x10 ms</c>.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets the value the firmware falls back to (<c>SETTINGS_InitEEPROM</c>).</summary>
    public required string Default { get; init; }

    /// <summary>Gets a value indicating whether aioc-k5-remote refuses to change the setting.</summary>
    public bool ReadOnly => ReadOnlyReason is not null;

    /// <summary>Gets why the setting is read-only, or <see langword="null"/> when editable.</summary>
    public string? ReadOnlyReason { get; init; }

    /// <summary>Gets an explanation shown next to the setting.</summary>
    public string? Help { get; init; }

    /// <summary>Gets a value indicating whether the stored value is invalid (the radio uses <see cref="Value"/> instead).</summary>
    public bool Invalid { get; init; }

    /// <summary>Gets the message for an invalid stored value, or <see langword="null"/>.</summary>
    public string? InvalidMessage { get; init; }
}

/// <summary>A group of settings, ordered like the radio menu.</summary>
/// <param name="Id">Group id (<c>receive</c>, <c>transmit</c>, <c>keys</c>, <c>display</c>, <c>scan</c>, <c>dtmf</c>, <c>battery</c>, <c>hidden</c>).</param>
/// <param name="Label">Human-readable label.</param>
/// <param name="Fields">The settings of the group.</param>
public sealed record QuanshengSettingGroup(string Id, string Label, IReadOnlyList<QuanshengSettingField> Fields);

/// <summary>A refused change.</summary>
/// <param name="FieldId">The setting id, as sent.</param>
/// <param name="Message">Why the change was refused.</param>
public sealed record QuanshengSettingProblem(string FieldId, string Message);

/// <summary>The result of <see cref="QuanshengSettingsCodec.Apply"/>.</summary>
/// <param name="Image">A new image with the accepted changes; the input image is never modified.</param>
/// <param name="Problems">The refused changes; empty when every change was applied.</param>
public sealed record QuanshengSettingsApplyResult(byte[] Image, IReadOnlyList<QuanshengSettingProblem> Problems);

/// <summary>
/// The radio settings of the QuanshengDock firmware 0.32.21q that live in the EEPROM, grouped like the radio menu.
/// Only menu items compiled into 0.32.21q are listed; settings aioc-k5-remote must not change carry a read-only reason.
/// </summary>
public static class QuanshengSettingsSchema
{
    private static readonly ReadOnlyCollection<(string Id, string Label)> GroupOrder = new(
    [
        ("receive", "Receive"),
        ("transmit", "Transmit"),
        ("keys", "Keys"),
        ("display", "Display"),
        ("scan", "Scan"),
        ("dtmf", "DTMF"),
        ("battery", "Battery"),
        ("hidden", "Hidden menu"),
    ]);

    /// <summary>Gets the ids of every setting, in schema order.</summary>
    public static IReadOnlyList<string> FieldIds { get; } =
        new ReadOnlyCollection<string>(QuanshengSettingsFields.All.Select(d => d.Id).ToArray());

    /// <summary>Gets the ids of the read-only settings.</summary>
    public static IReadOnlyList<string> ReadOnlyFieldIds { get; } =
        new ReadOnlyCollection<string>(QuanshengSettingsFields.All.Where(d => d.ReadOnlyReason is not null).Select(d => d.Id).ToArray());

    /// <summary>Decode every setting of an image.</summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <returns>The groups in menu order.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public static IReadOnlyList<QuanshengSettingGroup> Groups(byte[] image)
    {
        QuanshengSettingsFields.CheckImage(image);
        var fields = QuanshengSettingsFields.All.Select(d => Describe(d, image)).ToArray();
        return GroupOrder
            .Select(g => new QuanshengSettingGroup(g.Id, g.Label, fields.Where(f => f.Group == g.Id).ToArray()))
            .ToArray();
    }

    /// <summary>Decode the current values only.</summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <returns>Setting id -> value as the radio uses it.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public static IReadOnlyDictionary<string, string> Values(byte[] image)
    {
        QuanshengSettingsFields.CheckImage(image);
        return QuanshengSettingsFields.All.ToDictionary(d => d.Id, d => d.Decode(image).Value, StringComparer.Ordinal);
    }

    private static QuanshengSettingField Describe(QuanshengSettingDescriptor d, byte[] image)
    {
        var decoded = d.Decode(image);
        var options = d.OptionsFor?.Invoke(image) ?? d.Options;
        return new QuanshengSettingField
        {
            Id = d.Id,
            Group = d.Group,
            Menu = d.Menu,
            Label = d.Label,
            Kind = d.Kind,
            Value = decoded.Value,
            Options = options,
            Min = d.Min,
            Max = d.Max,
            MinLength = d.MinLength,
            MaxLength = d.MaxLength,
            AllowedChars = d.AllowedChars,
            Unit = d.Unit,
            Default = d.Default,
            ReadOnlyReason = d.ReadOnlyReason,
            Help = d.Help,
            Invalid = !decoded.Valid,
            InvalidMessage = decoded.Valid ? null : $"invalid in EEPROM, the radio uses {LabelOf(d, options, decoded.Value)}",
        };
    }

    private static string LabelOf(QuanshengSettingDescriptor d, IReadOnlyList<QuanshengSettingOption> options, string value)
    {
        var option = options.FirstOrDefault(o => o.Value == value);
        if (option is not null)
        {
            return option.Label;
        }

        return d.Kind switch
        {
            QuanshengSettingKind.Toggle => value == "true" ? "ON" : "OFF",
            QuanshengSettingKind.Text => value.Length == 0 ? "nothing" : $"\"{value}\"",
            _ => d.Unit is null ? value : string.Create(CultureInfo.InvariantCulture, $"{value} {d.Unit}"),
        };
    }
}

/// <summary>Apply setting changes to an EEPROM image.</summary>
public static class QuanshengSettingsCodec
{
    /// <summary>
    /// Apply changes to a copy of an image, patching only the bytes and bits of the changed editable settings.
    /// A change to the value the radio already uses is ignored. Unknown ids, read-only settings and values the
    /// radio menu would not offer are refused with a problem; the other changes are still applied.
    /// </summary>
    /// <param name="image">The current 8 KiB image (not modified).</param>
    /// <param name="changes">Setting id -> new value (<see cref="QuanshengSettingField.Value"/> format).</param>
    /// <returns>The new image and the refused changes.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public static QuanshengSettingsApplyResult Apply(byte[] image, IReadOnlyDictionary<string, string> changes)
    {
        QuanshengSettingsFields.CheckImage(image);
        ArgumentNullException.ThrowIfNull(changes);

        var result = (byte[])image.Clone();
        var problems = new List<QuanshengSettingProblem>();
        var backlightChanged = new List<string>(2);

        // Apply in schema order so composite settings are deterministic regardless of the dictionary order.
        foreach (var id in changes.Keys.Where(k => !QuanshengSettingsFields.ById.ContainsKey(k)).Order(StringComparer.Ordinal))
        {
            problems.Add(new(id, "unknown setting"));
        }

        foreach (var d in QuanshengSettingsFields.All)
        {
            if (!changes.TryGetValue(d.Id, out var raw))
            {
                continue;
            }

            string value = QuanshengSettingsFields.Normalize(d, raw ?? string.Empty);
            var current = d.Decode(image);
            if (current.Valid && current.Value == value)
            {
                // Not a change (a form may post every field, read-only ones included).
                continue;
            }

            if (d.ReadOnlyReason is not null || d.Encode is null)
            {
                problems.Add(new(d.Id, $"read-only: {d.ReadOnlyReason}"));
                continue;
            }

            string? problem = d.Encode(image, result, value);
            if (problem is not null)
            {
                problems.Add(new(d.Id, problem));
                continue;
            }

            if (d.Id is QuanshengSettingsFields.BacklightMinId or QuanshengSettingsFields.BacklightMaxId)
            {
                backlightChanged.Add(d.Id);
            }
        }

        // app/menu.c:529-537: the radio keeps BLMin below BLMax; refuse (and undo) a pair that breaks it.
        if (backlightChanged.Count > 0 && !QuanshengSettingsFields.BacklightOrderValid(result))
        {
            foreach (var id in backlightChanged)
            {
                problems.Add(new(id, "BLMin must be below BLMax"));
            }

            result[QuanshengSettingsFields.BacklightOffset] = image[QuanshengSettingsFields.BacklightOffset];
        }

        return new(result, problems);
    }
}
