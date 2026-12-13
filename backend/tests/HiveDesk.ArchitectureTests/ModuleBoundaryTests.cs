using System.Reflection;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.Modules.Billing;
using HiveDesk.Modules.Bookings;
using HiveDesk.Modules.Bookings.Contracts;
using HiveDesk.Modules.Spaces;
using HiveDesk.Modules.Spaces.Contracts;
using NetArchTest.Rules;

namespace HiveDesk.ArchitectureTests;

/// <summary>
/// The rules that keep this a modular monolith rather than a big ball of mud.
/// A failure here means a change crossed a module boundary.
/// </summary>
public sealed class ModuleBoundaryTests
{
    private static readonly Assembly BuildingBlocks = typeof(IModule).Assembly;

    private static readonly Dictionary<string, Assembly> Modules = new()
    {
        ["Spaces"] = typeof(SpacesModule).Assembly,
        ["Bookings"] = typeof(BookingsModule).Assembly,
        ["Billing"] = typeof(BillingModule).Assembly,
    };

    private static readonly Dictionary<string, Assembly> Contracts = new()
    {
        ["Spaces"] = typeof(ISpacesApi).Assembly,
        ["Bookings"] = typeof(BookingCompletedIntegrationEvent).Assembly,
    };

    public static TheoryData<string> ModuleNames => [.. Modules.Keys];

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void A_module_never_references_another_modules_implementation(string module)
    {
        var otherImplementations = Modules.Where(m => m.Key != module).Select(m => m.Value.GetName().Name!).ToHashSet();

        var references = Modules[module].GetReferencedAssemblies().Select(a => a.Name!);

        references.Where(otherImplementations.Contains).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void A_module_uses_other_modules_only_through_their_contracts(string module)
    {
        var forbidden = Modules.Keys.Where(m => m != module)
            .SelectMany(m => new[] { $"HiveDesk.Modules.{m}.Domain", $"HiveDesk.Modules.{m}.Features", $"HiveDesk.Modules.{m}.Infrastructure" })
            .ToArray();

        var result = Types.InAssembly(Modules[module]).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }

    [Fact]
    public void Building_blocks_know_nothing_about_modules()
    {
        var result = Types.InAssembly(BuildingBlocks).ShouldNot().HaveDependencyOn("HiveDesk.Modules").GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }

    [Fact]
    public void Contracts_depend_only_on_building_blocks()
    {
        foreach (var (name, contracts) in Contracts)
        {
            var references = contracts.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("HiveDesk", StringComparison.Ordinal));
            references.ShouldBe([BuildingBlocks.GetName().Name!], customMessage: $"{name}.Contracts");
        }
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void The_domain_is_free_of_persistence_and_web_concerns(string module)
    {
        var result = Types.InAssembly(Modules[module])
            .That().ResideInNamespace($"HiveDesk.Modules.{module}.Domain")
            .ShouldNot().HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql")
            .GetResult();

        result.FailingTypeNames.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Handlers_are_internal_and_sealed(string module)
    {
        var handlers = Modules[module].GetTypes()
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)))
            .ToList();

        handlers.ShouldNotBeEmpty();
        handlers.Where(t => t.IsPublic || !t.IsSealed).Select(t => t.Name).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Only_the_module_entry_point_is_public(string module)
    {
        var publicTypes = Modules[module].GetExportedTypes()
            .Where(t => !t.Namespace!.EndsWith(".Migrations", StringComparison.Ordinal))
            .Select(t => t.Name);

        publicTypes.ShouldBe([$"{module}Module"], ignoreOrder: true);
    }
}
