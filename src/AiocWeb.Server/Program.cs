// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// aioc-web server: HTTPS on AiocWeb:Http:Port, single-operator login with persistent sessions, the radio display
// mirror, keypad, function buttons and PTT over /ws/control, receive and TX audio over /ws/audio, the AIOC settings API.
// TX needs AiocWeb:Tx:Enabled=true (default false) and Arm TX on the page.
using AiocWeb.Server;
using AiocWeb.Server.Auth;

if (args.Length > 0 && args[0] == SetPasswordCommand.Name)
{
    return SetPasswordCommand.Run(args[1..]);
}

var builder = WebApplication.CreateBuilder(args);
AiocWebHost.Configure(builder, args);
var app = builder.Build();
AiocWebHost.ConfigurePipeline(app);
await app.RunAsync().ConfigureAwait(false);
return 0;

/// <summary>
/// Entry point of the aioc-web server. Declared partial and public so integration
/// tests can host the application with <c>WebApplicationFactory&lt;Program&gt;</c>.
/// </summary>
public partial class Program;
