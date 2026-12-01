using Erio.Application.Persistence;
using Erio.Ports;

namespace Erio.Application.Jobs;

public sealed record JobLease(
    Guid JobId, Guid WorkspaceId, Guid ExecutiveId, Guid ActorId, Guid ResourceId,
    string Kind, Guid Token, long Epoch, string CorrelationId);

public sealed record EnqueueJob(
    Guid WorkspaceId, Guid ExecutiveId, Guid ActorId, Guid ResourceId,
    int ResourceVersion, string Kind, string Provider, string Model,
    string PromptVersion, string PrivatePayload, Guid IdempotencyKey, string Fingerprint);

public abstract record JobInput;
public abstract record JobOutput;

public sealed record JobQueue(IWorkQueue? Transport);

/// <summary>
/// Register only implemented kinds. Prepare and commit execute under the same
/// workspace authorization/SQL guard; Execute runs outside every transaction.
/// A handler must revalidate all resource revisions/tombstones in CommitAsync.
/// The processor fences the lease again at the actual SQL result commit.
/// </summary>
public interface IJobHandler
{
    string Kind { get; }
    Capability Capability { get; }
    Task<JobInput> PrepareAsync(BackgroundJob job, CancellationToken ct);
    Task<JobOutput> ExecuteAsync(JobInput input, CancellationToken ct);
    Task<Guid?> CommitAsync(BackgroundJob job, JobInput input, JobOutput output, CancellationToken ct);
    Task ApplyFailureAsync(BackgroundJob job, string code, CancellationToken ct);
    Task PrepareRetryAsync(BackgroundJob job, CancellationToken ct);
}

public sealed class JobHandlerRegistry
{
    private readonly IReadOnlyDictionary<string, IJobHandler> handlers;
    public JobHandlerRegistry(IEnumerable<IJobHandler> registrations)
    {
        var all = registrations.ToArray();
        if (all.Any(x => string.IsNullOrWhiteSpace(x.Kind) || x.Kind.Length > 80 ||
            x.Kind.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '.' and not '-')) ||
            all.Select(x => x.Kind).Distinct(StringComparer.Ordinal).Count() != all.Length)
            throw new InvalidOperationException("Job handler kinds must be unique, bounded identifiers.");
        handlers = all.ToDictionary(x => x.Kind, StringComparer.Ordinal);
    }

    public string[] Kinds => handlers.Keys.Order(StringComparer.Ordinal).ToArray();
    public IJobHandler? Find(string kind) => handlers.GetValueOrDefault(kind);

    public static bool CanRead(AuthorizedScope scope, Capability capability) => capability switch
    {
        Capability.Knowledge or Capability.Clear => scope.Grant is { Executive: true },
        Capability.Private => scope.Private,
        Capability.Draft => scope.Grant is { Editor: true },
        Capability.Approve => scope.Grant is { Approver: true },
        Capability.Review => scope.Grant is { Editor: true } or { Approver: true },
        Capability.Admin => scope.Membership.Admin,
        Capability.Scope => true,
        _ => false
    };
}

public sealed class JobLeaseLostException() : Exception("The job lease is no longer current.");
