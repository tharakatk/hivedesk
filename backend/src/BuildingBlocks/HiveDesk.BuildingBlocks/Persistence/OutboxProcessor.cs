using HiveDesk.BuildingBlocks.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HiveDesk.BuildingBlocks.Persistence;

public sealed class OutboxOptions
{
    public const string Section = "Outbox";
    public int PollIntervalMs { get; set; } = 1000;
    public int BatchSize { get; set; } = 20;
    public int MaxAttempts { get; set; } = 5;
}

/// <summary>
/// Publishes one module's outbox messages to in-process handlers. A message is
/// marked processed only after every handler succeeded; failures are retried on
/// the next poll up to MaxAttempts, then left in the table with the error for
/// inspection. Assumes a single API instance; with several, claim rows with
/// SELECT ... FOR UPDATE SKIP LOCKED.
/// </summary>
internal sealed class OutboxProcessor<TContext>(
    IServiceScopeFactory scopes,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessor<TContext>> logger) : BackgroundService
    where TContext : ModuleDbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(options.Value.PollIntervalMs);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessBatch(stoppingToken);
                if (processed < options.Value.BatchSize)
                {
                    await Task.Delay(interval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Typically the database is unavailable; back off and try again.
                logger.LogWarning(ex, "Outbox polling for {Context} failed", typeof(TContext).Name);
                await Task.Delay(interval * 5, stoppingToken);
            }
        }
    }

    private async Task<int> ProcessBatch(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();

        var messages = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.Attempts < options.Value.MaxAttempts)
            .OrderBy(m => m.OccurredAt)
            .Take(options.Value.BatchSize)
            .ToListAsync(ct);

        foreach (var message in messages)
        {
            try
            {
                await publisher.Publish(message.Deserialize(), ct);
                message.ProcessedAt = DateTimeOffset.UtcNow;
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                logger.LogError(ex, "Publishing outbox message {MessageId} ({Type}) failed, attempt {Attempt}",
                    message.Id, message.Type, message.Attempts);
            }
        }

        if (messages.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
        return messages.Count;
    }
}
