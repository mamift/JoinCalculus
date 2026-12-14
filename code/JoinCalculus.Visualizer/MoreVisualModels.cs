using ZsK.Joins;

namespace JoinCalculus.Visualizer;

public sealed class VisualJoinMany
{
    private readonly SyncMethod _join;

    public VisualJoinMany(int requiredCallers)
    {
        var joiner = new Joiner();
        _join = joiner.NewSyncMethod(Join);
        (requiredCallers * _join).Do(() => Matched?.Invoke());
    }

    public event Action? Matched;

    public void Join()
    {
        _join.Invoked();
    }
}

public sealed class VisualWaitForMany
{
    private readonly SyncMethod _wait;
    private readonly AsyncMethod _signal;

    public VisualWaitForMany(int requiredSignals)
    {
        var joiner = new Joiner();
        _wait = joiner.NewSyncMethod(Wait);
        _signal = joiner.NewAsyncMethod(Signal);
        (_wait & requiredSignals * _signal).Do(() => Matched?.Invoke());
    }

    public event Action? Matched;

    public void Wait()
    {
        _wait.Invoked();
    }

    public @async Signal()
    {
        return _signal.Invoked();
    }
}

public enum LockStateKind
{
    Idle,
    Readers,
    Writer,
    Draining
}

public sealed record LockStateSnapshot(LockStateKind Kind, int Count, string Description);

public sealed class VisualReaderWriterLock
{
    private readonly bool _fair;
    private readonly Joiner _joiner = new();
    private readonly SyncMethod _getWriter;
    private readonly SyncMethod _releaseWriter;
    private readonly SyncMethod _getReader;
    private readonly SyncMethod _releaseReader;
    private readonly AsyncMethod _idle;
    private readonly AsyncMethod _readers;
    private readonly AsyncMethod _writer;
    private readonly AsyncMethod? _fewerReaders;
    private readonly SyncMethod? _zeroReader;
    private readonly AsyncMethod? _idleWriter;

    public VisualReaderWriterLock(bool fair)
    {
        _fair = fair;
        _getWriter = _joiner.NewSyncMethod(GetWriter);
        _releaseWriter = _joiner.NewSyncMethod(ReleaseWriter);
        _getReader = _joiner.NewSyncMethod(GetReader);
        _releaseReader = _joiner.NewSyncMethod(ReleaseReader);
        _idle = _joiner.NewAsyncMethod(Idle);
        _readers = _joiner.NewAsyncMethod<int>(Readers);
        _writer = _joiner.NewAsyncMethod(Writer);

        if (_fair)
        {
            _fewerReaders = _joiner.NewAsyncMethod<int>(FewerReaders);
            _zeroReader = _joiner.NewSyncMethod(ZeroReader);
            _idleWriter = _joiner.NewAsyncMethod(IdleWriter);
            RegisterFairChords();
        }
        else
        {
            RegisterReaderWriterChords();
        }

        Idle();
    }

    public event Action<LockStateSnapshot>? Transitioned;

    public void GetWriter()
    {
        _getWriter.Invoked();
    }

    public void ReleaseWriter()
    {
        _releaseWriter.Invoked();
    }

    public void GetReader()
    {
        _getReader.Invoked();
    }

    public void ReleaseReader()
    {
        _releaseReader.Invoked();
    }

    private void RegisterReaderWriterChords()
    {
        (_getWriter & _idle).Do(() =>
        {
            Writer();
            Raise(LockStateKind.Writer, 0, "Writer acquired");
        });

        (_releaseWriter & _writer).Do(() =>
        {
            Idle();
            Raise(LockStateKind.Idle, 0, "Writer released");
        });

        (_getReader & _idle).Do(() =>
        {
            Readers(1);
            Raise(LockStateKind.Readers, 1, "First reader acquired");
        });

        (_getReader & _readers).Do((int count) =>
        {
            Readers(count + 1);
            Raise(LockStateKind.Readers, count + 1, "Another reader acquired");
        });

        (_releaseReader & _readers).Do((int count) =>
        {
            if (count == 1)
            {
                Idle();
                Raise(LockStateKind.Idle, 0, "Last reader released");
            }
            else
            {
                Readers(count - 1);
                Raise(LockStateKind.Readers, count - 1, "One reader released");
            }
        });
    }

    private void RegisterFairChords()
    {
        (_getWriter & _idle).Do(() =>
        {
            Writer();
            Raise(LockStateKind.Writer, 0, "Writer acquired immediately");
        });

        (_releaseWriter & _writer).Do(() =>
        {
            Idle();
            Raise(LockStateKind.Idle, 0, "Writer released");
        });

        (_getReader & _idle).Do(() =>
        {
            Readers(1);
            Raise(LockStateKind.Readers, 1, "First reader acquired");
        });

        (_getReader & _readers).Do((int count) =>
        {
            Readers(count + 1);
            Raise(LockStateKind.Readers, count + 1, "Another reader acquired");
        });

        (_releaseReader & _readers).Do((int count) =>
        {
            if (count == 1)
            {
                Idle();
                Raise(LockStateKind.Idle, 0, "Last reader released");
            }
            else
            {
                Readers(count - 1);
                Raise(LockStateKind.Readers, count - 1, "One reader released");
            }
        });

        (_getWriter & _readers).Do((int count) =>
        {
            Raise(LockStateKind.Draining, count, "Writer waiting; new readers are blocked");
            FewerReaders(count);
            ZeroReader();
        });

        (_zeroReader! & _idleWriter!).Do(() =>
        {
            Writer();
            Raise(LockStateKind.Writer, 0, "Waiting writer acquired after the readers drained");
        });

        (_releaseReader & _fewerReaders!).Do((int count) =>
        {
            if (count == 1)
            {
                IdleWriter();
                Raise(LockStateKind.Draining, 0, "Last reader released; writer is now eligible");
            }
            else
            {
                FewerReaders(count - 1);
                Raise(LockStateKind.Draining, count - 1, "Reader drained while writer waited");
            }
        });
    }

    private @async Idle()
    {
        return _idle.Invoked();
    }

    private @async Readers(int count)
    {
        return _readers.Invoked(count);
    }

    private @async Writer()
    {
        return _writer.Invoked();
    }

    private @async FewerReaders(int count)
    {
        return _fewerReaders!.Invoked(count);
    }

    private void ZeroReader()
    {
        _zeroReader!.Invoked();
    }

    private @async IdleWriter()
    {
        return _idleWriter!.Invoked();
    }

    private void Raise(LockStateKind kind, int count, string description)
    {
        Transitioned?.Invoke(new LockStateSnapshot(kind, count, description));
    }
}
