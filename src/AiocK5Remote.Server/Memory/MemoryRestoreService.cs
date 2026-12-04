// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Server.Memory;

/// <summary>At start-up, takes the radio memory image kept by the last run (<see cref="RadioMemoryService.RestoreKeptImage"/>).</summary>
/// <param name="memory">The memory service.</param>
internal sealed class MemoryRestoreService(RadioMemoryService memory) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        memory.RestoreKeptImage();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
