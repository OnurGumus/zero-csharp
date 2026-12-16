namespace System.Net.ServerSentEvents;

/// <summary>One event. An omitted type is delivered as a message event.</summary>
public readonly struct SseItem<T>
{
    internal readonly string Type;
    readonly string _id;
    readonly TimeSpan? _retry;

    public SseItem(T data, string eventType = null)
    {
        CheckField(eventType);
        Data = data;
        Type = eventType;
    }

    internal static void CheckField(string value)
    {
        if (value != null && (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0))
            throw new ArgumentException("An SSE field must occupy one line.");
    }

    public T Data { get; }
    public string EventType => Type ?? "message";

    public string EventId
    {
        get => _id;
        init { CheckField(value); _id = value; }
    }

    public TimeSpan? ReconnectionInterval
    {
        get => _retry;
        init
        {
            if (value.GetValueOrDefault().Ticks < 0)
                throw new ArgumentException("The reconnection interval cannot be negative.");
            _retry = value;
        }
    }
}
