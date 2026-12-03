// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// Reads and writes the AIOC settings registers through a <see cref="IHidrawDevice"/>. Calls are serialised; every
/// async call has a deadline (the blocking ioctl runs on a pool thread and is abandoned when the deadline passes).
/// </summary>
public sealed class AiocHidClient : IDisposable
{
    /// <summary>Default deadline of one call (all registers for <see cref="ReadAllAsync"/>).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    private readonly IHidrawDevice _device;
    private readonly Lock _io = new();
    private readonly TimeSpan _timeout;

    /// <summary>Create a client.</summary>
    /// <param name="device">The open device; disposed with the client.</param>
    /// <param name="timeout">Deadline of one call; <see langword="null"/> for <see cref="DefaultTimeout"/>.</param>
    public AiocHidClient(IHidrawDevice device, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _timeout = timeout ?? DefaultTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeout, TimeSpan.Zero, nameof(timeout));
    }

    /// <summary>Gets the device path.</summary>
    public string Path => _device.Path;

    /// <summary>Read one register: a set-feature that latches the address, then a get-feature.</summary>
    /// <param name="register">The register.</param>
    /// <returns>Its value.</returns>
    /// <exception cref="IOException">The device failed.</exception>
    /// <exception cref="InvalidDataException">The response was malformed or for another address.</exception>
    public uint Read(AiocRegister register)
    {
        lock (_io)
        {
            return ReadLocked(register);
        }
    }

    /// <summary>Write one register (write strobe).</summary>
    /// <param name="register">A writable register.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="ArgumentException">The register is read-only.</exception>
    /// <exception cref="IOException">The device failed.</exception>
    public void Write(AiocRegister register, uint value)
    {
        var report = AiocFeatureReport.EncodeWrite(register, value);
        lock (_io)
        {
            _device.SetFeature(report);
        }
    }

    /// <summary>Send <see cref="AiocCommand.Defaults"/> or <see cref="AiocCommand.Store"/>.</summary>
    /// <param name="command">One of the two commands.</param>
    /// <exception cref="ArgumentException">Any other command (aioc-k5-remote never reboots or recalls).</exception>
    /// <exception cref="IOException">The device failed.</exception>
    public void Command(AiocCommand command)
    {
        if (command is not (AiocCommand.Defaults or AiocCommand.Store))
        {
            throw new ArgumentException("Only Defaults and Store are sent.", nameof(command));
        }

        var report = AiocFeatureReport.EncodeCommand(command);
        lock (_io)
        {
            _device.SetFeature(report);
        }
    }

    /// <summary>Read every known register.</summary>
    /// <returns>The decoded settings.</returns>
    /// <exception cref="IOException">The device failed.</exception>
    /// <exception cref="InvalidDataException">A response was malformed.</exception>
    public AiocSettings ReadAll()
    {
        var registers = new Dictionary<AiocRegister, uint>();
        lock (_io)
        {
            foreach (var register in AiocRegisters.All)
            {
                registers[register] = ReadLocked(register);
            }
        }

        return new AiocSettings(registers);
    }

    /// <summary>Tell whether the device answers with the AIOC magic (register interface, firmware 1.3 or later).</summary>
    /// <returns><see langword="true"/> if MAGIC reads <c>"AIOC"</c>.</returns>
    /// <exception cref="IOException">The device failed.</exception>
    public bool HasValidMagic()
    {
        try
        {
            return Read(AiocRegister.Magic) == AiocRegisters.MagicValue;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary><see cref="ReadAll"/> with the deadline.</summary>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>The decoded settings.</returns>
    /// <exception cref="TimeoutException">The deadline passed.</exception>
    public Task<AiocSettings> ReadAllAsync(CancellationToken cancellationToken) => RunAsync(ReadAll, cancellationToken);

    /// <summary>Write registers in order, with the deadline covering all of them.</summary>
    /// <param name="writes">The writes.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>A task that completes when every write was sent.</returns>
    /// <exception cref="TimeoutException">The deadline passed.</exception>
    public Task WriteAsync(IReadOnlyList<(AiocRegister Register, uint Value)> writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writes);
        return RunAsync(
            () =>
            {
                foreach (var (register, value) in writes)
                {
                    Write(register, value);
                }

                return true;
            },
            cancellationToken);
    }

    /// <summary><see cref="Command"/> with the deadline.</summary>
    /// <param name="command">Defaults or Store.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>A task that completes when the command was sent.</returns>
    /// <exception cref="TimeoutException">The deadline passed.</exception>
    public Task CommandAsync(AiocCommand command, CancellationToken cancellationToken) =>
        RunAsync(
            () =>
            {
                Command(command);
                return true;
            },
            cancellationToken);

    /// <summary>Close the device.</summary>
    public void Dispose() => _device.Dispose();

    private uint ReadLocked(AiocRegister register)
    {
        _device.SetFeature(AiocFeatureReport.EncodeReadRequest(register));
        var buffer = AiocFeatureReport.CreateGetBuffer();
        int length = _device.GetFeature(buffer);
        return AiocFeatureReport.DecodeGet(buffer.AsSpan(0, Math.Min(length, buffer.Length)), register);
    }

    private async Task<T> RunAsync<T>(Func<T> call, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(call, CancellationToken.None).WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"The AIOC at {Path} did not answer within {_timeout}.", ex);
        }
    }
}
