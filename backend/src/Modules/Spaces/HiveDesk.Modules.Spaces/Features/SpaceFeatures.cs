using FluentValidation;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Results;
using HiveDesk.Modules.Spaces.Domain;
using HiveDesk.Modules.Spaces.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HiveDesk.Modules.Spaces.Features;

internal sealed record SpaceDto(Guid Id, string Name, string Kind, int Capacity, decimal HourlyRate, bool IsActive);

internal static class SpaceMapping
{
    public static SpaceDto ToDto(this Space s) => new(s.Id, s.Name, s.Kind.ToString(), s.Capacity, s.HourlyRate, s.IsActive);
}

// ---- Create ------------------------------------------------------------------

internal sealed record CreateSpace(string Name, string Kind, int Capacity, decimal HourlyRate) : ICommand<Result<SpaceDto>>;

internal sealed class CreateSpaceValidator : AbstractValidator<CreateSpace>
{
    public CreateSpaceValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(100);
        RuleFor(c => c.Kind).IsEnumName(typeof(SpaceKind), caseSensitive: false)
            .WithMessage($"Kind must be one of: {string.Join(", ", Enum.GetNames<SpaceKind>())}.");
        RuleFor(c => c.HourlyRate).GreaterThan(0).LessThanOrEqualTo(1000);
    }
}

internal sealed class CreateSpaceHandler(SpacesDbContext db, TimeProvider clock) : ICommandHandler<CreateSpace, Result<SpaceDto>>
{
    public async Task<Result<SpaceDto>> Handle(CreateSpace command, CancellationToken cancellationToken)
    {
        var name = command.Name.Trim();
        if (await db.Spaces.AnyAsync(s => s.Name == name, cancellationToken))
        {
            return Error.Conflict("space_name_taken", $"A space named '{name}' already exists.");
        }

        var kind = Enum.Parse<SpaceKind>(command.Kind, ignoreCase: true);
        var created = Space.Create(name, kind, command.Capacity, command.HourlyRate, clock.GetUtcNow());
        if (!created.IsSuccess)
        {
            return created.Error!;
        }

        db.Spaces.Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.ToDto();
    }
}

// ---- Change rate ---------------------------------------------------------------

internal sealed record ChangeSpaceRate(Guid SpaceId, decimal HourlyRate) : ICommand<Result<SpaceDto>>;

internal sealed class ChangeSpaceRateValidator : AbstractValidator<ChangeSpaceRate>
{
    public ChangeSpaceRateValidator() => RuleFor(c => c.HourlyRate).GreaterThan(0).LessThanOrEqualTo(1000);
}

internal sealed class ChangeSpaceRateHandler(SpacesDbContext db) : ICommandHandler<ChangeSpaceRate, Result<SpaceDto>>
{
    public async Task<Result<SpaceDto>> Handle(ChangeSpaceRate command, CancellationToken cancellationToken)
    {
        var space = await db.Spaces.FindAsync([command.SpaceId], cancellationToken);
        if (space is null)
        {
            return SpaceErrors.NotFound;
        }

        var changed = space.ChangeRate(command.HourlyRate);
        if (!changed.IsSuccess)
        {
            return changed.Error!;
        }

        await db.SaveChangesAsync(cancellationToken);
        return space.ToDto();
    }
}

// ---- Deactivate ----------------------------------------------------------------

internal sealed record DeactivateSpace(Guid SpaceId) : ICommand<Result>;

internal sealed class DeactivateSpaceHandler(SpacesDbContext db) : ICommandHandler<DeactivateSpace, Result>
{
    public async Task<Result> Handle(DeactivateSpace command, CancellationToken cancellationToken)
    {
        var space = await db.Spaces.FindAsync([command.SpaceId], cancellationToken);
        if (space is null)
        {
            return SpaceErrors.NotFound;
        }

        var deactivated = space.Deactivate();
        if (!deactivated.IsSuccess)
        {
            return deactivated;
        }

        // Also writes SpaceDeactivatedIntegrationEvent to the outbox, atomically.
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---- Queries -------------------------------------------------------------------

internal sealed record ListSpaces(bool IncludeInactive) : IQuery<Result<IReadOnlyList<SpaceDto>>>;

internal sealed class ListSpacesHandler(SpacesDbContext db) : IQueryHandler<ListSpaces, Result<IReadOnlyList<SpaceDto>>>
{
    public async Task<Result<IReadOnlyList<SpaceDto>>> Handle(ListSpaces query, CancellationToken cancellationToken)
    {
        var spaces = await db.Spaces.AsNoTracking()
            .Where(s => query.IncludeInactive || s.IsActive)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);
        return spaces.Select(s => s.ToDto()).ToList();
    }
}

internal sealed record GetSpace(Guid SpaceId) : IQuery<Result<SpaceDto>>;

internal sealed class GetSpaceHandler(SpacesDbContext db) : IQueryHandler<GetSpace, Result<SpaceDto>>
{
    public async Task<Result<SpaceDto>> Handle(GetSpace query, CancellationToken cancellationToken)
    {
        var space = await db.Spaces.AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.SpaceId, cancellationToken);
        return space is null ? SpaceErrors.NotFound : space.ToDto();
    }
}
