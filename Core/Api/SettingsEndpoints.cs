using System.Net.NetworkInformation;
using System.Net.Sockets;
using OpenStreamMS.Core.Helpers;
using OpenStreamMS.Services;
using OpenStreamMS.Services.Localization;

namespace OpenStreamMS.Core.Api;

/// <summary>Ajustes globales que se cambian desde el panel.</summary>
/// <param name="LogLevel">Nivel mínimo de log: Info, Warning, Error u Off.</param>
/// <param name="WhatsNewDismissed">Versión de las novedades que no se vuelve a abrir sola; vacío = ninguna.</param>
/// <param name="PanelAccess">Desde dónde se abre el panel: local (solo este PC), lan (y las redes locales) o any (cualquier red).</param>
public record SettingsResponse(string LogLevel, string WhatsNewDismissed = "", string PanelAccess = PanelNetworkAccess.Default);

public record SetLogLevelRequest(string LogLevel);

/// <param name="Access">local (solo este PC), lan (este PC y las redes locales) o any (cualquier red).</param>
public record SetPanelAccessRequest(string Access);

/// <param name="Access">Modo actual: local, lan o any.</param>
/// <param name="Port">Puerto del panel.</param>
/// <param name="PublicNetworks">Redes con salida a internet que Windows trata como públicas: con "lan" no se abre el puerto en ellas.</param>
/// <param name="CallerKeeps">Modos en los que quien pregunta seguiría pudiendo abrir el panel.</param>
/// <param name="FirewallOk">false si al cambiarlo no se pudo poner la regla del firewall.</param>
public record PanelAccessResponse(string Access, int Port, List<string> PublicNetworks, List<string> CallerKeeps, bool FirewallOk = true);

/// <param name="Theme">Tema del panel (system, windows, dark, light, nord…), para el HUD.</param>
public record SetPanelThemeRequest(string Theme);

/// <param name="Version">Versión de las novedades que no se vuelve a abrir sola (p. ej. "2.0").</param>
public record DismissWhatsNewRequest(string Version);

/// <param name="Accent">Color de acento de Windows ("#rrggbb"), o null si no se puede leer.</param>
/// <param name="LightTheme">true si las apps de Windows usan el modo claro; null si no se sabe.</param>
public record WindowsAppearanceResponse(string? Accent, bool? LightTheme);

/// <param name="HostName">Nombre del PC en la red.</param>
/// <param name="Addresses">IPv4 de la red local, primero las de adaptadores con puerta de enlace.</param>
public record NetworkInfoResponse(string HostName, List<string> Addresses);

/// <summary>Ajustes globales del servicio y datos del equipo para conectar clientes.</summary>
public static class SettingsEndpoints
{
    private static SettingsResponse Settings(ServiceConfig cfg) =>
        new(cfg.LogThreshold.ToString(), cfg.WhatsNewDismissed, PanelNetworkAccess.Normalize(cfg.PanelAccess));

    private static PanelAccessResponse PanelAccess(ServiceConfig cfg, HttpContext ctx, bool firewallOk = true) =>
        new(PanelNetworkAccess.Normalize(cfg.PanelAccess), cfg.ApiPort, PanelNetworkAccess.PublicNetworks(),
            PanelNetworkAccess.ModesAllowing(ctx.Connection.RemoteIpAddress), firewallOk);

    /// <summary>Temas de theme.js (THEMES).</summary>
    public static readonly string[] PanelThemes =
        ["system", "windows", "dark", "light", "nord", "dracula", "solarized", "oled", "contrast", "synthwave", "retro", "matrix"];

    public static IEndpointRouteBuilder MapSettingsApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/settings").WithTags("Settings");

        group.MapPut("/theme", (SetPanelThemeRequest req, ServiceConfig cfg) =>
             {
                 var theme = req.Theme?.Trim().ToLowerInvariant() ?? "";
                 if (!PanelThemes.Contains(theme)) return Results.BadRequest();
                 if (cfg.PanelTheme != theme)
                 {
                     cfg.PanelTheme = theme;
                     cfg.Save();
                 }
                 return Results.NoContent();
             })
             .WithSummary("Tema elegido en el panel; lo usa el HUD de las sesiones.");

        group.MapGet("/", (ServiceConfig cfg) => TypedResults.Ok(Settings(cfg)))
             .WithSummary("Ajustes globales.");

        group.MapPut("/whatsnew", (DismissWhatsNewRequest req, ServiceConfig cfg) =>
             {
                 var version = req.Version?.Trim() ?? "";
                 if (version.Length is 0 or > 20) return Results.BadRequest();
                 if (cfg.WhatsNewDismissed != version)
                 {
                     cfg.WhatsNewDismissed = version;
                     cfg.Save();
                 }
                 return Results.Ok(Settings(cfg));
             })
             .WithSummary("No volver a abrir solas las novedades de esta versión del panel, en ningún navegador.");

        group.MapPut("/logging", (SetLogLevelRequest req, ServiceConfig cfg) =>
             {
                 if (Logger.ParseThreshold(req.LogLevel) is not { } level)
                     return Results.BadRequest(RequestCulture.T("settings.invalidLogLevel"));

                 // Se avisa antes de cambiarlo: con "Off" o "Error" ya no quedaría constancia.
                 Logger.Warning($"[Settings] Nivel de log: {cfg.LogThreshold} → {level}.");
                 cfg.LogLevel = level.ToString();
                 cfg.Save();
                 Logger.SetThreshold(level);
                 return Results.Ok(Settings(cfg));
             })
             .WithSummary("Cambia el nivel de log global (servicio, bandeja, puestos y, al relanzarse, Sunshine).");

        group.MapGet("/panel-access", (HttpContext ctx, ServiceConfig cfg) => TypedResults.Ok(PanelAccess(cfg, ctx)))
             .WithSummary("Desde dónde se abre el panel, las redes públicas en las que no se abriría y qué modos dejan entrar a quien pregunta.");

        group.MapPut("/panel-access", (SetPanelAccessRequest req, HttpContext ctx, ServiceConfig cfg, PanelListenAddress listen) =>
             {
                 if (PanelNetworkAccess.Parse(req.Access) is not { } mode)
                     return Results.BadRequest(RequestCulture.T("settings.invalidPanelAccess"));

                 var previous = PanelNetworkAccess.Normalize(cfg.PanelAccess);
                 bool firewallOk = true;
                 if (previous != mode)
                 {
                     Logger.Warning($"[Settings] Acceso al panel: {previous} → {mode}.");
                     cfg.PanelAccess = mode;
                     cfg.Save();
                     firewallOk = PanelNetworkAccess.ApplyFirewallRule(mode, cfg.ApiPort);
                     if (!firewallOk)
                         Logger.Error($"[Settings] No se pudo poner la regla del firewall \"{PanelNetworkAccess.FirewallRuleName}\".");
                     // La dirección de escucha cambia cuando ya ha salido la respuesta: Kestrel cierra
                     // las conexiones del punto de escucha que deja, también esta.
                     var url = PanelNetworkAccess.ListenUrl(mode, cfg.ApiPort);
                     ctx.Response.OnCompleted(() =>
                     {
                         _ = Task.Delay(500).ContinueWith(_ => listen.Set(url));
                         return Task.CompletedTask;
                     });
                 }
                 return Results.Ok(PanelAccess(cfg, ctx, firewallOk));
             })
             .WithSummary("Cambia desde dónde se abre el panel: solo este PC, también las redes locales o cualquier red. Se aplica al momento.");

        group.MapGet("/windows-appearance", () =>
             {
                 var (accent, light) = WindowsAppearance.Read();
                 return TypedResults.Ok(new WindowsAppearanceResponse(accent, light));
             })
             .WithSummary("Color de acento y modo claro/oscuro de Windows del usuario de la consola (tema \"Windows\" del panel).");

        app.MapGet("/api/system/network", () => TypedResults.Ok(GetNetworkInfo()))
           .WithTags("Settings")
           .WithSummary("Nombre e IPs de este PC en la red local, para conectar Moonlight o una TV.");

        return app;
    }

    private static NetworkInfoResponse GetNetworkInfo()
    {
        var found = new List<(string Ip, bool Gateway)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                var props = nic.GetIPProperties();
                bool gateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.")) continue;   // APIPA: sin DHCP, nadie llega por ahí
                    found.Add((ip, gateway));
                }
            }
        }
        catch { /* sin IPs: el panel solo enseña el nombre */ }

        var addresses = found.OrderByDescending(f => f.Gateway).Select(f => f.Ip).Distinct().ToList();
        return new NetworkInfoResponse(Environment.MachineName, addresses);
    }
}
