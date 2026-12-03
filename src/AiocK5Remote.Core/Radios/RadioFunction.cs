// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Radios;

/// <summary>A one-click radio function offered by <see cref="IRadioFunctions"/>.</summary>
/// <param name="Id">Stable identifier sent by clients (for example <c>band</c>).</param>
/// <param name="Label">Short button label.</param>
/// <param name="Description">What the function does, shown as a tooltip.</param>
public sealed record RadioFunction(string Id, string Label, string Description);
