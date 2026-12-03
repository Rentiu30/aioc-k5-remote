// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Server.Radio;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Configuration;

/// <summary>
/// Settings of the aioc-k5-remote server, bound from the <c>AiocK5Remote</c> configuration section. Sources, last wins:
/// <c>appsettings.json</c>, <c>appsettings.{Environment}.json</c>, the JSON file named by <c>AIOCK5REMOTE_CONFIG</c>
/// (default <c>/etc/aioc-k5-remote/aioc-k5-remote.json</c> on Linux), environment variables <c>AIOCK5REMOTE_&lt;Key&gt;</c>
/// (for example <c>AIOCK5REMOTE_Radio__Transport=simulator</c>), then the command line.
/// </summary>
internal sealed class AiocK5RemoteOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "AiocK5Remote";

    /// <summary>
    /// Gets or sets the data directory (TLS certificate, data-protection keys, users.json, audit log). Empty for the
    /// OS default: <c>/var/lib/aioc-k5-remote</c> on Linux, otherwise <c>%LOCALAPPDATA%\aioc-k5-remote</c>. A relative path is
    /// resolved against the content root.
    /// </summary>
    public string? DataDirectory { get; set; }

    /// <summary>Gets or sets the HTTPS listener settings.</summary>
    public HttpSettings Http { get; set; } = new();

    /// <summary>Gets or sets the TLS certificate settings.</summary>
    public TlsSettings Tls { get; set; } = new();

    /// <summary>Gets or sets the login settings.</summary>
    public AuthSettings Auth { get; set; } = new();

    /// <summary>Gets or sets the radio connection settings.</summary>
    public RadioSettings Radio { get; set; } = new();

    /// <summary>Gets or sets the receive audio settings.</summary>
    public AudioSettings Audio { get; set; } = new();

    /// <summary>Gets or sets the transmit settings (the first of the two TX enable stages).</summary>
    public TxSettings Tx { get; set; } = new();

    /// <summary>Gets or sets the AIOC settings-page (USB HID) settings.</summary>
    public AiocSettingsOptions Aioc { get; set; } = new();
}

/// <summary>HTTPS listener settings.</summary>
internal sealed class HttpSettings
{
    /// <summary>Gets or sets the HTTPS port on every interface. Default: 8443.</summary>
    public int Port { get; set; } = 8443;

    /// <summary>
    /// Gets or sets extra browser origins (for example <c>https://radio.example.org:8443</c>) accepted for login and
    /// WebSocket requests, besides the request's own origin.
    /// </summary>
    public IList<string> AllowedOrigins { get; set; } = [];
}

/// <summary>TLS certificate settings. Without a certificate path a self-signed certificate is generated.</summary>
internal sealed class TlsSettings
{
    /// <summary>Gets or sets a PFX/PKCS#12 file (.pfx, .p12) or a PEM certificate file.</summary>
    public string? CertificatePath { get; set; }

    /// <summary>Gets or sets the PEM private key file for a PEM certificate.</summary>
    public string? KeyPath { get; set; }

    /// <summary>Gets or sets the name of the environment variable that holds the PFX or key password.</summary>
    public string? CertificatePasswordEnvironmentVariable { get; set; }
}

/// <summary>Single-operator login settings.</summary>
internal sealed class AuthSettings
{
    /// <summary>Gets or sets the operator user name. Default: <c>operator</c>.</summary>
    public string Username { get; set; } = "operator";

    /// <summary>
    /// Gets or sets a password that seeds the operator account when none exists yet. Remove it after the first start.
    /// There is no default password.
    /// </summary>
    public string? InitialPassword { get; set; }

    /// <summary>
    /// Gets or sets the session idle limit: a session (and its persistent cookie) ends when the operator was not seen for
    /// this long. Sessions survive server restarts and otherwise end only on logout or a password change. Default: 30 days.
    /// </summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Gets or sets the login attempts allowed per minute and remote address. Default: 5.</summary>
    public int LoginAttemptsPerMinute { get; set; } = 5;
}

/// <summary>Radio connection settings.</summary>
internal sealed class RadioSettings
{
    /// <summary>Gets or sets how the radio is reached. Default: <see cref="RadioTransport.Serial"/>.</summary>
    public RadioTransport Transport { get; set; } = RadioTransport.Serial;

    /// <summary>Gets or sets the serial device of the AIOC. Default: <c>/dev/ttyACM0</c>.</summary>
    public string SerialDevice { get; set; } = "/dev/ttyACM0";

    /// <summary>
    /// Gets or sets the radio profile (the AIOC cannot detect which radio is attached). Default and only accepted value:
    /// <c>quansheng.uvk5-dock</c>.
    /// </summary>
    public string Profile { get; set; } = "quansheng.uvk5-dock";
}

/// <summary>How the radio is reached.</summary>
internal enum RadioTransport
{
    /// <summary>The AIOC virtual serial port.</summary>
    Serial,

    /// <summary>The built-in firmware simulator (no RF path), for development and tests.</summary>
    Simulator,

    /// <summary>No radio.</summary>
    None,
}

/// <summary>Receive audio settings.</summary>
internal sealed class AudioSettings
{
    /// <summary>Gets or sets the capture source. Default: <see cref="AudioBackend.Alsa"/>.</summary>
    public AudioBackend Backend { get; set; } = AudioBackend.Alsa;

    /// <summary>Gets or sets the ALSA capture device. Default: <c>plughw:CARD=AllInOneCable,DEV=0</c>.</summary>
    public string CaptureDevice { get; set; } = "plughw:CARD=AllInOneCable,DEV=0";

    /// <summary>
    /// Gets or sets the ALSA playback device for TX audio. Default: <c>plughw:CARD=AllInOneCable,DEV=0</c>. It is opened
    /// only while a transmission is keyed and only with <see cref="AudioBackend.Alsa"/>.
    /// </summary>
    public string PlaybackDevice { get; set; } = "plughw:CARD=AllInOneCable,DEV=0";
}

/// <summary>The receive audio source.</summary>
internal enum AudioBackend
{
    /// <summary>The AIOC sound card through libasound2.</summary>
    Alsa,

    /// <summary>Generated silence.</summary>
    Silence,

    /// <summary>A generated 1 kHz test tone.</summary>
    Tone,
}

/// <summary>Transmit settings.</summary>
internal sealed class TxSettings
{
    /// <summary>
    /// Gets or sets a value indicating whether transmitting is allowed at all. Default: <see langword="false"/>. Even when
    /// <see langword="true"/>, PTT needs the second stage: "Arm TX" on the operator's page.
    /// </summary>
    public bool Enabled { get; set; }
}

/// <summary>AIOC settings-page settings.</summary>
internal sealed class AiocSettingsOptions
{
    /// <summary>
    /// Gets or sets the AIOC HID interface: <c>auto</c> (scan <c>/dev/hidraw*</c> for USB 1209:7388, Linux only),
    /// <c>simulator</c>, <c>none</c>, or a device path such as <c>/dev/hidraw0</c>. Default: <c>auto</c>.
    /// </summary>
    public string Hid { get; set; } = "auto";

    /// <summary>
    /// Gets or sets how often the AIOC is read back in the background to raise the console alert for a state that keys
    /// the radio outside the TX guard (a PTT source the radio profile refuses, or an active PTT output the profile does
    /// not key through). <c>00:00:00</c> checks only when the AIOC settings page reads or writes. Default: 5 s.
    /// </summary>
    public TimeSpan AlertCheckInterval { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Validates <see cref="AiocK5RemoteOptions"/> at start-up.</summary>
internal sealed class AiocK5RemoteOptionsValidator : IValidateOptions<AiocK5RemoteOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, AiocK5RemoteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (options.Http.Port is < 1 or > 65535)
        {
            errors.Add("AiocK5Remote:Http:Port must be between 1 and 65535.");
        }

        foreach (var origin in options.Http.AllowedOrigins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || uri.PathAndQuery != "/")
            {
                errors.Add($"AiocK5Remote:Http:AllowedOrigins entry '{origin}' is not an origin such as https://host:8443.");
            }
        }

        if (!string.IsNullOrWhiteSpace(options.Tls.KeyPath) && string.IsNullOrWhiteSpace(options.Tls.CertificatePath))
        {
            errors.Add("AiocK5Remote:Tls:KeyPath needs AiocK5Remote:Tls:CertificatePath.");
        }

        if (string.IsNullOrWhiteSpace(options.Auth.Username))
        {
            errors.Add("AiocK5Remote:Auth:Username must not be empty.");
        }

        if (options.Auth.SessionLifetime <= TimeSpan.Zero)
        {
            errors.Add("AiocK5Remote:Auth:SessionLifetime must be positive.");
        }

        if (options.Auth.LoginAttemptsPerMinute < 1)
        {
            errors.Add("AiocK5Remote:Auth:LoginAttemptsPerMinute must be at least 1.");
        }

        // The binder accepts numeric strings for enums, so undefined values are rejected here.
        if (!Enum.IsDefined(options.Radio.Transport))
        {
            errors.Add($"AiocK5Remote:Radio:Transport '{options.Radio.Transport}' is not serial, simulator or none.");
        }
        else if (options.Radio.Transport == RadioTransport.Serial && string.IsNullOrWhiteSpace(options.Radio.SerialDevice))
        {
            errors.Add("AiocK5Remote:Radio:SerialDevice must not be empty.");
        }

        if (!string.Equals(options.Radio.Profile, RadioProfiles.QuanshengUvk5DockId, StringComparison.Ordinal))
        {
            errors.Add($"AiocK5Remote:Radio:Profile '{options.Radio.Profile}' is not supported; the only profile is {RadioProfiles.QuanshengUvk5DockId}.");
        }

        if (string.IsNullOrWhiteSpace(options.Aioc.Hid))
        {
            errors.Add("AiocK5Remote:Aioc:Hid must be auto, simulator, none or a hidraw device path.");
        }

        if (options.Aioc.AlertCheckInterval < TimeSpan.Zero)
        {
            errors.Add("AiocK5Remote:Aioc:AlertCheckInterval must not be negative.");
        }

        if (!Enum.IsDefined(options.Audio.Backend))
        {
            errors.Add($"AiocK5Remote:Audio:Backend '{options.Audio.Backend}' is not alsa, silence or tone.");
        }
        else if (options.Audio.Backend == AudioBackend.Alsa && string.IsNullOrWhiteSpace(options.Audio.CaptureDevice))
        {
            errors.Add("AiocK5Remote:Audio:CaptureDevice must not be empty.");
        }

        if (options.Audio.Backend == AudioBackend.Alsa && string.IsNullOrWhiteSpace(options.Audio.PlaybackDevice))
        {
            errors.Add("AiocK5Remote:Audio:PlaybackDevice must not be empty.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
