using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using ZSets.Core.Watching;

namespace ZSets.Service;

/// <summary>Builds and runs the service host. <c>zsets service run</c> calls it; the SCM starts that command line.</summary>
public static class ServiceHost
{
    /// <summary>
    /// Runs until the SCM stops the service. Started from a console (for debugging, elevated), it runs until Ctrl+C.
    /// </summary>
    /// <returns>Exit code.</returns>
    public static int Run()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = ServicePaths.ServiceName,
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = true,
        });
        builder.Services.AddWindowsService(options => options.ServiceName = ServicePaths.ServiceName);
        if (!WindowsServiceHelpers.IsWindowsService())
        {
            // Debug run from an elevated console: show the log there too (the service writes to the event log).
            builder.Logging.AddSimpleConsole();
        }

        builder.Services.AddSingleton<WatchService>();
        builder.Services.AddSingleton<IServiceApi>(sp => sp.GetRequiredService<WatchService>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WatchService>());
        builder.Services.AddHostedService<PipeServer>();

        using var host = builder.Build();
        host.Run();
        return 0;
    }
}
