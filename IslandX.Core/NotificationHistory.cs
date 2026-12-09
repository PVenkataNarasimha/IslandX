namespace IslandX.Core;

/// <summary>A notification as IslandX keeps it, in memory only.</summary>
public sealed record NotificationRecord(string App, string Title, string Body, DateTimeOffset Time, byte[]? Icon = null);

/// <summary>
/// Notifications received while IslandX runs, newest first, capped. Never saved
/// to disk: they go when IslandX closes or the user clears them.
/// </summary>
public sealed class NotificationHistory
{
    public const int Max = 50;
    readonly List<NotificationRecord> _items = [];

    public IReadOnlyList<NotificationRecord> Items => _items;

    /// <summary>Received since the history was last looked at.</summary>
    public int Unread { get; private set; }

    /// <summary>
    /// Keeps a notification. <paramref name="unread"/> false: it was shown on the island already
    /// (the banner was seen), so it doesn't leave the unread dot behind.
    /// </summary>
    public void Add(NotificationRecord n, bool unread = true)
    {
        _items.Insert(0, n);
        if (_items.Count > Max)
        {
            _items.RemoveAt(_items.Count - 1);
        }
        Unread = Math.Min(Unread + (unread ? 1 : 0), _items.Count);
    }

    public void MarkRead() => Unread = 0;

    public void Clear()
    {
        _items.Clear();
        Unread = 0;
    }

    /// <summary>Removes one app's notifications (when it is muted, say).</summary>
    public void RemoveApp(string app)
    {
        _items.RemoveAll(n => SameApp(n.App, app));
        Unread = Math.Min(Unread, _items.Count);
    }

    /// <summary>By app, the app with the newest notification first; each group newest first.</summary>
    public IReadOnlyList<IGrouping<string, NotificationRecord>> Groups() =>
        _items.GroupBy(n => n.App, StringComparer.OrdinalIgnoreCase).ToList();

    public static bool SameApp(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="app"/> is in the muted list.</summary>
    public static bool IsMuted(IEnumerable<string> muted, string app) => app.Length > 0 && muted.Any(m => SameApp(m, app));
}
