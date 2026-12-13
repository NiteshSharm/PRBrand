namespace Erio.Ports;

// Every returned URL is only a candidate until it is fetched and reviewed.
public sealed record ScoutPageLink(string Url, string Label, string Kind);
public sealed record ScoutPageContent(string Url, string Title, string Text,
    ScoutPageLink[] Links, ScoutPageLink[] ContactLinks, string[] Warnings);

public interface IScoutPageReader
{
    Task<ScoutPageContent> ReadAsync(Uri url, string exactHost,
        CancellationToken cancellationToken);
}
