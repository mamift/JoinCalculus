using ZsK.Joins;

namespace JoinCalculus.Visualizer;

public sealed class VisualJoinAsyncBuffer
{
    private readonly Joiner _joiner;
    private readonly SyncMethod _get;
    private readonly AsyncMethod _put;

    public VisualJoinAsyncBuffer()
    {
        _joiner = new Joiner();
        _get = _joiner.NewSyncMethod<int>(Get);
        _put = _joiner.NewAsyncMethod<int>(Put);

        (_get & _put).Do((int value) =>
        {
            Matched?.Invoke(value);
            return value;
        });
    }

    public event Action<int>? Matched;

    public @async Put(int value)
    {
        return _put.Invoked(value);
    }

    public int Get()
    {
        return _get.Invoked<int>();
    }
}
