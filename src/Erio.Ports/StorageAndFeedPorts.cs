namespace Erio.Ports;

public readonly record struct AudioKey(Guid WorkspaceId, Guid ExecutiveId, Guid RecordingId)
{
    public string ObjectName
    {
        get
        {
            if (WorkspaceId == Guid.Empty || ExecutiveId == Guid.Empty || RecordingId == Guid.Empty)
                throw new ProviderOutputException("invalidAudioScope");
            return $"{WorkspaceId:N}/{ExecutiveId:N}/{RecordingId:N}";
        }
    }
}

public interface IAudioStore
{
    Task<long> SaveAsync(AudioKey key, Stream content, string contentType, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(AudioKey key, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(AudioKey key, CancellationToken cancellationToken);
}

public sealed record WorkNotification(
    Guid JobId, Guid WorkspaceId, Guid ExecutiveId, string CorrelationId, int SchemaVersion = 1);
public sealed record WorkQueueLease(
    string MessageId, string PopReceipt, long DequeueCount, WorkNotification? Notification,
    string? ErrorCode);

public interface IWorkQueue
{
    Task EnqueueAsync(WorkNotification notification, CancellationToken cancellationToken);
    Task<WorkQueueLease?> ReceiveAsync(CancellationToken cancellationToken);
    Task<WorkQueueLease> RenewAsync(WorkQueueLease lease, CancellationToken cancellationToken);
    Task CompleteAsync(WorkQueueLease lease, CancellationToken cancellationToken);
    Task PoisonAsync(WorkQueueLease lease, string errorCode, CancellationToken cancellationToken);
}

public sealed record FeedArticle(
    string CanonicalUrl, string Title, string Summary, string Publisher,
    DateTimeOffset? PublishedAt);
public sealed record FeedResult(
    IReadOnlyList<FeedArticle> Articles, IReadOnlyList<string> Warnings);

public interface ICuratedFeedReader
{
    Task<FeedResult> ReadAsync(Uri source, string publisher, CancellationToken cancellationToken);
}
