using FluentValidation;
using HiveDesk.BuildingBlocks.Messaging;
using HiveDesk.BuildingBlocks.Modules;
using HiveDesk.BuildingBlocks.Results;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HiveDesk.UnitTests.BuildingBlocks;

public sealed record Greet(string Name) : ICommand<Result<string>>;

public sealed class GreetValidator : AbstractValidator<Greet>
{
    public GreetValidator() => RuleFor(g => g.Name).NotEmpty().MaximumLength(10);
}

public sealed class GreetHandler : ICommandHandler<Greet, Result<string>>
{
    public static int Calls;

    public Task<Result<string>> Handle(Greet command, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        return Task.FromResult<Result<string>>(command.Name == "nobody"
            ? Error.NotFound("nobody", "Nobody is here.")
            : $"Hello, {command.Name}!");
    }
}

public sealed record Unhandled : IQuery<Result>;

public sealed class DispatcherTests
{
    private static IDispatcher CreateDispatcher()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddBuildingBlocks(new ConfigurationBuilder().Build())
            .AddHandlersFrom(typeof(DispatcherTests).Assembly);
        return services.BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IDispatcher>();
    }

    [Fact]
    public async Task Routes_a_request_to_its_handler()
    {
        var result = await CreateDispatcher().Send(new Greet("Ada"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe("Hello, Ada!");
    }

    [Fact]
    public async Task Invalid_requests_fail_validation_without_reaching_the_handler()
    {
        var before = GreetHandler.Calls;

        var result = await CreateDispatcher().Send(new Greet(""), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Error!.Type.ShouldBe(ErrorType.Validation);
        result.Error.Details!.Keys.ShouldBe(["name"]);
        GreetHandler.Calls.ShouldBe(before);
    }

    [Fact]
    public async Task Handler_failures_pass_through_as_results()
    {
        var result = await CreateDispatcher().Send(new Greet("nobody"), TestContext.Current.CancellationToken);

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
        Should.Throw<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public async Task A_request_without_a_handler_is_a_programming_error()
    {
        await Should.ThrowAsync<InvalidOperationException>(
            () => CreateDispatcher().Send(new Unhandled(), TestContext.Current.CancellationToken));
    }
}
