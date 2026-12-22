namespace RetimeTool.Core.Model;

/// <summary>
/// The open project and its undo history. Undo belongs to a lane: the four videos are worked on one
/// at a time, and undoing a cut in one must not reach over and undo the last thing done in another.
/// The one edit that changes two lanes, moving a stretch from one to the other, leaves a half in each
/// history. Undoing either takes the other with it, as long as nothing was done there since.
/// </summary>
public sealed class EditSession
{
    /// <summary>Lanes are small records that share their parts, so this is a bound on tidiness, not memory.</summary>
    private const int Depth = 500;

    /// <summary>A lane to go back or forward to. Two halves of one edit have the same link; 0 is none.</summary>
    private readonly record struct Step(Lane Lane, int Link);

    private readonly LinkedList<Step>[] _undo = [new(), new(), new(), new()];
    private readonly Stack<Step>[] _redo = [new(), new(), new(), new()];
    private readonly string?[] _mergeKey = new string?[Lane.Count];

    private int _links;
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
            Remember(lane, new Step(current, 0));
        }

        _redo[lane].Clear();
        _mergeKey[lane] = mergeKey;
        Set(Project.WithLane(lane, next));
    }

    /// <summary>Replaces two lanes as one edit.</summary>
    public void ApplyBoth(int a, Lane nextA, int b, Lane nextB)
    {
        int link = ++_links;
        foreach (var (lane, next) in new[] { (a, nextA), (b, nextB) })
        {
            Remember(lane, new Step(Project.Lanes[lane], link));
            _redo[lane].Clear();
            _mergeKey[lane] = null;
            Set(Project.WithLane(lane, next));
        }
    }

    private void Remember(int lane, Step step)
    {
        _undo[lane].AddLast(step);
        if (_undo[lane].Count > Depth) _undo[lane].RemoveFirst();
    }

    /// <summary>The lane that Undo in this one would change too, or null.</summary>
    public int? UndoPartner(int lane) =>
        _undo[lane].Last?.Value.Link is > 0 and var link ? Other(lane, i => _undo[i].Last?.Value.Link == link) : null;

    /// <summary>The lane that Redo in this one would change too, or null.</summary>
    public int? RedoPartner(int lane) =>
        _redo[lane].TryPeek(out var step) && step.Link > 0 ? Other(lane, i => _redo[i].TryPeek(out var other) && other.Link == step.Link) : null;

    private static int? Other(int lane, Func<int, bool> matches)
    {
        for (int i = 0; i < Lane.Count; i++)
        {
            if (i != lane && matches(i)) return i;
        }

        return null;
    }

    public void EndMerge(int lane) => _mergeKey[lane] = null;

    public bool Undo(int lane)
    {
        if (_undo[lane].Count == 0) return false;
        if (UndoPartner(lane) is { } partner) Back(partner);
        Back(lane);
        return true;

        void Back(int i)
        {
            var step = _undo[i].Last!.Value;
            _undo[i].RemoveLast();
            _redo[i].Push(step with { Lane = Project.Lanes[i] });
            _mergeKey[i] = null;
            Set(Project.WithLane(i, step.Lane));
        }
    }

    public bool Redo(int lane)
    {
        if (_redo[lane].Count == 0) return false;
        if (RedoPartner(lane) is { } partner) Forward(partner);
        Forward(lane);
        return true;

        void Forward(int i)
        {
            var step = _redo[i].Pop();
            _undo[i].AddLast(step with { Lane = Project.Lanes[i] });
            _mergeKey[i] = null;
            Set(Project.WithLane(i, step.Lane));
        }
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
