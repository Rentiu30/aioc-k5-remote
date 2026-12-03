// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Radios;

/// <summary>A radio driver that offers one-click functions (for example key macros).</summary>
public interface IRadioFunctions
{
    /// <summary>Gets the functions, in display order.</summary>
    IReadOnlyList<RadioFunction> Functions { get; }

    /// <summary>Run a function.</summary>
    /// <param name="id">The <see cref="RadioFunction.Id"/> of one of <see cref="Functions"/>.</param>
    /// <param name="cancellationToken">Token that cancels the function.</param>
    /// <returns>A task that completes when the function has been sent to the radio.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not one of <see cref="Functions"/>.</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    Task ExecuteFunctionAsync(string id, CancellationToken cancellationToken);
}
