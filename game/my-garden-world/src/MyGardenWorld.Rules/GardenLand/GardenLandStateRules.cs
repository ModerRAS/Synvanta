namespace MyGardenWorld.Rules.GardenLand;

/// <summary>One already-decoded land row. State null represents a missing/null field; NextTimeUnixMs null represents missing or unparsable time.</summary>
public sealed record GardenLandInputRow(long LandId, long? State, long? NextTimeUnixMs = null);

public sealed record GardenLandStateRow(long LandId, long State, long? NextTimeUnixMs, bool Mature, bool Empty);

public sealed record GardenLandSummary(
    bool Evaluated,
    string? Error,
    IReadOnlyList<GardenLandStateRow> Rows,
    IReadOnlyList<long> MatureLandIds,
    IReadOnlyList<long> EmptyLandIds,
    IReadOnlyList<long> GrowingLandIds)
{
    public int Total => Rows.Count;
}

/// <summary>Pure L-01/L-02 classification over decoded numeric rows. It does not parse JSON/ISO text, read clocks or files, or send land actions.</summary>
public static class GardenLandStateRules
{
    public const long GrowingState = 1;
    public const long TimedState = 2;
    public const long MatureState = 3;

    public static GardenLandSummary Summarize(IReadOnlyCollection<GardenLandInputRow>? rows, long nowUnixMs)
    {
        if (rows is null) return Failed("garden-land-rows-unknown");
        if (nowUnixMs <= 0) return Failed("garden-land-clock-invalid");
        var ids = new HashSet<long>();
        var ordered = new List<GardenLandInputRow>();
        foreach (var row in rows)
        {
            if (row is null || row.LandId <= 0 || !ids.Add(row.LandId) || row.State is < 0 || row.State == TimedState && row.NextTimeUnixMs is < 0)
                return Failed("garden-land-row-invalid");
            ordered.Add(row);
        }
        ordered.Sort(static (left, right) => left.LandId.CompareTo(right.LandId));
        var output = new List<GardenLandStateRow>(ordered.Count);
        var mature = new List<long>(); var empty = new List<long>(); var growing = new List<long>();
        foreach (var row in ordered)
        {
            var isEmpty = row.State is null or 0;
            var isMature = row.State == MatureState || row.State == TimedState && row.NextTimeUnixMs is { } due && due <= nowUnixMs;
            var state = row.State ?? 0;
            output.Add(new(row.LandId, state, row.NextTimeUnixMs, isMature, isEmpty));
            if (isMature) mature.Add(row.LandId); else if (isEmpty) empty.Add(row.LandId); else growing.Add(row.LandId);
        }
        return new(true, null, output, mature, empty, growing);
    }

    private static GardenLandSummary Failed(string error) => new(false, error, [], [], [], []);
}
