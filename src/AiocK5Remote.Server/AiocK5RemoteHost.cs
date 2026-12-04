// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Threading.RateLimiting;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Server.Aioc;
using AiocK5Remote.Server.Audio;
using AiocK5Remote.Server.Auth;
using AiocK5Remote.Server.Configuration;
using AiocK5Remote.Server.Memory;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Realtime;
using AiocK5Remote.Server.Safety;
using AiocK5Remote.Server.Security;
using AiocK5Remote.Server.Tls;
using AiocK5Remote.Server.Tx;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server;

/// <summary>Composes the web host: configuration sources, services, Kestrel and the request pipeline.</summary>
internal static class AiocK5RemoteHost
{
    /// <summary>Register the configuration sources, services and the HTTPS listener.</summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="args">Command-line arguments.</param>
    public static void Configure(WebApplicationBuilder builder, string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AiocK5RemoteConfiguration.AddAiocK5RemoteSources(builder.Configuration, args);
        AddServices(builder.Services);

        // Runs only when Kestrel is the server, so the test server never generates a certificate.
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            var services = kestrel.ApplicationServices;
            var port = services.GetRequiredService<IOptions<AiocK5RemoteOptions>>().Value.Http.Port;
            var certificates = services.GetRequiredService<CertificateProvider>();
            kestrel.AddServerHeader = false;
            kestrel.ListenAnyIP(port, listen => listen.UseHttps(certificates.GetCertificate()));
        });
    }

    /// <summary>Register the aioc-k5-remote services.</summary>
    /// <param name="services">The service collection.</param>
    public static void AddServices(IServiceCollection services)
    {
        services.AddOptions<AiocK5RemoteOptions>().BindConfiguration(AiocK5RemoteOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiocK5RemoteOptions>, AiocK5RemoteOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new SimulatedRadioOptions { InteractiveMainScreen = true });
        services.TryAddSingleton(new QuanshengMirrorOptions());
        services.AddSingleton(sp => DataDirectory.Resolve(
            sp.GetRequiredService<IOptions<AiocK5RemoteOptions>>().Value.DataDirectory,
            sp.GetRequiredService<IHostEnvironment>().ContentRootPath).EnsureCreated());
        services.AddSingleton<CertificateProvider>();

        // Auth.
        services.AddSingleton<UserStore>();
        services.AddSingleton<IPasswordHasher<OperatorAccount>, PasswordHasher<OperatorAccount>>();
        services.AddSingleton<OriginPolicy>();
        services.AddSingleton<SessionRegistry>();
        services.AddHostedService<InitialPasswordSeeder>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(cookie =>
        {
            cookie.Cookie.Name = AuthEndpoints.CookieName;
            cookie.Cookie.Path = "/";
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Strict;
            cookie.SlidingExpiration = true;
            cookie.Events.OnValidatePrincipal = SessionRegistry.ValidateAsync;
            cookie.Events.OnRedirectToLogin = context => Challenge(context, StatusCodes.Status401Unauthorized);
            cookie.Events.OnRedirectToAccessDenied = context => Challenge(context, StatusCodes.Status403Forbidden);
        });
        // The cookie is persistent and slides with the session idle limit; its clock is the DI clock (tests use fake time).
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<AiocK5RemoteOptions>, TimeProvider>((cookie, options, time) =>
            {
                cookie.ExpireTimeSpan = options.Value.Auth.SessionLifetime;
                cookie.TimeProvider = time;
            });
        services.AddDataProtection().SetApplicationName("aioc-k5-remote");
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp => new ConfigureOptions<KeyManagementOptions>(keys =>
            keys.XmlRepository = new FileSystemXmlRepository(
                new DirectoryInfo(sp.GetRequiredService<DataDirectory>().KeysDirectory), sp.GetRequiredService<ILoggerFactory>())));
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(AuthEndpoints.LoginRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<AiocK5RemoteOptions>>().Value.Auth.LoginAttemptsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                }));
        });

        // TX safety: the guard allows TX only with AiocK5Remote:Tx:Enabled; the coordinator adds the per-page arm stage.
        // No IAudioPlaybackEndpoint is ever registered: TxAudioSink creates one per keyed transmission.
        services.AddSingleton<FileTxAuditSink>();
        // A non-disposable forwarder: the container must dispose the file sink only through its own registration,
        // which the guard depends on, so the sink closes after the guard's last unkey (see TxAuditSinkForwarder).
        services.AddSingleton<ITxAuditSink>(sp => new TxAuditSinkForwarder(sp.GetRequiredService<FileTxAuditSink>()));
        services.AddSingleton(sp => TxGuardFactory.Create(
            sp.GetRequiredService<IOptions<AiocK5RemoteOptions>>().Value,
            sp.GetRequiredService<FileTxAuditSink>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TxGuard)),
            sp.GetService<TxGuardTuning>()));
        services.AddSingleton<RadioMemoryChannels>();
        services.AddSingleton<TxFrequencyResolver>();
        services.AddSingleton<TxCoordinator>();
        services.AddHealthChecks().AddCheck<TxGuardHealthCheck>("tx-guard");

        // Radio and audio.
        services.AddSingleton<RadioHost>();
        services.AddHostedService(sp => sp.GetRequiredService<RadioHost>());
        services.AddSingleton<ICaptureEndpointFactory, CaptureEndpointFactory>();
        services.AddSingleton<AudioHub>();
        services.TryAddSingleton<IPlaybackEndpointFactory, PlaybackEndpointFactory>();
        services.AddSingleton<TxAudioSink>();

        // AIOC settings page (USB HID, optional).
        services.AddSingleton<AiocHidService>();
        services.AddSingleton<AiocAlertMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<AiocAlertMonitor>());

        // Radio memory (EEPROM backups, settings, channels) and the scan activity log.
        services.AddSingleton<EepromBackupStore>();
        services.AddSingleton<RadioMemoryService>();
        services.AddHostedService<MemoryRestoreService>();
        services.AddSingleton<ScanActivityLog>();
    }

    /// <summary>Build the request pipeline and map the endpoints.</summary>
    /// <param name="app">The application.</param>
    public static void ConfigurePipeline(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseAuthentication();
        app.UseMiddleware<AuthGateMiddleware>();
        app.UseRateLimiter();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = WebSocketEndpoints.KeepAliveInterval });
        app.UseRewriter(new RewriteOptions().AddRewrite("^login$", "login.html", skipRemainingRules: true));
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapHealthChecks("/healthz");
        app.MapGet("/favicon.ico", () => Results.NoContent());
        app.MapAuthEndpoints();
        app.MapRealtimeEndpoints();
        app.MapAiocSettingsEndpoints();
        app.MapTxAuditLogEndpoints();
        app.MapMemoryEndpoints();
    }

    private static Task Challenge(RedirectContext<CookieAuthenticationOptions> context, int htmlFallbackStatus)
    {
        if (AuthGateMiddleware.IsHtmlRequest(context.Request) && htmlFallbackStatus == StatusCodes.Status401Unauthorized)
        {
            context.Response.Redirect("/login");
        }
        else
        {
            context.Response.StatusCode = htmlFallbackStatus;
        }

        return Task.CompletedTask;
    }
}
