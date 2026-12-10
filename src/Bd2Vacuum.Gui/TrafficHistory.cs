namespace Bd2Vacuum.Gui;

public sealed record TrafficItem(string Time, string Direction, string Type, string Json)
{
    public string Summary => $"{Time}  {Direction}  {Type}";
}

internal sealed class TrafficHistory(int maximumCount = 300, long maximumTextBytes = 16 * 1024 * 1024)
{
    private readonly object gate = new();
    private readonly Queue<TrafficItem> items = new();
    private long textBytes, revision;

    public void Add(TrafficItem item)
    {
        lock (gate)
        {
            items.Enqueue(item); textBytes += item.Json.Length * 2L;
            while (items.Count > maximumCount || textBytes > maximumTextBytes)
                textBytes -= items.Dequeue().Json.Length * 2L;
            revision++;
        }
    }

    public bool TryRead(ref long knownRevision, out TrafficItem[] window)
    {
        lock (gate)
        {
            if (knownRevision == revision) { window = []; return false; }
            knownRevision = revision; window = items.ToArray(); return true;
        }
    }

    public void Clear()
    {
        lock (gate) { items.Clear(); textBytes = 0; revision++; }
    }
}
