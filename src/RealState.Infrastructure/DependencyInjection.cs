using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RealState.Application.Interfaces;
using RealState.Infrastructure.Persistence;
using RealState.Infrastructure.Services;

namespace RealState.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers persistence and infrastructure services. Identity, authentication cookies and the
    /// HTTP-bound <see cref="ICurrentUserService"/> are registered by the Web layer.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' was not found.");

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
                // Target SQL Server 2012 (level 110): avoids OPENJSON-based translation,
                // which does not exist before SQL Server 2016 and triggers "syntax near 'WITH'".
                // Also valid on Azure SQL Database (which supports levels 100–160).
                sql.UseCompatibilityLevel(110);
                // Azure SQL closes idle/throttled connections; retry transient failures so the
                // app (and the startup migration) survive brief drops instead of crashing.
                sql.EnableRetryOnFailure(
                    maxRetryCount: 6,
                    maxRetryDelay: TimeSpan.FromSeconds(10),
                    errorNumbersToAdd: null);
            }));

        // Expose the context through the Application-layer abstraction.
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();

        // Mobile push: notifications queue in memory and a background service sends them through FCM.
        services.AddSingleton<Services.Push.PushQueue>();
        services.AddSingleton<RealState.Application.Notifications.IPushQueue>(sp => sp.GetRequiredService<Services.Push.PushQueue>());
        services.AddSingleton<RealState.Application.Notifications.IPushSender, Services.Push.FcmPushSender>();
        services.AddHostedService<Services.Push.PushDispatcher>();

        // Assistant chat models: profiles in the «Assistant» section pick the provider + model (no code change to switch).
        // To add a provider (Claude, OpenAI …): implement IChatModelProvider and register it here next to Gemini.
        services.Configure<RealState.Application.Assistant.AssistantOptions>(configuration.GetSection(RealState.Application.Assistant.AssistantOptions.Section));
        services.AddHttpClient(Assistant.GeminiChatModelProvider.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(3));
        services.AddSingleton<RealState.Application.Assistant.IChatModelProvider, Assistant.GeminiChatModelProvider>();
        services.AddSingleton<RealState.Application.Assistant.ISpeechSynthesizer, Assistant.GeminiSpeechSynthesizer>();
        services.AddSingleton<RealState.Application.Assistant.IChatModelRouter, RealState.Application.Assistant.ChatModelRouter>();

        return services;
    }
}
