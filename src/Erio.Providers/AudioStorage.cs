using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Erio.Providers;

public sealed class LocalAudioStore : IAudioStore
{
    private readonly string _root;
    public const long MaximumBytes = 20 * 1024 * 1024;

    public LocalAudioStore(string root)
    {
        if (!Path.IsPathFullyQualified(root))
            throw new ProviderFailureException("audioRootMustBeAbsolute");
        _root = Path.GetFullPath(root);
    }

    public async Task<long> SaveAsync(
        AudioKey key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var target = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".upload";
        var committed = false;
        try
        {
            long total = 0;
            await using (var output = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                var bytes = new byte[8192];
                int read;
                while ((read = await content.ReadAsync(bytes, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > MaximumBytes)
                        throw new ProviderOutputException("audioTooLarge");
                    await output.WriteAsync(bytes.AsMemory(0, read), cancellationToken);
                }
                if (total < 12)
                    throw new ProviderOutputException("audioTooSmall");
            }
            File.Move(temporary, target, overwrite: false);
            committed = true;
            return total;
        }
        finally
        {
            if (!committed && File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public Task<Stream> OpenReadAsync(AudioKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Stream>(new FileStream(
            Resolve(key), FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true));
    }

    public Task<bool> DeleteAsync(AudioKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = Resolve(key);
        if (!File.Exists(file)) return Task.FromResult(false);
        File.Delete(file);
        return Task.FromResult(true);
    }

    private string Resolve(AudioKey key) => Path.Combine(
        _root, key.ObjectName.Replace('/', Path.DirectorySeparatorChar));
}

public sealed class AzureBlobAudioStore : IAudioStore
{
    private readonly BlobContainerClient _container;

    public AzureBlobAudioStore(Uri serviceEndpoint, string container, TokenCredential credential)
    {
        ProviderEndpoints.RequireAzureEndpoint(serviceEndpoint, ".blob.core.windows.net");
        if (string.IsNullOrWhiteSpace(container) || container.Length is < 3 or > 63 ||
            container.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
            throw new ProviderFailureException("invalidAudioContainer");
        var options = new BlobClientOptions();
        options.Retry.MaxRetries = 2;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(30);
        options.Diagnostics.IsLoggingContentEnabled = false;
        _container = new BlobContainerClient(new Uri(serviceEndpoint, container), credential, options);
    }

    public async Task<long> SaveAsync(
        AudioKey key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        if (!content.CanSeek || content.Length is < 12 or > LocalAudioStore.MaximumBytes)
            throw new ProviderOutputException("invalidAudioSize");
        var blob = _container.GetBlobClient(key.ObjectName);
        await blob.UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
            Conditions = new BlobRequestConditions { IfNoneMatch = Azure.ETag.All }
        }, cancellationToken);
        return content.Length;
    }

    public async Task<Stream> OpenReadAsync(AudioKey key, CancellationToken cancellationToken)
    {
        var result = await _container.GetBlobClient(key.ObjectName)
            .DownloadStreamingAsync(cancellationToken: cancellationToken);
        return result.Value.Content;
    }

    public async Task<bool> DeleteAsync(AudioKey key, CancellationToken cancellationToken)
    {
        var result = await _container.GetBlobClient(key.ObjectName).DeleteIfExistsAsync(
            DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
        return result.Value;
    }
}

public static class ProviderCredentials
{
    public static TokenCredential Create(bool localDevelopment, string? managedIdentityClientId = null)
    {
        if (localDevelopment) return new DefaultAzureCredential();
        return string.IsNullOrWhiteSpace(managedIdentityClientId)
            ? new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId));
    }
}
