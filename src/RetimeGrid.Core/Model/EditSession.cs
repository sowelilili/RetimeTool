namespace RetimeGrid.Core.Model;

/// <summary>
/// The open project and its undo history. Undo belongs to a lane: the four videos are worked on one
/// at a time, and undoing a cut in one must not reach over and undo the last thing done in another.
/// </summary>
public sealed class EditSession
{
    /// <summary>Lanes are small records that share their parts, so this is a bound on tidiness, not memory.</summary>
    private const int Depth = 500;

    private readonly LinkedList<Lane>[] _undo = [new(), new(), new(), new()];
    private readonly Stack<Lane>[] _redo = [new(), new(), new(), new()];
    private readonly string?[] _mergeKey = new string?[Lane.Count];

    private Project _saved;

    public EditSession(Project? project = null)
    {
        Project = _saved = project ?? new Project();
    }

    public Project Project { get; private set; }

    /// <summary>Counts every change, for whoever caches something worked out from the project.</summary>
    public int Version { get; private set; }

    public bool IsDirty => Project != _saved;

    public Lane this[int lane] => Project.Lanes[lane];

    public bool CanUndo(int lane) => _undo[lane].Count > 0;

    public bool CanRedo(int lane) => _redo[lane].Count > 0;

    /// <summary>
    /// Replaces a lane and remembers the old one. Consecutive edits with the same
    /// <paramref name="mergeKey"/> (one drag of a slider) undo as one; <see cref="EndMerge"/> ends the run.
    /// </summary>
    public void Apply(int lane, Lane next, string? mergeKey = null)
    {
        var current = Project.Lanes[lane];
        if (current == next) return;

        bool merge = mergeKey is not null && mergeKey == _mergeKey[lane] && _undo[lane].Count > 0;
        if (!merge)
        {
            _undo[lane].AddLast(current);
            if (_undo[lane].Count > Depth) _undo[lane].RemoveFirst();
        }

        _redo[lane].Clear();
        _mergeKey[lane] = mergeKey;
        Set(Project.WithLane(lane, next));
    }

    public void EndMerge(int lane) => _mergeKey[lane] = null;

    public bool Undo(int lane)
    {
        if (_undo[lane].Last is not { } previous) return false;
        _undo[lane].RemoveLast();
        _redo[lane].Push(Project.Lanes[lane]);
        _mergeKey[lane] = null;
        Set(Project.WithLane(lane, previous.Value));
        return true;
    }

    public bool Redo(int lane)
    {
        if (!_redo[lane].TryPop(out var next)) return false;
        _undo[lane].AddLast(Project.Lanes[lane]);
        _mergeKey[lane] = null;
        Set(Project.WithLane(lane, next));
        return true;
    }

    /// <summary>Exchanges two lanes together with their histories, so undo still belongs to the video.</summary>
    public void Swap(int a, int b)
    {
        if (a == b) return;
        var (first, second) = (Project.Lanes[a], Project.Lanes[b]);
        Set(Project.WithLane(a, second).WithLane(b, first));
        (_undo[a], _undo[b]) = (_undo[b], _undo[a]);
        (_redo[a], _redo[b]) = (_redo[b], _redo[a]);
        (_mergeKey[a], _mergeKey[b]) = (null, null);
    }

    /// <summary>The export dialog's choices are saved with the project but are not an edit to undo.</summary>
    public void SetExport(Export.ExportSettings settings)
    {
        if (settings != Project.Export) Set(Project with { Export = settings });
    }

    /// <summary>Opens another project: nothing done before it can be undone into it.</summary>
    public void Load(Project project, bool asSaved = true)
    {
        for (int i = 0; i < Lane.Count; i++)
        {
            _undo[i].Clear();
            _redo[i].Clear();
            _mergeKey[i] = null;
        }

        if (asSaved) _saved = project;
        Set(project);
    }

    public void MarkSaved() => _saved = Project;

    private void Set(Project project)
    {
        Project = project;
        Version++;
    }
}
