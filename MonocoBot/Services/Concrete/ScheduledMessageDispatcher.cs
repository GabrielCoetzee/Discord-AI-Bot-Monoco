using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MonocoBot.Models;

namespace MonocoBot.Services;

public class ScheduledMessageDispatcher : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    private readonly IDiscordGateway _gateway;
    private readonly IScheduledMessageStore _store;
    private readonly IOutboundMessenger _messenger;
    private readonly ILogger<ScheduledMessageDispatcher> _logger;

    public ScheduledMessageDispatcher(
        IDiscordGateway gateway,
        IScheduledMessageStore store,
        IOutboundMessenger messenger,
        ILogger<ScheduledMessageDispatcher> logger)
    {
        _gateway = gateway;
        _store = store;
        _messenger = messenger;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);

        while (await WaitAsync(timer, stoppingToken))
            await DispatchDueAsync(stoppingToken);
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task DispatchDueAsync(CancellationToken stoppingToken)
    {
        // Claiming deletes before delivering, so nothing is claimed until the gateway is ready:
        // otherwise a restart with overdue errands drains the queue against an empty channel cache.
        if (!_gateway.IsConnected)
            return;

        try
        {
            var due = await _store.ClaimDueAsync(DateTimeOffset.UtcNow, stoppingToken);

            foreach (var message in due)
                await DeliverAsync(message, stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to claim scheduled messages.");
        }
    }

    private async Task DeliverAsync(ScheduledMessage message, CancellationToken stoppingToken)
    {
        try
        {
            await _messenger.DeliverAsync(message, stoppingToken);

            _logger.LogInformation("Delivered scheduled message {Id} for {Requester}.", message.Id, message.RequesterId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Discarded scheduled message {Id} for {Requester} targeting {Target} {TargetId}: it could not be delivered.",
                message.Id, message.RequesterId, message.Target, message.TargetId);
        }
    }
}
