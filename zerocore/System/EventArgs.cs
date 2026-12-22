namespace System
{
    // The base of the arguments an event passes, and the usual handler types.
    // The SDK generates multicast invokers for concrete delegate types.
    public class EventArgs
    {
        public static readonly EventArgs Empty = new EventArgs();
    }

    public delegate void EventHandler(object sender, EventArgs e);
    public delegate void EventHandler<TEventArgs>(object sender, TEventArgs e);
}
