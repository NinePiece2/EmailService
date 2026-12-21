namespace EmailService;

internal sealed class AlertEmailDeduplicator
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);
    private readonly object sync = new();
    private readonly Dictionary<string, DateTimeOffset> cachedAlerts = new(StringComparer.Ordinal);

    public bool ShouldSuppress(string key, DateTimeOffset now)
    {
        lock (sync)
        {
            foreach (var expiredKey in cachedAlerts
                         .Where(alert => now - alert.Value >= CacheDuration)
                         .Select(alert => alert.Key)
                         .ToArray())
            {
                cachedAlerts.Remove(expiredKey);
            }

            if (cachedAlerts.ContainsKey(key))
            {
                return true;
            }

            cachedAlerts.Add(key, now);
            return false;
        }
    }

    public void Remove(string key)
    {
        lock (sync)
        {
            cachedAlerts.Remove(key);
        }
    }
}
