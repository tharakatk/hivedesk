using System.Net;
using System.Net.Http.Json;

namespace HiveDesk.IntegrationTests.Infrastructure;

// The API's response shapes as a client sees them. Deliberately not shared with
// the server code, so a breaking change to the JSON contract fails these tests.

public sealed record SpaceView(Guid Id, string Name, string Kind, int Capacity, decimal HourlyRate, bool IsActive);

public sealed record BookingView(
    Guid Id, Guid SpaceId, string MemberId, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    decimal HourlyRate, decimal Price, string Status, string? CancellationReason);

public sealed record InvoiceView(
    Guid Id, string Number, Guid BookingId, string MemberId, decimal Hours, decimal HourlyRate,
    decimal Amount, string Currency, string Status);

public sealed record SlotView(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

public sealed record ProblemView(int Status, string? Title, string? Code, Dictionary<string, string[]>? Errors);

public static class HttpExtensions
{
    public static async Task<T> ShouldReturn<T>(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new ShouldAssertException($"Expected {(int)expected} {expected} but got {(int)response.StatusCode}: {body}");
        }
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static Task<ProblemView> ShouldFailWith(this HttpResponseMessage response, HttpStatusCode expected) =>
        response.ShouldReturn<ProblemView>(expected);

    /// <summary>Waits for something that happens asynchronously (via the outbox).</summary>
    public static async Task<T> Eventually<T>(Func<Task<T?>> probe, TimeSpan? timeout = null) where T : class
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (DateTime.UtcNow < deadline)
        {
            if (await probe() is { } value)
            {
                return value;
            }
            await Task.Delay(100);
        }
        throw new ShouldAssertException("The expected asynchronous outcome did not happen in time.");
    }
}
