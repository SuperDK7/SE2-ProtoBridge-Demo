namespace Demo.Shared.Simulation;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using SE2ProtoBridgeCore;

/// <summary>
/// A lightweight, self-contained simulation of Space Engineers 2's main engine loop (<c>VRageCore.UpdateQueue</c>
/// and <c>DefinitionManager</c> lifecycle events) so beginners can run and step through the entire bridge
/// without needing Space Engineers 2 installed or running.
/// </summary>
/// <remarks>
/// Why does this exist?
/// In real Space Engineers 2, reading scenes, entities, or mutating definitions from a background HTTP socket thread
/// causes race conditions and crashes. All engine work MUST be marshaled onto the game's single update thread.
/// This class spins up a real dedicated thread named <c>"Simulated-SE2-GameThread"</c> ticking at ~60 Hz so you
/// can watch <c>BridgeHostCore.RunOnGameThreadAsync</c> hop threads in the debugger!
/// </remarks>
internal sealed class SimulatedSe2Runtime : IGameLifecycleSource, IGameThreadDispatcher, IDisposable
{
    private readonly ConcurrentQueue<Action> _immediateQueue = new();
    private readonly Lock _delayedLock = new();
    private readonly List<(DateTime DueUtc, Action Callback)> _delayedQueue = [];
    private readonly Lock _eventLock = new();
    private readonly ManualResetEventSlim _threadStartedGate = new(initialState: false);
    private readonly Thread _gameThread;

    private Action? _onExiting;
    private Action? _onDefinitionSetPushed;
    private Action? _onBeforeDefinitionSetPopped;
    private long _currentTick;
    private volatile bool _stopRequested;
    private int _disposed;

    public SimulatedSe2Runtime()
    {
        _gameThread = new Thread(GameLoopEntry)
        {
            Name = "Simulated-SE2-GameThread",
            IsBackground = true
        };
        _gameThread.Start();
        _threadStartedGate.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Managed thread ID of the dedicated simulated SE2 update thread.</summary>
    public int GameThreadId { get; private set; }

    /// <summary>Monotonically increasing 60 Hz frame/tick counter updated exclusively on the game thread.</summary>
    public long CurrentTick => Interlocked.Read(ref _currentTick);

    /// <inheritdoc />
    public bool IsAvailable => Volatile.Read(ref _disposed) == 0;

    /// <inheritdoc />
    public bool IsApplicationAlreadyReady() => Volatile.Read(ref _disposed) == 0;

    /// <inheritdoc />
    public IDisposable SubscribeApplicationEvents(Action onReady, Action onExiting)
    {
        ArgumentNullException.ThrowIfNull(onReady);
        ArgumentNullException.ThrowIfNull(onExiting);

        lock (_eventLock)
        {
            _onExiting += onExiting;
        }

        return new BridgeSubscription(() =>
        {
            lock (_eventLock)
            {
                _onExiting -= onExiting;
            }
        });
    }

    /// <inheritdoc />
    public IDisposable? SubscribeDefinitionSetEvents(Action? onPushed, Action? onBeforePopped)
    {
        lock (_eventLock)
        {
            if (onPushed is not null)
            {
                _onDefinitionSetPushed += onPushed;
            }

            if (onBeforePopped is not null)
            {
                _onBeforeDefinitionSetPopped += onBeforePopped;
            }
        }

        return new BridgeSubscription(() =>
        {
            lock (_eventLock)
            {
                if (onPushed is not null)
                {
                    _onDefinitionSetPushed -= onPushed;
                }

                if (onBeforePopped is not null)
                {
                    _onBeforeDefinitionSetPopped -= onBeforePopped;
                }
            }
        });
    }

    /// <inheritdoc />
    public bool TryEnqueue(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Volatile.Read(ref _disposed) != 0 || _stopRequested)
        {
            return false;
        }

        _immediateQueue.Enqueue(action);
        return true;
    }

    /// <inheritdoc />
    public bool TryEnqueueDelayed(Action action, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Matches SE2's golden rule: zero/negative-delay recursive continuations starve VRageCore.UpdateQueue!
        if (delay <= TimeSpan.Zero || Volatile.Read(ref _disposed) != 0 || _stopRequested)
        {
            return false;
        }

        lock (_delayedLock)
        {
            _delayedQueue.Add((DateTime.UtcNow + delay, action));
        }

        return true;
    }

    /// <summary>
    /// Simulates unloading a Space Engineers 2 world (<c>BeforeDefinitionSetPopped</c>) followed by loading
    /// a fresh definition set (<c>DefinitionSetPushed</c>), marshaled onto the simulated game thread.
    /// </summary>
    public void SimulateWorldUnloadAndReload()
    {
        _ = TryEnqueue(() =>
        {
            Action? beforePop;
            Action? pushed;
            lock (_eventLock)
            {
                beforePop = _onBeforeDefinitionSetPopped;
                pushed = _onDefinitionSetPushed;
            }

            beforePop?.Invoke();
            pushed?.Invoke();
        });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Action? exiting;
        lock (_eventLock)
        {
            exiting = _onExiting;
            _onExiting = null;
            _onDefinitionSetPushed = null;
            _onBeforeDefinitionSetPopped = null;
        }

        try
        {
            exiting?.Invoke();
        }
        catch
        {
            // Teardown must never throw.
        }

        _stopRequested = true;
        if (_gameThread.IsAlive && Thread.CurrentThread != _gameThread)
        {
            _ = _gameThread.Join(TimeSpan.FromSeconds(2));
        }

        _threadStartedGate.Dispose();
    }

    private void GameLoopEntry()
    {
        GameThreadId = Environment.CurrentManagedThreadId;
        _threadStartedGate.Set();

        var dueCallbacks = new List<Action>();

        while (!_stopRequested)
        {
            Interlocked.Increment(ref _currentTick);

            // 1. Drain all immediate game-thread work items queued via RunOnGameThreadAsync / TryEnqueue.
            while (_immediateQueue.TryDequeue(out var work))
            {
                try
                {
                    work();
                }
                catch
                {
                    // Individual work items handle their own exceptions inside BridgeHostCore.
                }
            }

            // 2. Drain any timed continuations whose positive delay has elapsed.
            var now = DateTime.UtcNow;
            dueCallbacks.Clear();
            lock (_delayedLock)
            {
                for (var i = _delayedQueue.Count - 1; i >= 0; i--)
                {
                    if (_delayedQueue[i].DueUtc <= now)
                    {
                        dueCallbacks.Add(_delayedQueue[i].Callback);
                        _delayedQueue.RemoveAt(i);
                    }
                }
            }

            foreach (var callback in dueCallbacks)
            {
                try
                {
                    callback();
                }
                catch
                {
                    // Keep game loop alive.
                }
            }

            // ~60 Hz engine frame cadence.
            Thread.Sleep(16);
        }
    }
}
