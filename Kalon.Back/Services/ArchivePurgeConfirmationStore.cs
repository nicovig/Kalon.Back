using System.Collections.Concurrent;

namespace Kalon.Back.Services;

public interface IArchivePurgeConfirmationStore
{
    Guid Create(Guid organizationId, int documentCount, TimeSpan ttl);
    bool TryConsume(Guid organizationId, Guid token, out int documentCount);
}

public class ArchivePurgeConfirmationStore : IArchivePurgeConfirmationStore
{
    private readonly ConcurrentDictionary<Guid, ConfirmationEntry> _entries = new();

    public Guid Create(Guid organizationId, int documentCount, TimeSpan ttl)
    {
        var token = Guid.NewGuid();
        _entries[organizationId] = new ConfirmationEntry(token, documentCount, DateTime.UtcNow.Add(ttl));
        return token;
    }

    public bool TryConsume(Guid organizationId, Guid token, out int documentCount)
    {
        documentCount = 0;
        if (!_entries.TryGetValue(organizationId, out var entry))
            return false;

        if (entry.Token != token || entry.ExpiresAt < DateTime.UtcNow)
        {
            _entries.TryRemove(organizationId, out _);
            return false;
        }

        if (!_entries.TryRemove(organizationId, out var consumed))
            return false;

        documentCount = consumed.DocumentCount;
        return true;
    }

    private sealed record ConfirmationEntry(Guid Token, int DocumentCount, DateTime ExpiresAt);
}
