using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI.DevUI;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Briareus.DevUi.Host;

/// <summary>Runs the Microsoft DevUI companion process on a private, ephemeral loopback port.</summary>
internal static class Program
{
    private const string AddressSignal = "BRIAREUS_DEVUI_URL=";
    private const string ErrorSignal = "BRIAREUS_DEVUI_ERROR=";
    private const string SessionHeader = "X-Briareus-Session";

    /// <summary>Starts the local host after reading one launcher message and keeps it alive while stdin is open.</summary>
    internal static async Task<int> Main()
    {
        try
        {
            var settings = HostSettings.Read(await Console.In.ReadLineAsync());
            await using var application = Build(settings);
            await application.StartAsync();

            var boundAddress = application.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()?.Addresses.SingleOrDefault();
            if (!Uri.TryCreate(boundAddress, UriKind.Absolute, out var address) ||
                address.Host != IPAddress.Loopback.ToString())
            {
                throw new InvalidOperationException();
            }

            await Console.Out.WriteLineAsync(AddressSignal + new Uri(address, "/devui/"));
            await Console.Out.FlushAsync();

            var shutdown = application.WaitForShutdownAsync();
            var launcherDisconnected = Task.Run(Console.In.Read);
            if (await Task.WhenAny(shutdown, launcherDisconnected) == launcherDisconnected)
            {
                application.Lifetime.StopApplication();
            }

            await shutdown;
            return 0;
        }
        catch (InvalidDataException exception)
        {
            await Console.Out.WriteLineAsync(ErrorSignal + exception.Message);
        }
        catch (JsonException)
        {
            await Console.Out.WriteLineAsync(ErrorSignal + "The private DevUI configuration could not be read.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException)
        {
            await Console.Out.WriteLineAsync(ErrorSignal + "DevUI could not start its local service. Check the configuration and runtime.");
        }

        return 1;
    }

    /// <summary>Builds the SDK-provided front end and API with authorization on the entire HTTP surface.</summary>
    internal static WebApplication Build(HostSettings settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ContentRootPath = AppContext.BaseDirectory,
            Args = []
        });

        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0);
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 1024 * 1024;
            options.Limits.MaxConcurrentConnections = 32;
        });

        // DevUI's optional bearer prompt reads this process variable. All endpoints use the launcher header.
        Environment.SetEnvironmentVariable(DevUIOptions.AuthTokenEnvironmentVariable, null);
        builder.AddDevUI();
        builder.AddOpenAIResponses();
        builder.AddOpenAIConversations();
        AgentCatalog.Register(builder, settings);

        var application = builder.Build();
        var sessionToken = Encoding.ASCII.GetBytes(settings.SessionToken);
        application.Use((context, next) => AuthorizeAsync(context, next, sessionToken));
        application.MapOpenAIResponses();
        application.MapOpenAIConversations();
        application.MapDevUI();
        return application;
    }

    /// <summary>Rejects unauthenticated, cross-origin, or non-loopback HTTP traffic before SDK routing.</summary>
    private static async Task AuthorizeAsync(HttpContext context, RequestDelegate next, byte[] sessionToken)
    {
        var request = context.Request;
        if (!IPAddress.Loopback.Equals(context.Connection.RemoteIpAddress) ||
            request.Host.Host != IPAddress.Loopback.ToString() || request.Host.Port != context.Connection.LocalPort)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var origin = request.Headers.Origin;
        if ((origin.Count > 0 && (origin.Count != 1 || origin[0] != $"http://{request.Host}")) ||
            request.Headers["Sec-Fetch-Site"].Any(value => string.Equals(value, "cross-site", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!request.Headers.TryGetValue(SessionHeader, out var supplied) ||
            supplied.Count != 1 || supplied[0] is not { } token || token.Length != sessionToken.Length ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), sessionToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
        await next(context);
    }
}
