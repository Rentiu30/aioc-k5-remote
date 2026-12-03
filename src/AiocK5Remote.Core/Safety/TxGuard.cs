// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Ptt;
using AiocK5Remote.Core.Radios;

namespace AiocK5Remote.Core.Safety;

/// <summary>
/// The single gate every transmission passes through. It enforces <see cref="TxGuardOptions"/>, grants one
/// lease at a time, mints the <see cref="TxPermit"/> a PTT controller needs, runs the dead-man and
/// transmission time-out timers, and audits every decision.
/// </summary>
/// <remarks>
/// <para>
/// The guard's state is protected by a short lock that is never held across I/O, so <see cref="Heartbeat"/> and
/// refusals never wait for a PTT controller. Calls to one controller are serialised per path and every call has a
/// deadline (<see cref="TxGuardOptions.ControllerCallTimeout"/>); a call that misses it counts as failed.
/// </para>
/// <para>
/// The dead-man and time-out timers start when the lease is granted, before the controller is asked to key, so a
/// slow or hanging key request is still bounded by them.
/// </para>
/// <para>
/// A failed unkey latches every further key request (<see cref="TxRefusalReason.UnkeyFailedPreviously"/>) and is
/// retried in the background with a doubling delay. A successful retry clears the latch once no path has an
/// outstanding failure. When the retries are exhausted the guard raises <see cref="Escalated"/>, records it in
/// <see cref="Health"/> and, if the controller implements <see cref="IPttLastResort"/>, forces its safe state once;
/// the latch then stays until <see cref="UnkeyAllAsync"/> succeeds.
/// </para>
/// </remarks>
public sealed class TxGuard : IAsyncDisposable
{
    private readonly TxGuardOptions _options;
    private readonly FrequencyRange[] _allowedRanges;
    private readonly HashSet<string> _enabledGatedPaths;
    private readonly ITxAuditSink _audit;
    private readonly TimeProvider _time;

    // Guards all mutable state below. Never held across an await or a controller call.
    private readonly Lock _state = new();
    private readonly Dictionary<string, RegisteredPath> _paths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UnkeyRetry> _retries = new(StringComparer.Ordinal);
    private ActiveTransmission? _active;
    private long _deadManGeneration;
    private int _unkeysInFlight;
    private bool _stopping;
    private bool _stopCompletedOk;
    private bool _unkeyFailed;
    private bool _retriesCancelled;
    private DateTimeOffset? _coolDownUntil;
    private TxEscalation? _lastEscalation;

    private readonly Lock _pendingLock = new();
    private Task _pendingSafetyAction = Task.CompletedTask;
    private long _auditFailures;

    /// <summary>Create a guard.</summary>
    /// <param name="options">Safety settings; validated and copied.</param>
    /// <param name="auditSink">Receives every audit event.</param>
    /// <param name="timeProvider">Clock and timers; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The options are inconsistent (see <see cref="TxGuardOptions.Validate"/>).</exception>
    public TxGuard(TxGuardOptions options, ITxAuditSink auditSink, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(auditSink);
        options.Validate();
        _options = options;
        _allowedRanges = [.. options.AllowedTxRanges];
        _enabledGatedPaths = new HashSet<string>(options.EnabledGatedTxPaths, StringComparer.Ordinal);
        _audit = auditSink;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Raised when a transmit path could not be unkeyed after every retry. Handlers run on a background thread;
    /// an exception thrown by a handler is swallowed and does not stop the other handlers or the guard.
    /// </summary>
    public event EventHandler<TxEscalation>? Escalated;

    /// <summary>
    /// Raised exactly once per granted lease when it ends (operator unkey, dead-man, time-out, disconnect, logout,
    /// server start or stop, a failed key), after the controller's unkey call has returned. Handlers run on the
    /// thread that ended the lease and must be short; an exception thrown by a handler is swallowed.
    /// </summary>
    public event EventHandler<TxLeaseEnded>? LeaseEnded;

    /// <summary>Gets a snapshot of the guard's safety-relevant state.</summary>
    public TxGuardHealth Health
    {
        get
        {
            lock (_state)
            {
                return new TxGuardHealth(_unkeyFailed, AuditFailureCount, _retries.Count, _lastEscalation);
            }
        }
    }

    /// <summary>
    /// Gets the combined task of the timer-driven actions (dead-man, time-out, unkey retries, escalation) scheduled
    /// so far, so tests can await them.
    /// </summary>
    internal Task PendingSafetyAction
    {
        get
        {
            lock (_pendingLock)
            {
                return _pendingSafetyAction;
            }
        }
    }

    /// <summary>Gets the active lease, or <see langword="null"/> when nothing is keyed.</summary>
    internal TxLease? ActiveLease
    {
        get
        {
            lock (_state)
            {
                return _active?.Lease;
            }
        }
    }

    /// <summary>Gets how many audit events the sink failed to record (the exception is swallowed).</summary>
    internal long AuditFailureCount => Interlocked.Read(ref _auditFailures);

    /// <summary>Register a transmit path and the controller that keys it.</summary>
    /// <param name="path">The transmit path.</param>
    /// <param name="controller">The controller for that path.</param>
    /// <exception cref="ArgumentException">A path with the same identifier is already registered.</exception>
    public void RegisterTxPath(TxPath path, IPttController controller)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(controller);
        lock (_state)
        {
            if (!_paths.TryAdd(path.Id, new RegisteredPath(path, controller)))
            {
                throw new ArgumentException($"Transmit path '{path.Id}' is already registered.", nameof(path));
            }

            // A path the last stop did not force off.
            _stopCompletedOk = false;
        }
    }

    /// <summary>
    /// Request to key a transmit path. Every refusal is audited and never reaches the controller.
    /// A repeated request by the current holder for the same path returns the existing lease (after the first
    /// request's key call has finished).
    /// </summary>
    /// <remarks>
    /// The dead-man and time-out timers run from the moment the lease is granted. If one of them, an unkey or a
    /// server stop ends the lease while the controller is still keying, the path is unkeyed as soon as that key call
    /// returns, and the returned lease has already ended (<see cref="Heartbeat"/> returns <see langword="false"/>).
    /// </remarks>
    /// <param name="holderId">Identifier of the requesting operator or session.</param>
    /// <param name="txPathId">Identifier of a registered transmit path.</param>
    /// <param name="frequencyHz">Transmit frequency in Hz, or <see langword="null"/> when unknown.</param>
    /// <param name="cancellationToken">
    /// Token that cancels the key request; a cancelled key call is treated like a failed one
    /// (<see cref="TxRefusalReason.KeyFailed"/>, followed by an unkey).
    /// </param>
    /// <returns>The decision, with the lease when granted.</returns>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled before the request was evaluated, or while waiting for the same holder's earlier key
    /// call.
    /// </exception>
    public async Task<TxKeyResult> KeyAsync(
        string holderId,
        string txPathId,
        long? frequencyHz,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(holderId);
        ArgumentException.ThrowIfNullOrEmpty(txPathId);
        cancellationToken.ThrowIfCancellationRequested();

        TxRefusalReason refusal;
        ActiveTransmission? existing = null;
        ActiveTransmission? active = null;
        lock (_state)
        {
            refusal = Evaluate(holderId, txPathId, frequencyHz, out var registered);
            if (refusal == TxRefusalReason.None)
            {
                if (_active is { } current)
                {
                    // Evaluate only lets the current holder of the same path through.
                    existing = current;
                }
                else
                {
                    var lease = new TxLease(Guid.NewGuid(), holderId, txPathId, frequencyHz, _time.GetUtcNow());
                    active = new ActiveTransmission(lease, new TxPermit(lease.Id, txPathId), registered!);

                    // Arm both timers before the controller is asked to key: a hanging key is still bounded.
                    active.DeadManTimer = StartDeadManTimerLocked(active);
                    active.TimeoutTimer = _time.CreateTimer(
                        _ => ScheduleSafetyAction(lease.Id, null, UnkeyReason.Timeout),
                        null,
                        _options.MaxTransmissionDuration,
                        Timeout.InfiniteTimeSpan);
                    _active = active;
                }
            }
        }

        if (refusal != TxRefusalReason.None)
        {
            Audit(TxAuditKind.KeyRefused, holderId, txPathId, frequencyHz, refusal);
            return new TxKeyResult(false, null, refusal);
        }

        if (existing is not null)
        {
            return await existing.KeyCompleted.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await KeyControllerAsync(active!, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Keep an active transmission alive by restarting the dead-man timer. Never waits for a controller.</summary>
    /// <param name="lease">The lease returned by <see cref="KeyAsync"/>.</param>
    /// <returns><see langword="true"/> if the lease is the active one; <see langword="false"/> if it has ended.</returns>
    public bool Heartbeat(TxLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        lock (_state)
        {
            var active = _active;
            if (active is null || active.Lease.Id != lease.Id)
            {
                return false;
            }

            active.DeadManTimer?.Dispose();
            active.DeadManTimer = StartDeadManTimerLocked(active);
            return true;
        }
    }

    /// <summary>Tell whether a lease is the active one. Never waits for a controller.</summary>
    /// <param name="lease">A lease returned by <see cref="KeyAsync"/>.</param>
    /// <returns><see langword="true"/> while the lease has not ended.</returns>
    public bool IsActive(TxLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        lock (_state)
        {
            return _active is { } active && active.Lease.Id == lease.Id;
        }
    }

    /// <summary>End a transmission. Does nothing if the lease is no longer active.</summary>
    /// <param name="lease">The lease returned by <see cref="KeyAsync"/>.</param>
    /// <param name="reason">Why the transmission ends.</param>
    /// <param name="cancellationToken">Not used: unkeying is never cancelled (each controller call has a deadline).</param>
    /// <returns>A task that completes when the controller call has finished (or missed its deadline).</returns>
    public async Task UnkeyAsync(
        TxLease lease,
        UnkeyReason reason = UnkeyReason.Operator,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        PendingUnkey? detached = null;
        lock (_state)
        {
            if (_active is { } active && active.Lease.Id == lease.Id)
            {
                detached = DetachActiveLocked(reason);
            }
        }

        await UnkeyDetachedAsync(detached).ConfigureAwait(false);
    }

    /// <summary>Unkey the active transmission if the given holder's client disconnected.</summary>
    /// <param name="holderId">Identifier of the disconnected operator or session.</param>
    /// <returns>A task that completes when any unkey has finished.</returns>
    public Task OnHolderDisconnectedAsync(string holderId) => UnkeyHolderAsync(holderId, UnkeyReason.ClientDisconnected);

    /// <summary>Unkey the active transmission if the given holder logged out.</summary>
    /// <param name="holderId">Identifier of the operator who logged out.</param>
    /// <returns>A task that completes when any unkey has finished.</returns>
    public Task OnHolderLoggedOutAsync(string holderId) => UnkeyHolderAsync(holderId, UnkeyReason.Logout);

    /// <summary>
    /// Force every registered path off at server start, whether or not anything is keyed, and audit a
    /// <see cref="TxAuditKind.ForcedUnkey"/> per path. Paths are unkeyed one after the other, each with its own
    /// deadline. Key requests are refused with <see cref="TxRefusalReason.UnkeyInProgress"/> meanwhile.
    /// </summary>
    /// <returns>A task that completes when every controller was asked to unkey.</returns>
    public async Task OnServerStartingAsync() =>
        await UnkeyEverythingAsync(UnkeyReason.ServerStarting, stop: false).ConfigureAwait(false);

    /// <summary>
    /// Refuse all further key requests, unkey the active transmission, then force every registered path off.
    /// </summary>
    /// <returns>A task that completes when every controller was asked to unkey.</returns>
    public async Task OnServerStoppingAsync()
    {
        var allOk = await UnkeyEverythingAsync(UnkeyReason.ServerStopping, stop: true).ConfigureAwait(false);
        lock (_state)
        {
            // Nothing can be keyed after a stop (_stopping refuses every request), so a clean stop needs no repeat.
            _stopCompletedOk = allOk && _failedPaths.Count == 0;
        }
    }

    /// <summary>
    /// Unkey the active transmission and force every registered path off. Clears the unkey-failure latch only
    /// if every unkey succeeds and no path has an outstanding failure.
    /// </summary>
    /// <param name="reason">Reason recorded in the audit trail.</param>
    /// <returns>A task that completes when every controller was asked to unkey.</returns>
    public async Task UnkeyAllAsync(UnkeyReason reason)
    {
        var allOk = await UnkeyEverythingAsync(reason, stop: false).ConfigureAwait(false);
        if (allOk)
        {
            lock (_state)
            {
                if (_failedPaths.Count == 0)
                {
                    _unkeyFailed = false;
                }
            }
        }
    }

    /// <summary>
    /// Same as <see cref="OnServerStoppingAsync"/>, then cancels every unkey retry that is still scheduled. The forced
    /// unkeys are skipped when a stop already completed with every unkey succeeding and no path failed since (nothing
    /// can be keyed after a stop), so a normal shutdown audits one <see cref="TxAuditKind.ForcedUnkey"/> per path.
    /// </summary>
    /// <returns>A task that completes when every controller was asked to unkey.</returns>
    public async ValueTask DisposeAsync()
    {
        bool stopped;
        lock (_state)
        {
            stopped = _stopCompletedOk && _active is null && _failedPaths.Count == 0;
        }

        if (!stopped)
        {
            await OnServerStoppingAsync().ConfigureAwait(false);
        }

        lock (_state)
        {
            _retriesCancelled = true;
            foreach (var retry in _retries.Values)
            {
                retry.Timer?.Dispose();
            }

            _retries.Clear();
        }
    }

    // Caller holds _state.
    private TxRefusalReason Evaluate(string holderId, string txPathId, long? frequencyHz, out RegisteredPath? registered)
    {
        registered = null;
        if (_stopping)
        {
            return TxRefusalReason.ServerStopping;
        }

        if (!_options.TxEnabled)
        {
            return TxRefusalReason.TxDisabled;
        }

        if (!_paths.TryGetValue(txPathId, out registered))
        {
            return TxRefusalReason.UnknownTxPath;
        }

        if (registered.Path.RequiresExplicitEnable && !_enabledGatedPaths.Contains(txPathId))
        {
            return TxRefusalReason.TxPathNotEnabled;
        }

        if (_unkeyFailed)
        {
            return TxRefusalReason.UnkeyFailedPreviously;
        }

        if (_unkeysInFlight > 0)
        {
            return TxRefusalReason.UnkeyInProgress;
        }

        if (_options.BandAllowListEnabled)
        {
            if (frequencyHz is not { } hz)
            {
                return TxRefusalReason.FrequencyUnknown;
            }

            if (!Array.Exists(_allowedRanges, range => range.Contains(hz)))
            {
                return TxRefusalReason.OutsideBandAllowList;
            }
        }

        if (_coolDownUntil is { } until && _time.GetUtcNow() < until)
        {
            return TxRefusalReason.CoolDownActive;
        }

        // One transmission at a time: the holder of the active lease may only re-request the same path.
        if (_active is { } active)
        {
            if (active.Lease.HolderId != holderId)
            {
                return TxRefusalReason.LeaseHeldByOther;
            }

            if (active.Lease.TxPathId != txPathId)
            {
                return TxRefusalReason.LeaseHeldOnOtherPath;
            }
        }

        return TxRefusalReason.None;
    }

    private async Task<TxKeyResult> KeyControllerAsync(ActiveTransmission active, CancellationToken cancellationToken)
    {
        var lease = active.Lease;
        var permit = active.Permit;
        var registered = active.Path;
        var granted = new TxKeyResult(true, lease, TxRefusalReason.None);
        var failed = new TxKeyResult(false, null, TxRefusalReason.KeyFailed);

        // Whether this call ended the lease; otherwise whoever detached it raises LeaseEnded.
        var endedHere = false;
        var error = await CallControllerAsync(
            registered,
            ct => registered.Controller.KeyAsync(permit, ct),
            cancellationToken,
            onSuccess: () =>
            {
                // Still holding the path's I/O slot: an unkey requested meanwhile runs after this audit.
                Audit(TxAuditKind.Keyed, lease.HolderId, lease.TxPathId, lease.FrequencyHz, TxRefusalReason.None);
                active.KeyCompleted.TrySetResult(granted);
            },
            onFailure: ex =>
            {
                permit.Revoke();
                lock (_state)
                {
                    if (ReferenceEquals(_active, active))
                    {
                        _active = null;
                        DisposeTimers(active);
                        endedHere = true;
                    }

                    // Covers the precautionary unkey below.
                    _unkeysInFlight++;
                }

                Audit(TxAuditKind.KeyRefused, lease.HolderId, lease.TxPathId, lease.FrequencyHz, TxRefusalReason.KeyFailed, detail: Describe(ex));
                active.KeyCompleted.TrySetResult(failed);
            }).ConfigureAwait(false);

        if (error is null)
        {
            return granted;
        }

        try
        {
            await UnkeyControllerAsync(registered, TxAuditKind.Unkeyed, UnkeyReason.KeyFailed, lease.HolderId, lease.FrequencyHz, null)
                .ConfigureAwait(false);
        }
        finally
        {
            ReleaseUnkeyInFlight();
        }

        if (endedHere)
        {
            RaiseLeaseEnded(lease, UnkeyReason.KeyFailed);
        }

        return failed;
    }

    private async Task UnkeyHolderAsync(string holderId, UnkeyReason reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(holderId);
        PendingUnkey? detached = null;
        lock (_state)
        {
            if (_active is { } active && active.Lease.HolderId == holderId)
            {
                detached = DetachActiveLocked(reason);
            }
        }

        await UnkeyDetachedAsync(detached).ConfigureAwait(false);
    }

    // Unkey the active transmission (if any), then force every registered path off, one after the other.
    // Returns false if any controller failed to unkey.
    private async Task<bool> UnkeyEverythingAsync(UnkeyReason reason, bool stop)
    {
        PendingUnkey? detached;
        RegisteredPath[] paths;
        lock (_state)
        {
            if (stop)
            {
                _stopping = true;
            }

            detached = DetachActiveLocked(reason);
            paths = [.. _paths.Values];

            // Refuse key requests for the whole sequence, so nothing is keyed between the active and the forced unkeys.
            _unkeysInFlight++;
        }

        try
        {
            var allOk = await UnkeyDetachedAsync(detached).ConfigureAwait(false);
            foreach (var registered in paths)
            {
                allOk &= await UnkeyControllerAsync(registered, TxAuditKind.ForcedUnkey, reason, null, null, null)
                    .ConfigureAwait(false);
            }

            return allOk;
        }
        finally
        {
            ReleaseUnkeyInFlight();
        }
    }

    // Caller holds _state. Ends the active transmission in the guard's state; the controller call happens later
    // (UnkeyDetachedAsync), outside the lock.
    private PendingUnkey? DetachActiveLocked(UnkeyReason reason)
    {
        var active = _active;
        if (active is null)
        {
            return null;
        }

        _active = null;
        active.Permit.Revoke();
        DisposeTimers(active);
        var now = _time.GetUtcNow();
        if (reason == UnkeyReason.Timeout)
        {
            _coolDownUntil = now + _options.TimeoutCoolDown;
        }

        _unkeysInFlight++;
        return new PendingUnkey(active, reason, now - active.Lease.KeyedAt);
    }

    // Returns false only if the controller failed to unkey.
    private async Task<bool> UnkeyDetachedAsync(PendingUnkey? detached)
    {
        if (detached is not { } pending)
        {
            return true;
        }

        var lease = pending.Active.Lease;
        bool unkeyed;
        try
        {
            unkeyed = await UnkeyControllerAsync(
                pending.Active.Path,
                TxAuditKind.Unkeyed,
                pending.Reason,
                lease.HolderId,
                lease.FrequencyHz,
                pending.Duration).ConfigureAwait(false);
        }
        finally
        {
            ReleaseUnkeyInFlight();
        }

        RaiseLeaseEnded(lease, pending.Reason);
        return unkeyed;
    }

    // Never throws: a faulty subscriber must not break an unkey or the other subscribers.
    private void RaiseLeaseEnded(TxLease lease, UnkeyReason reason)
    {
        if (LeaseEnded is not { } handlers)
        {
            return;
        }

        var ended = new TxLeaseEnded(lease, reason);
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<TxLeaseEnded>>())
        {
            try
            {
                handler(this, ended);
            }
            catch (Exception)
            {
                // Swallowed like the Escalated handlers.
            }
        }
    }

    // Unkey is never cancelled, only bounded by the call deadline: a stuck transmitter is worse than a slow shutdown.
    // A failure latches key requests and schedules background retries.
    private async Task<bool> UnkeyControllerAsync(
        RegisteredPath registered,
        TxAuditKind successKind,
        UnkeyReason reason,
        string? holderId,
        long? frequencyHz,
        TimeSpan? duration)
    {
        var pathId = registered.Path.Id;
        var error = await CallControllerAsync(
            registered,
            registered.Controller.UnkeyAsync,
            CancellationToken.None,
            onSuccess: () =>
            {
                lock (_state)
                {
                    MarkUnkeySucceededLocked(pathId);
                }

                Audit(successKind, holderId, pathId, frequencyHz, TxRefusalReason.None, reason, duration);
            },
            onFailure: ex =>
            {
                var detail = Describe(ex);
                lock (_state)
                {
                    _unkeyFailed = true;
                    _failedPaths.Add(pathId);
                }

                Audit(TxAuditKind.UnkeyFailed, holderId, pathId, frequencyHz, TxRefusalReason.None, reason, duration, detail);
                lock (_state)
                {
                    EnsureRetryScheduledLocked(registered, successKind, reason, holderId, frequencyHz, detail);
                }
            }).ConfigureAwait(false);
        return error is null;
    }

    // Caller holds _state. The path is known to be off: drop its outstanding failure and any retry still scheduled.
    // The latch itself is cleared only by a successful retry or UnkeyAllAsync.
    private void MarkUnkeySucceededLocked(string pathId)
    {
        _failedPaths.Remove(pathId);
        if (_retries.Remove(pathId, out var retry))
        {
            retry.Timer?.Dispose();
        }
    }

    // Caller holds _state. Starts a retry loop for the path unless one is already running.
    private void EnsureRetryScheduledLocked(
        RegisteredPath registered,
        TxAuditKind successKind,
        UnkeyReason reason,
        string? holderId,
        long? frequencyHz,
        string detail)
    {
        if (_retriesCancelled || _retries.ContainsKey(registered.Path.Id))
        {
            return;
        }

        if (_options.UnkeyRetryCount == 0)
        {
            // No retry budget: escalate right away, off the caller's thread.
            TrackSafetyAction(Task.Run(() => EscalateAsync(registered, reason, holderId, frequencyHz, attempts: 1, detail)));
            return;
        }

        var retry = new UnkeyRetry(registered, successKind, reason, holderId, frequencyHz);
        _retries.Add(registered.Path.Id, retry);
        ScheduleRetryAttemptLocked(retry);
    }

    // Caller holds _state. Delay before retry n (1-based): initial * 2^(n-1), capped at the maximum.
    private void ScheduleRetryAttemptLocked(UnkeyRetry retry)
    {
        var delay = _options.UnkeyRetryInitialDelay;
        for (var i = 0; i < retry.Attempt && delay < _options.UnkeyRetryMaxDelay; i++)
        {
            delay += delay;
        }

        if (delay > _options.UnkeyRetryMaxDelay)
        {
            delay = _options.UnkeyRetryMaxDelay;
        }

        retry.Timer = _time.CreateTimer(
            _ => TrackSafetyAction(RunRetryAttemptAsync(retry)),
            null,
            delay,
            Timeout.InfiniteTimeSpan);
    }

    private async Task RunRetryAttemptAsync(UnkeyRetry retry)
    {
        var registered = retry.Path;
        var pathId = registered.Path.Id;
        int attempt;
        lock (_state)
        {
            // Superseded: the path was unkeyed successfully meanwhile, or the guard was disposed.
            if (!_retries.TryGetValue(pathId, out var current) || !ReferenceEquals(current, retry))
            {
                return;
            }

            retry.Timer?.Dispose();
            retry.Timer = null;
            attempt = ++retry.Attempt;
            _unkeysInFlight++;
        }

        var total = _options.UnkeyRetryCount;
        var exhausted = false;
        var lastFailure = string.Empty;
        try
        {
            await CallControllerAsync(
                registered,
                registered.Controller.UnkeyAsync,
                CancellationToken.None,
                onSuccess: () =>
                {
                    lock (_state)
                    {
                        MarkUnkeySucceededLocked(pathId);
                        if (_failedPaths.Count == 0)
                        {
                            _unkeyFailed = false;
                        }
                    }

                    Audit(retry.SuccessKind, retry.HolderId, pathId, retry.FrequencyHz, TxRefusalReason.None, retry.Reason, detail: $"retry {attempt}");
                },
                onFailure: ex =>
                {
                    lastFailure = Describe(ex);
                    lock (_state)
                    {
                        _unkeyFailed = true;
                        _failedPaths.Add(pathId);
                    }

                    Audit(TxAuditKind.UnkeyFailed, retry.HolderId, pathId, retry.FrequencyHz, TxRefusalReason.None, retry.Reason, detail: $"retry {attempt}/{total}: {lastFailure}");
                    lock (_state)
                    {
                        if (_retries.TryGetValue(pathId, out var current) && ReferenceEquals(current, retry))
                        {
                            if (attempt < total && !_retriesCancelled)
                            {
                                ScheduleRetryAttemptLocked(retry);
                            }
                            else
                            {
                                _retries.Remove(pathId);
                                exhausted = attempt >= total;
                            }
                        }
                    }
                }).ConfigureAwait(false);
        }
        finally
        {
            ReleaseUnkeyInFlight();
        }

        if (exhausted)
        {
            await EscalateAsync(registered, retry.Reason, retry.HolderId, retry.FrequencyHz, attempt + 1, lastFailure)
                .ConfigureAwait(false);
        }
    }

    // Never throws. The latch stays set; only UnkeyAllAsync can clear it after an escalation.
    private async Task EscalateAsync(
        RegisteredPath registered,
        UnkeyReason reason,
        string? holderId,
        long? frequencyHz,
        int attempts,
        string detail)
    {
        var pathId = registered.Path.Id;
        var escalation = new TxEscalation(pathId, reason, attempts, detail, _time.GetUtcNow());
        lock (_state)
        {
            _lastEscalation = escalation;
        }

        if (Escalated is { } handlers)
        {
            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<TxEscalation>>())
            {
                try
                {
                    handler(this, escalation);
                }
                catch (Exception)
                {
                    // A faulty subscriber must not stop the other subscribers or the last resort below.
                }
            }
        }

        if (registered.Controller is not IPttLastResort lastResort)
        {
            return;
        }

        lock (_state)
        {
            _unkeysInFlight++;
        }

        try
        {
            await CallControllerAsync(
                registered,
                lastResort.ForceSafeStateAsync,
                CancellationToken.None,
                onSuccess: () => Audit(TxAuditKind.ForcedUnkey, holderId, pathId, frequencyHz, TxRefusalReason.None, reason, detail: "last resort"),
                onFailure: ex => Audit(TxAuditKind.UnkeyFailed, holderId, pathId, frequencyHz, TxRefusalReason.None, reason, detail: $"last resort failed: {Describe(ex)}"))
                .ConfigureAwait(false);
        }
        finally
        {
            ReleaseUnkeyInFlight();
        }
    }

    /// <summary>
    /// Run one controller call with the path's I/O slot and a deadline. Never throws: returns the failure
    /// (a <see cref="TimeoutException"/> when a deadline was missed), or <see langword="null"/> on success.
    /// <paramref name="onSuccess"/>/<paramref name="onFailure"/> run before the slot is released, so the next call
    /// on the same path observes their effects.
    /// </summary>
    private async Task<Exception?> CallControllerAsync(
        RegisteredPath registered,
        Func<CancellationToken, Task> call,
        CancellationToken cancellationToken,
        Action? onSuccess = null,
        Action<Exception>? onFailure = null)
    {
        var timeout = _options.ControllerCallTimeout;
        using (var waitDeadline = new CancellationTokenSource(timeout, _time))
        using (var waitToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, waitDeadline.Token))
        {
            try
            {
                // Cancelling the wait (rather than abandoning it) keeps the semaphore count correct.
                await registered.Io.WaitAsync(waitToken.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                Exception error = cancellationToken.IsCancellationRequested
                    ? ex
                    : new TimeoutException($"The previous call to the PTT controller of '{registered.Path.Id}' did not finish within {timeout}.");
                onFailure?.Invoke(error);
                return error;
            }
        }

        try
        {
            Exception? error = null;
            using (var callDeadline = new CancellationTokenSource(timeout, _time))
            using (var callToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, callDeadline.Token))
            {
                try
                {
                    // WaitAsync gives up on a controller that ignores the token.
                    await call(callToken.Token).WaitAsync(callToken.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (callDeadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    error = new TimeoutException($"The PTT controller of '{registered.Path.Id}' did not respond within {timeout}.");
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            }

            if (error is null)
            {
                onSuccess?.Invoke();
            }
            else
            {
                onFailure?.Invoke(error);
            }

            return error;
        }
        finally
        {
            registered.Io.Release();
        }
    }

    private void ReleaseUnkeyInFlight()
    {
        lock (_state)
        {
            _unkeysInFlight--;
        }
    }

    // Caller holds _state.
    private ITimer StartDeadManTimerLocked(ActiveTransmission active)
    {
        var generation = ++_deadManGeneration;
        var leaseId = active.Lease.Id;
        return _time.CreateTimer(
            _ => ScheduleSafetyAction(leaseId, generation, UnkeyReason.DeadMan),
            null,
            _options.DeadManTimeout,
            Timeout.InfiniteTimeSpan);
    }

    private static void DisposeTimers(ActiveTransmission active)
    {
        active.DeadManTimer?.Dispose();
        active.TimeoutTimer?.Dispose();
    }

    private void ScheduleSafetyAction(Guid leaseId, long? deadManGeneration, UnkeyReason reason) =>
        TrackSafetyAction(RunSafetyActionAsync(leaseId, deadManGeneration, reason));

    private void TrackSafetyAction(Task task)
    {
        lock (_pendingLock)
        {
            _pendingSafetyAction = _pendingSafetyAction.IsCompleted ? task : Task.WhenAll(_pendingSafetyAction, task);
        }
    }

    private async Task RunSafetyActionAsync(Guid leaseId, long? deadManGeneration, UnkeyReason reason)
    {
        PendingUnkey? detached;
        lock (_state)
        {
            // Ignore timers that belong to an ended lease or were superseded by a heartbeat.
            if (_active is not { } active || active.Lease.Id != leaseId)
            {
                return;
            }

            if (deadManGeneration is { } generation && generation != _deadManGeneration)
            {
                return;
            }

            detached = DetachActiveLocked(reason);
        }

        await UnkeyDetachedAsync(detached).ConfigureAwait(false);
    }

    // Never throws: a failing audit sink must not skip an unkey, abort the forced-unkey loop or fault a timer.
    private void Audit(
        TxAuditKind kind,
        string? holderId,
        string? txPathId,
        long? frequencyHz,
        TxRefusalReason refusal,
        UnkeyReason? unkeyReason = null,
        TimeSpan? duration = null,
        string? detail = null)
    {
        try
        {
            _audit.Record(new TxAuditEvent(_time.GetUtcNow(), kind, holderId, txPathId, frequencyHz, refusal, unkeyReason, duration, detail));
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _auditFailures);
        }
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";

    private sealed class RegisteredPath(TxPath path, IPttController controller)
    {
        public TxPath Path { get; } = path;

        public IPttController Controller { get; } = controller;

        // Serialises calls to this path's controller; each wait and each call has a deadline.
        public SemaphoreSlim Io { get; } = new(1, 1);
    }

    private readonly record struct PendingUnkey(ActiveTransmission Active, UnkeyReason Reason, TimeSpan Duration);

    private sealed class ActiveTransmission(TxLease lease, TxPermit permit, RegisteredPath path)
    {
        public TxLease Lease { get; } = lease;

        public TxPermit Permit { get; } = permit;

        public RegisteredPath Path { get; } = path;

        // Completed when the controller's key call has finished, for a repeated request by the same holder.
        public TaskCompletionSource<TxKeyResult> KeyCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ITimer? DeadManTimer { get; set; }

        public ITimer? TimeoutTimer { get; set; }
    }

    private sealed class UnkeyRetry(
        RegisteredPath path,
        TxAuditKind successKind,
        UnkeyReason reason,
        string? holderId,
        long? frequencyHz)
    {
        public RegisteredPath Path { get; } = path;

        public TxAuditKind SuccessKind { get; } = successKind;

        public UnkeyReason Reason { get; } = reason;

        public string? HolderId { get; } = holderId;

        public long? FrequencyHz { get; } = frequencyHz;

        // Number of retries started so far.
        public int Attempt { get; set; }

        public ITimer? Timer { get; set; }
    }
}
