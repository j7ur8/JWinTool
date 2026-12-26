namespace JWinTool.Core.Features;

/// <summary>
/// One global keyboard hook shared by every feature, with explicit priority.
/// </summary>
/// <remarks>
/// Windows allows several low-level hooks, but their relative order is "most
/// recently installed first", which is not something a feature can rely on. That
/// matters here: if the remap ran while the Clear Screen curtain was up, it would
/// synthesize arrow keys that the curtain's handler might not be in front of any
/// more, leaking input to whatever window is really focused. Routing every
/// subscriber through one hook with a declared order removes the ambiguity.
/// </remarks>
public sealed class KeyboardRouter : IDisposable
{
    /// <summary>Runs before every other subscriber and consumes all input.</summary>
    public const int CleaningPriority = 0;

    public const int RemapPriority = 10;

    /// <summary>Last: observes input without ever consuming it.</summary>
    public const int ObserverPriority = 20;

    private readonly KeyboardHookHost _hook;
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscriptions = [];

    private long _sequence;

    /// <summary>
    /// The hook is created up front but only installed on <see cref="Start"/>, so
    /// constructing a router installs nothing and the routing rules can be tested
    /// without a system-wide hook.
    /// </summary>
    public KeyboardRouter()
    {
        _hook = new KeyboardHookHost(Route);
    }

    public bool IsRunning => _hook.IsRunning;

    public string? Failure => _hook.Failure;

    /// <summary>
    /// Registers a handler. Lower priorities run first, and the first handler that
    /// returns true consumes the event. Dispose the result to unsubscribe.
    /// </summary>
    public IDisposable Subscribe(string name, int priority, Func<KeyboardHookEvent, bool> handler)
    {
        lock (_gate)
        {
            var subscription = new Subscription(this, name, priority, _sequence++, handler);
            _subscriptions.Add(subscription);
            _subscriptions.Sort(Subscription.Compare);
            return subscription;
        }
    }

    public bool Start() => _hook.Start();

    public void Stop() => _hook.Stop();

    public void Dispose() => _hook.Dispose();

    /// <summary>
    /// Routes one event through the subscribers. Public so the ordering rules can
    /// be tested without installing a system-wide hook.
    /// </summary>
    public bool Route(KeyboardHookEvent hookEvent)
    {
        Subscription[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _subscriptions];
        }

        foreach (var subscription in snapshot)
        {
            bool handled;
            try
            {
                handled = subscription.Handler(hookEvent);
            }
            catch (Exception)
            {
                // A misbehaving subscriber must not consume the event or stop the
                // others from seeing it.
                handled = false;
            }

            if (handled)
            {
                return true;
            }
        }

        return false;
    }

    private void Unsubscribe(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    private sealed class Subscription(
        KeyboardRouter owner,
        string name,
        int priority,
        long sequence,
        Func<KeyboardHookEvent, bool> handler) : IDisposable
    {
        public string Name { get; } = name;

        public Func<KeyboardHookEvent, bool> Handler { get; } = handler;

        private int Priority { get; } = priority;

        private long Sequence { get; } = sequence;

        /// <summary>Priority first, then registration order, so equal priorities stay stable.</summary>
        public static int Compare(Subscription left, Subscription right)
        {
            var byPriority = left.Priority.CompareTo(right.Priority);
            return byPriority != 0 ? byPriority : left.Sequence.CompareTo(right.Sequence);
        }

        public void Dispose() => owner.Unsubscribe(this);

        public override string ToString() => $"{Name} (priority {Priority})";
    }
}
