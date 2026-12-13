using System.Security.Claims;
using System.Text.Json.Serialization;
using HiveDesk.Api;
using HiveDesk.BuildingBlocks.Auth;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.Modules.Billing;
using HiveDesk.Modules.Bookings;
using HiveDesk.Modules.Spaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// The host composes modules; it contains no business logic of its own.
IModule[] modules = [new SpacesModule(), new BookingsModule(), new BillingModule()];

builder.Services.AddBuildingBlocks(builder.Configuration);
foreach (var module in modules)
{
    module.Register(builder.Services, builder.Configuration);
}

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

// ---- Authentication: Keycloak-issued JWTs -----------------------------------------
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var auth = builder.Configuration.GetSection("Auth");
        options.Authority = auth["Authority"];
        options.Audience = auth["Audience"];
        options.RequireHttpsMetadata = auth.GetValue("RequireHttpsMetadata", true);
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "preferred_username";
        options.TokenValidationParameters.RoleClaimType = ClaimTypes.Role;
    });
builder.Services.AddTransient<IClaimsTransformation, KeycloakRoleClaimsTransformation>();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Member, p => p.RequireRole(Roles.Member, Roles.Admin))
    .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin));

// ---- Health and telemetry -----------------------------------------------------------
builder.Services.AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString(ModuleServiceCollectionExtensions.ConnectionStringName)!, name: "postgres");

var otel = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("hivedesk-api"))
    .WithTracing(t => t.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddNpgsql())
    .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
builder.Logging.AddOpenTelemetry(o =>
{
    o.IncludeFormattedMessage = true;
    o.IncludeScopes = true;
});
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    // Traces, metrics and logs to the Aspire dashboard (or any OTLP collector).
    otel.UseOtlpExporter();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(o => o.WithTitle("HiveDesk API"));
}

app.MapHealthChecks("/health").AllowAnonymous();
foreach (var module in modules)
{
    module.MapEndpoints(app);
}

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.MigrateModuleDatabasesAsync();
}

await app.RunAsync();

/// <summary>Exposed so integration tests can host the API in memory.</summary>
public partial class Program;
