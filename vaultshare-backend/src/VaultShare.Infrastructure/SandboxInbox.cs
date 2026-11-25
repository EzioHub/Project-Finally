using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace VaultShare.Infrastructure;

public sealed record SandboxMailEntry(
    string Id,
    string To,
    string Subject,
    string Body,
    string? Code,
    string? Link,
    DateTimeOffset SentAt);

public sealed partial class SandboxInbox
{
    private readonly ConcurrentDictionary<string, List<SandboxMailEntry>> byRecipient = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SandboxMailEntry> byId = new(StringComparer.Ordinal);
    private readonly Lock sync = new();
    public bool Enabled { get; }

    public SandboxInbox(bool enabled) => Enabled = enabled;

    [GeneratedRegex(@"\b(\d{6})\b")]
    private static partial Regex SixDigitRegex();

    [GeneratedRegex(@"https?://[^\s]+|/(?:reset|invite)[^\s]*")]
    private static partial Regex ActionUrlRegex();

    public void Record(string to, string subject, string body)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(to)) return;
        var recipient = to.Trim().ToLowerInvariant();
        var codeMatch = SixDigitRegex().Match(body ?? "");
        var code = codeMatch.Success ? codeMatch.Groups[1].Value : null;
        string? link = null;
        var urlMatch = ActionUrlRegex().Match(body ?? "");
        if (urlMatch.Success)
        {
            var raw = urlMatch.Value.TrimEnd('.', ',', ')');
            if (Uri.TryCreate(raw, UriKind.Absolute, out var parsed))
                link = parsed.PathAndQuery + parsed.Fragment;
            else if (raw.StartsWith('/'))
                link = raw;
        }
        var entry = new SandboxMailEntry(Guid.NewGuid().ToString("N"), recipient, subject ?? "", body ?? "", code, link, DateTimeOffset.UtcNow);
        lock (sync)
        {
            PruneExpiredUnsafe();
            var list = byRecipient.GetOrAdd(recipient, _ => []);
            list.Insert(0, entry);
            while (list.Count > 25)
            {
                var removed = list[^1];
                list.RemoveAt(list.Count - 1);
                byId.TryRemove(removed.Id, out _);
            }
            byId[entry.Id] = entry;
        }
    }

    public IReadOnlyList<SandboxMailEntry> ForRecipient(string email)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(email)) return [];
        var normalized = email.Trim().ToLowerInvariant();
        lock (sync)
        {
            PruneExpiredUnsafe();
            return byRecipient.TryGetValue(normalized, out var list) ? list.ToList() : [];
        }
    }

    public IReadOnlyList<SandboxMailEntry> Search(string query)
    {
        if (!Enabled) return [];
        var toFilter = "";
        var subjectFilter = "";
        foreach (var token in (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("to:", StringComparison.OrdinalIgnoreCase)) toFilter = token[3..].Trim().ToLowerInvariant();
            else if (token.StartsWith("subject:", StringComparison.OrdinalIgnoreCase)) subjectFilter = token[8..].Trim();
        }
        lock (sync)
        {
            PruneExpiredUnsafe();
            IEnumerable<SandboxMailEntry> all = !string.IsNullOrEmpty(toFilter)
                ? (byRecipient.TryGetValue(toFilter, out var list) ? list : [])
                : byId.Values.OrderByDescending(x => x.SentAt);
            if (!string.IsNullOrEmpty(subjectFilter))
                all = all.Where(m => m.Subject.Contains(subjectFilter, StringComparison.OrdinalIgnoreCase));
            return all.ToList();
        }
    }

    public SandboxMailEntry? GetById(string id)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(id)) return null;
        lock (sync)
        {
            PruneExpiredUnsafe();
            return byId.GetValueOrDefault(id);
        }
    }

    private void PruneExpiredUnsafe()
    {
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-30);
        foreach (var pair in byRecipient)
        {
            for (var i = pair.Value.Count - 1; i >= 0; i--)
            {
                if (pair.Value[i].SentAt < cutoff)
                {
                    byId.TryRemove(pair.Value[i].Id, out _);
                    pair.Value.RemoveAt(i);
                }
            }
        }
    }
}
