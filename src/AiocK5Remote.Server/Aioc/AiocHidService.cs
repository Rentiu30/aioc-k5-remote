// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Hardware.Aioc;
using AiocK5Remote.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Aioc;

/// <summary>
/// Owns the connection to the AIOC's HID interface (<c>AiocK5Remote:Aioc:Hid</c>). The device is located on first use and
/// again after an I/O error; when none is available, the reason is reported and nothing else is affected.
/// </summary>
internal sealed class AiocHidService : IDisposable
{
    private readonly string _setting;
    private readonly Func<string, AiocHidLocation> _locate;
    private readonly ILogger<AiocHidService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AiocHidLocation? _location;
    private string? _lastUnavailableReason;

    /// <summary>Create the service.</summary>
    /// <param name="options">Server settings.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="locate">Locator override for tests; <see langword="null"/> for <see cref="AiocHidLocator.Locate"/>.</param>
    public AiocHidService(IOptions<AiocK5RemoteOptions> options, ILogger<AiocHidService> logger, Func<string, AiocHidLocation>? locate = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _setting = options.Value.Aioc.Hid;
        _logger = logger;
        _locate = locate ?? (setting => AiocHidLocator.Locate(setting));
    }

    /// <summary>Run an operation on the device, locating it first if needed.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="operation">The operation on the client.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>The location used and the result, or the location with the reason when unavailable or failed.</returns>
    public async Task<(AiocHidLocation Location, T? Result, string? Error)> RunAsync<T>(
        Func<AiocHidClient, CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // An unavailable device is looked for again on every request (it may have been plugged in meanwhile).
            var location = _location is { Available: true } found ? found : _location = Locate();
            if (location.Client is not { } client)
            {
                return (location, default, location.Reason);
            }

            try
            {
                return (location, await operation(client, cancellationToken).ConfigureAwait(false), null);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or ObjectDisposedException)
            {
                _logger.LogWarning(ex, "The AIOC at {Path} failed; it is located again on the next request.", client.Path);
                client.Dispose();
                _location = null;
                return (location, default, $"The AIOC at {client.Path} failed: {ex.Message}");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Close the device.</summary>
    public void Dispose()
    {
        _location?.Client?.Dispose();
        _location = null;
        _gate.Dispose();
    }

    private AiocHidLocation Locate()
    {
        var location = _locate(_setting);
        if (location.Available)
        {
            _lastUnavailableReason = null;
            _logger.LogInformation("AIOC settings interface found at {Path}.", location.Client!.Path);
        }
        else if (!string.Equals(_lastUnavailableReason, location.Reason, StringComparison.Ordinal))
        {
            // The alert monitor looks again every few seconds: report a reason once, not on every attempt.
            _lastUnavailableReason = location.Reason;
            _logger.LogInformation("AIOC settings interface not available: {Reason}", location.Reason);
        }
        else
        {
            _logger.LogDebug("AIOC settings interface still not available: {Reason}", location.Reason);
        }

        return location;
    }
}
