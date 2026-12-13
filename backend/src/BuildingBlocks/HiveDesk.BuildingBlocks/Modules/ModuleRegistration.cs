using System.Reflection;
using FluentValidation;
using HiveDesk.BuildingBlocks.Auth;
using HiveDesk.BuildingBlocks.Events;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.BuildingBlocks.Modules;

/// <summary>
/// A vertical slice of the system with its own schema, handlers and endpoints.
/// The host knows modules only through this interface.
/// </summary>
public interface IModule
{
    string Name { get; }
    void Register(IServiceCollection services, IConfiguration configuration);
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

/// <summary>Lets the host find every module DbContext, e.g. to run migrations.</summary>
public sealed record ModuleDbContextRegistration(Type ContextType);

public static class ModuleServiceCollectionExtensions
{
    public const string ConnectionStringName = "Database";

    /// <summary>Shared infrastructure: dispatcher, pipeline behaviours, event publisher.</summary>
    public static IServiceCollection AddBuildingBlocks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<IIntegrationEventPublisher, IntegrationEventPublisher>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddSingleton(TimeProvider.System);
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.Section));
        return services;
    }

    /// <summary>
    /// Registers every command, query and integration event handler and every
    /// validator in a module assembly, including internal types.
    /// </summary>
    public static IServiceCollection AddHandlersFrom(this IServiceCollection services, Assembly assembly)
    {
        var openInterfaces = new[] { typeof(IRequestHandler<,>), typeof(IIntegrationEventHandler<>) };
        var registrations =
            from type in assembly.GetTypes()
            where type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
            from contract in type.GetInterfaces()
            where contract.IsGenericType && openInterfaces.Contains(contract.GetGenericTypeDefinition())
            select (contract, type);

        foreach (var (contract, type) in registrations)
        {
            services.AddScoped(contract, type);
        }

        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        return services;
    }

    /// <summary>
    /// A module's DbContext on the shared database, confined to its own schema
    /// (including its own migrations history table), plus its outbox processor.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services, IConfiguration configuration, string schema)
        where TContext : ModuleDbContext
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddDbContext<TContext>(options => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, schema))
            .UseSnakeCaseNamingConvention());
        services.AddSingleton(new ModuleDbContextRegistration(typeof(TContext)));
        services.AddHostedService<OutboxProcessor<TContext>>();
        return services;
    }
}
