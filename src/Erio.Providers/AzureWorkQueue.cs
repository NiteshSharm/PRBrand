using System.Text.Json;
using Azure.Core;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;

namespace Erio.Providers;

public sealed class AzureWorkQueue : IWorkQueue
{
    private readonly QueueClient _queue;
    private readonly QueueClient _poison;

    public AzureWorkQueue(
        Uri serviceEndpoint, string queueName, string poisonQueueName, TokenCredential credential)
    {
        ProviderEndpoints.RequireAzureEndpoint(serviceEndpoint, ".queue.core.windows.net");
        var options = new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 };
        options.Retry.MaxRetries = 2;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(20);
        options.Diagnostics.IsLoggingContentEnabled = false;
        _queue = new QueueClient(new Uri(serviceEndpoint, queueName), credential, options);
        _poison = new QueueClient(new Uri(serviceEndpoint, poisonQueueName), credential, options);
    }

    public Task EnqueueAsync(WorkNotification notification, CancellationToken cancellationToken)
    {
        Validate(notification);
        return _queue.SendMessageAsync(
            JsonSerializer.Serialize(notification, GenerationValidation.JsonOptions),
            timeToLive: TimeSpan.FromDays(7), cancellationToken: cancellationToken);
    }

    public async Task<WorkQueueLease?> ReceiveAsync(CancellationToken cancellationToken)
    {
        var result = await _queue.ReceiveMessagesAsync(
            maxMessages: 1, visibilityTimeout: TimeSpan.FromMinutes(5), cancellationToken);
        if (result.Value.Length == 0) return null;
        var message = result.Value[0];
        if (message.Body.ToMemory().Length > 4096)
            return Invalid(message, "notificationTooLarge");
        try
        {
            var notification = JsonSerializer.Deserialize<WorkNotification>(
                message.Body.ToString(), GenerationValidation.JsonOptions);
            if (notification is null) return Invalid(message, "notificationMissing");
            Validate(notification);
            return new WorkQueueLease(
                message.MessageId, message.PopReceipt, message.DequeueCount, notification, null);
        }
        catch (JsonException)
        {
            return Invalid(message, "notificationInvalidJson");
        }
        catch (ProviderOutputException)
        {
            return Invalid(message, "notificationInvalidScope");
        }
    }

    public async Task<WorkQueueLease> RenewAsync(WorkQueueLease lease, CancellationToken cancellationToken)
    {
        var result = await _queue.UpdateMessageAsync(
            lease.MessageId, lease.PopReceipt, visibilityTimeout: TimeSpan.FromMinutes(5),
            cancellationToken: cancellationToken);
        return lease with { PopReceipt = result.Value.PopReceipt };
    }

    public Task CompleteAsync(WorkQueueLease lease, CancellationToken cancellationToken) =>
        _queue.DeleteMessageAsync(lease.MessageId, lease.PopReceipt, cancellationToken);

    public async Task PoisonAsync(
        WorkQueueLease lease, string errorCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(errorCode) || errorCode.Length > 100 ||
            errorCode.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new ProviderOutputException("invalidPoisonCode");
        var metadata = JsonSerializer.Serialize(new
        {
            lease.MessageId,
            lease.Notification?.JobId,
            lease.Notification?.WorkspaceId,
            lease.Notification?.ExecutiveId,
            errorCode,
            at = DateTimeOffset.UtcNow
        });
        await _poison.SendMessageAsync(metadata, cancellationToken);
        await CompleteAsync(lease, cancellationToken);
    }

    private static WorkQueueLease Invalid(QueueMessage message, string code) =>
        new(message.MessageId, message.PopReceipt, message.DequeueCount, null, code);

    private static void Validate(WorkNotification notification)
    {
        if (notification.JobId == Guid.Empty || notification.WorkspaceId == Guid.Empty ||
            notification.ExecutiveId == Guid.Empty || notification.SchemaVersion != 1 ||
            string.IsNullOrWhiteSpace(notification.CorrelationId) || notification.CorrelationId.Length > 100 ||
            notification.CorrelationId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ProviderOutputException("invalidNotification");
    }
}
