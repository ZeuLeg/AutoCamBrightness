namespace AutoCamBrightness;

internal readonly record struct CameraControlState(int Value, int Mode)
{
    internal const int Auto = 1;
    internal const int Manual = 2;
    internal bool IsValid => Mode is Auto or Manual;

    // Auto exposure/gain/white balance may legitimately change their value.
    internal bool Matches(CameraControlState? observed) =>
        observed is { } state && state.Mode == Mode && (Mode == Auto || state.Value == Value);
}

internal enum CameraControlApplyStatus { Unavailable, Applied, Failed }

internal sealed record CameraControlRestoreResult(int VerifiedCount, IReadOnlyList<string> FailedControls);

internal sealed class CameraControlTransaction
{
    private sealed record Entry(string Name, CameraControlState Original,
        Func<CameraControlState?> Read, Func<CameraControlState, bool> Write);

    private readonly List<Entry> _captured = [];
    private readonly HashSet<string> _journal = new(StringComparer.Ordinal);

    internal bool Capture(string name, Func<CameraControlState?> read,
        Func<CameraControlState, bool> write, int min, int max)
    {
        if (_captured.Any(e => e.Name == name)) throw new InvalidOperationException("Duplicate camera control.");
        var original = read();
        if (original is not { IsValid: true } snapshot || snapshot.Value < min || snapshot.Value > max)
            return false;
        _captured.Add(new(name, snapshot, read, write));
        return true;
    }

    internal CameraControlApplyStatus ApplyCaptured(string name, CameraControlState target, Action? beforeWrite = null)
    {
        var entry = _captured.Find(e => e.Name == name);
        if (entry is null || !target.IsValid) return CameraControlApplyStatus.Unavailable;
        if (target.Matches(entry.Read())) return CameraControlApplyStatus.Applied;
        beforeWrite?.Invoke();
        _journal.Add(name);
        return entry.Write(target) && target.Matches(entry.Read())
            ? CameraControlApplyStatus.Applied : CameraControlApplyStatus.Failed;
    }

    // Compatibility helper for isolated single-control transactions.
    internal CameraControlApplyStatus TryApply(string name, Func<CameraControlState?> read,
        Func<CameraControlState, bool> write, CameraControlState target, int min, int max,
        Action? beforeWrite = null)
    {
        if (!target.IsValid || target.Value < min || target.Value > max ||
            !Capture(name, read, write, min, max)) return CameraControlApplyStatus.Unavailable;
        return ApplyCaptured(name, target, beforeWrite);
    }

    internal CameraControlRestoreResult Restore()
    {
        if (_journal.Count == 0) { _captured.Clear(); return new(0, []); }
        var attempted = new HashSet<string>(_journal, StringComparer.Ordinal);
        var failed = new HashSet<string>(StringComparer.Ordinal);
        bool Matches(Entry e)
        {
            try { return e.Original.Matches(e.Read()); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }
        bool RestoreEntry(Entry e)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try { if (e.Write(e.Original) && Matches(e)) return true; }
                catch (Exception ex) when (ex is not OutOfMemoryException) { }
            }
            return false;
        }

        // Restore explicitly mutated controls and any captured controls altered
        // indirectly by the driver, in reverse capture order.
        for (int i = _captured.Count - 1; i >= 0; i--)
        {
            var e = _captured[i];
            if (!_journal.Contains(e.Name) && Matches(e)) continue;
            attempted.Add(e.Name);
            if (!RestoreEntry(e)) failed.Add(e.Name);
        }
        // A later restore can disturb an earlier one. Verify the complete
        // captured set again; repair only newly disturbed controls once.
        for (int i = _captured.Count - 1; i >= 0; i--)
        {
            var e = _captured[i];
            if (failed.Contains(e.Name) || Matches(e)) continue;
            attempted.Add(e.Name);
            if (!RestoreEntry(e)) failed.Add(e.Name);
        }
        // Final read-only verification: do not claim success on a coupled
        // driver that cannot simultaneously hold the original values.
        foreach (var e in _captured)
            if (!Matches(e)) failed.Add(e.Name);
        int verified = attempted.Count(name => !failed.Contains(name));
        var names = _captured.AsEnumerable().Reverse().Where(e => failed.Contains(e.Name)).Select(e => e.Name).ToArray();
        _captured.Clear();
        _journal.Clear();
        return new(verified, names);
    }
}
