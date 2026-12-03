// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Text.Json;
using AiocK5Remote.Server.Configuration;

namespace AiocK5Remote.Server.Auth;

/// <summary>
/// Reads and writes the operator account in <c>&lt;data&gt;/users.json</c>
/// (<c>{ "username", "passwordHash", "securityStamp" }</c>). Writes are atomic (temporary file, then move) and mode 0600 on Unix.
/// </summary>
internal sealed class UserStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private (DateTime WriteTime, long Length, OperatorAccount? Account)? _cache;

    /// <summary>Create a store in the given data directory.</summary>
    /// <param name="data">The data directory.</param>
    public UserStore(DataDirectory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _path = data.UsersFile;
    }

    /// <summary>Gets the account file path.</summary>
    public string FilePath => _path;

    /// <summary>Load the account.</summary>
    /// <returns>The account, or <see langword="null"/> when none is configured.</returns>
    /// <exception cref="JsonException">The file is not a valid account file.</exception>
    public OperatorAccount? Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            var account = JsonSerializer.Deserialize(File.ReadAllBytes(_path), AuthJsonContext.Default.OperatorAccount);
            return account is { Username.Length: > 0, PasswordHash.Length: > 0 } ? account : null;
        }
    }

    /// <summary>
    /// Load the account, re-reading the file only when its write time or length changed (so a password changed by
    /// <c>set-password</c> in another process is seen). The returned instance must not be modified.
    /// </summary>
    /// <returns>The account, or <see langword="null"/> when none is configured.</returns>
    /// <exception cref="JsonException">The file is not a valid account file.</exception>
    public OperatorAccount? LoadCached()
    {
        lock (_gate)
        {
            var info = new FileInfo(_path);
            if (!info.Exists)
            {
                _cache = null;
                return null;
            }

            if (_cache is { } cached && cached.WriteTime == info.LastWriteTimeUtc && cached.Length == info.Length)
            {
                return cached.Account;
            }

            var account = Load();
            _cache = (info.LastWriteTimeUtc, info.Length, account);
            return account;
        }
    }

    /// <summary>Replace the stored account.</summary>
    /// <param name="account">The account to store.</param>
    public void Save(OperatorAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            DataDirectory.WriteFileAtomically(_path, JsonSerializer.SerializeToUtf8Bytes(account, AuthJsonContext.Default.OperatorAccount));
            _cache = null;
        }
    }
}
