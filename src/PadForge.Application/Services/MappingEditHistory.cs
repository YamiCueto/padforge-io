using PadForge.Domain;

namespace PadForge.Application.Services;

public sealed class MappingEditHistory
{
    private readonly List<MappingProfile> _undoStack = [];
    private readonly List<MappingProfile> _redoStack = [];
    private readonly int _maxDepth;

    public MappingEditHistory(MappingProfile initial, int maxDepth = 50)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDepth, 1);
        Current = initial;
        _maxDepth = maxDepth;
    }

    public MappingProfile Current { get; private set; }

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public void Commit(MappingProfile next)
    {
        ArgumentNullException.ThrowIfNull(next);

        _undoStack.Add(Current);
        if (_undoStack.Count > _maxDepth)
        {
            _undoStack.RemoveAt(0);
        }

        _redoStack.Clear();
        Current = next;
    }

    public MappingProfile Undo()
    {
        if (!CanUndo)
        {
            return Current;
        }

        _redoStack.Add(Current);
        var lastIndex = _undoStack.Count - 1;
        Current = _undoStack[lastIndex];
        _undoStack.RemoveAt(lastIndex);
        return Current;
    }

    public MappingProfile Redo()
    {
        if (!CanRedo)
        {
            return Current;
        }

        _undoStack.Add(Current);
        var lastIndex = _redoStack.Count - 1;
        Current = _redoStack[lastIndex];
        _redoStack.RemoveAt(lastIndex);
        return Current;
    }

    public void Reset(MappingProfile baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        _undoStack.Clear();
        _redoStack.Clear();
        Current = baseline;
    }
}
