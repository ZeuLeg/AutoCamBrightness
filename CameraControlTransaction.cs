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

    private readonly List<Entry> _journal = [];

    internal CameraControlApplyStatus TryApply(string name, Func<CameraControlState?> read,
        Func<CameraControlState, bool> write, CameraControlState target, int min, int max,
        Action? beforeWrite = null)
    {
        var original = read();
        if (original is not { IsValid: true } snapshot ||
            snapshot.Value < min || snapshot.Value > max ||
            !target.IsValid || target.Value < min || target.Value > max)
            return CameraControlApplyStatus.Unavailable;

        if (target.Matches(snapshot)) return CameraControlApplyStatus.Applied;

        beforeWrite?.Invoke();

        // Journal before Set: even a failed driver call may have changed state.
        _journal.Add(new Entry(name, snapshot, read, write));
        return write(target) && target.Matches(read())
            ? CameraControlApplyStatus.Applied
            : CameraControlApplyStatus.Failed;
    }

    internal CameraControlRestoreResult Restore()
    {
        var failed = new List<string>();
        int verified = 0;
        for (int i = _journal.Count - 1; i >= 0; i--)
        {
            Entry entry = _journal[i];
            bool restored = false;
            // One bounded retry for transient driver failures. Always attempt
            // remaining entries even if one property cannot be restored.
            for (int attempt = 0; attempt < 2 && !restored; attempt++)
            {
                try
                {
                    restored = entry.Write(entry.Original) && entry.Original.Matches(entry.Read());
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Report as unverified; the other controls still need cleanup.
                    restored = false;
                }
            }
            if (restored) verified++;
            else failed.Add(entry.Name);
        }
        _journal.Clear();
        return new CameraControlRestoreResult(verified, failed);
    }
}
