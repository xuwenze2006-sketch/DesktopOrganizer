namespace DesktopOrganizer;

// The STA owns its Shell operations and recovery marker. The UI only changes the
// requested state; it never takes a lock held across an Explorer or disk call.
internal sealed class NativeIconGuard(
    Func<Func<bool>, bool> hide, Func<bool> restore, Action writeMarker,
    Action deleteMarker, Action<Exception> reportError)
{
    private readonly object _gate = new();
    private Thread? _worker;
    private TaskCompletionSource? _pending;
    private bool _wantHidden;
    private bool _stopped;
    private bool _ownsHide;
    private long _revision;

    internal Task EnsureHiddenAsync() => Request(hidden: true);
    internal Task RestoreAsync(bool recoverPreviousSession = false) =>
        Request(hidden: false, recoverPreviousSession: recoverPreviousSession);
    internal Task StopAsync() => Request(hidden: false, stop: true);
    internal bool HasRecoveryMarker => Volatile.Read(ref _ownsHide);

    private Task Request(bool hidden, bool recoverPreviousSession = false, bool stop = false)
    {
        lock (_gate)
        {
            if (_stopped)
                return _pending?.Task ?? Task.CompletedTask;
            if (_wantHidden != hidden)
                _revision++;
            _wantHidden = hidden;
            _stopped = stop;
            if (recoverPreviousSession)
                Volatile.Write(ref _ownsHide, true);

            if (_pending != null)
                return _pending.Task;
            if (!hidden && !HasRecoveryMarker)
            {
                Monitor.Pulse(_gate); // wake an idle STA on shutdown
                return Task.CompletedTask;
            }

            _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_worker == null)
            {
                _worker = new Thread(Run) { IsBackground = true, Name = "Desktop icon guard" };
                _worker.SetApartmentState(ApartmentState.STA);
                _worker.Start();
            }
            Monitor.Pulse(_gate);
            return _pending.Task;
        }
    }

    private void Run()
    {
        while (true)
        {
            long revision;
            bool hidden;
            lock (_gate)
            {
                while (_pending == null && !_stopped)
                    Monitor.Wait(_gate);
                if (_pending == null)
                    return;
                revision = _revision;
                hidden = _wantHidden;
            }

            try
            {
                if (hidden)
                {
                    bool previouslyOwned = HasRecoveryMarker;
                    bool changed = hide(() => PrepareHide(revision));
                    if (!changed && !previouslyOwned && HasRecoveryMarker)
                        ClearOwnership(); // first write cancelled or declined by Explorer
                }
                else if (HasRecoveryMarker && restore())
                {
                    ClearOwnership();
                }
            }
            catch (Exception error)
            {
                reportError(error);
            }

            lock (_gate)
            {
                // If the user paused during a native write, restore on this same STA
                // before completing either request. Repeated ticks share one pass.
                if (_revision == revision)
                {
                    _pending!.SetResult();
                    _pending = null;
                }
            }
        }
    }

    private bool PrepareHide(long revision)
    {
        if (!ShouldHide(revision))
            return false;
        if (!HasRecoveryMarker)
        {
            // Only called after observing visible icons. Keep proof of our intent
            // even if Explorer never returns from the following native write.
            writeMarker();
            Volatile.Write(ref _ownsHide, true);
        }
        return ShouldHide(revision);
    }

    private void ClearOwnership()
    {
        deleteMarker();
        Volatile.Write(ref _ownsHide, false);
    }

    private bool ShouldHide(long revision)
    {
        lock (_gate)
            return _wantHidden && _revision == revision;
    }
}
