// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Alsa;

/// <summary>
/// Open/close/reopen policy shared by the ALSA endpoints. Used by one worker thread only. Xruns are recovered in
/// place; any other error (unplug: <c>-ENODEV</c>, <c>-EBADFD</c>, <c>-EIO</c>), an open failure or a missing libasound
/// closes the device and reopens it after a doubling back-off.
/// </summary>
internal sealed class AlsaDeviceConnection
{
    private readonly IAlsaPcm _pcm;
    private readonly AlsaOpenRequest _request;
    private readonly AlsaDeviceOptions _options;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stop;
    private TimeSpan _delay;
    private bool _backOffPending;
    private volatile string? _lastError;

    public AlsaDeviceConnection(
        IAlsaPcm pcm, AlsaOpenRequest request, AlsaDeviceOptions options, TimeProvider time, CancellationToken stop)
    {
        _pcm = pcm;
        _request = request;
        _options = options;
        _time = time;
        _stop = stop;
        _delay = options.ReopenInitialDelay;
    }

    /// <summary>Gets a value indicating whether the device is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the most recent device error, or <see langword="null"/> if none happened.</summary>
    public string? LastError => _lastError;

    /// <summary>Open the device if it is closed, waiting out the back-off after a failure.</summary>
    /// <returns><see langword="true"/> when the device is open; <see langword="false"/> when stopping.</returns>
    public bool EnsureOpen()
    {
        while (!IsOpen)
        {
            if (_stop.IsCancellationRequested)
            {
                return false;
            }

            if (_backOffPending)
            {
                if (!WaitBackOff(_delay))
                {
                    return false;
                }

                _delay = TimeSpan.FromTicks(Math.Min(_delay.Ticks * 2, _options.ReopenMaxDelay.Ticks));
            }

            int rc;
            try
            {
                rc = _pcm.Open(_request);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _lastError = $"Cannot load {AlsaNative.Library}: {ex.Message}";
                _backOffPending = true;
                continue;
            }

            if (rc < 0)
            {
                _lastError = $"Cannot open {_request.Device}: {_pcm.DescribeError(rc)}";
                _backOffPending = true;
                continue;
            }

            IsOpen = true;
            _backOffPending = false;
            _delay = _options.ReopenInitialDelay;
        }

        return true;
    }

    /// <summary>Handle a negative return of wait/read/write: recover an xrun in place, otherwise close and back off.</summary>
    public void HandleError(int error, string operation)
    {
        if (AlsaErrors.IsRecoverable(error))
        {
            var rc = _pcm.Recover(error);
            if (rc >= 0)
            {
                return;
            }

            error = rc;
            operation = "recover";
        }

        Fail($"{operation} on {_request.Device} failed: {_pcm.DescribeError(error)}");
    }

    /// <summary>Close the device and schedule a reopen after the back-off.</summary>
    public void Fail(string error)
    {
        _lastError = error;
        Close();
        _backOffPending = true;
    }

    /// <summary>Close the device if it is open.</summary>
    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        try
        {
            _pcm.Close();
        }
        catch (Exception ex)
        {
            _lastError = $"close of {_request.Device} failed: {ex.Message}";
        }
    }

    private bool WaitBackOff(TimeSpan delay)
    {
        try
        {
            Task.Delay(delay, _time, _stop).GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
