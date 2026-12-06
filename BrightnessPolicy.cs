namespace AutoCamBrightness;

internal sealed record BrightnessSnapshot(int Current, int[] Levels);

internal interface IBrightnessBackend : IDisposable
{
    string Name { get; }
    bool TryRead(out BrightnessSnapshot? snapshot, out string? error);
    bool TryWrite(int level, out string? error);
}

internal static class BrightnessPolicy
{
    // Some WMI providers complete InvokeMethod without output parameters.
    // Missing output is not verified success: the caller must still read back.
    internal static bool CanVerifyWmiWrite(object? status) =>
        status is null || status is uint value && value == 0;

    internal static int[] NormalizeLevels(IEnumerable<int> values) =>
        values.Where(v => v is >= 0 and <= 100).Distinct().Order().ToArray();

    internal static bool IsValid(BrightnessSnapshot? snapshot) =>
        snapshot is { Current: >= 0 and <= 100 } &&
        snapshot.Levels.Length > 0 && snapshot.Levels.Contains(snapshot.Current) &&
        snapshot.Levels.All(v => v is >= 0 and <= 100);

    internal static int NearestLevel(int target, int[] levels)
    {
        target = Math.Clamp(target, 0, 100);
        return levels.OrderBy(level => Math.Abs(level - target)).ThenBy(level => level).First();
    }

    internal static int[] Transition(int current, int target, int[] levels, bool smooth)
    {
        int final = NearestLevel(target, levels);
        if (current == final) return [];
        if (!smooth || Math.Abs(final - current) < 6) return [final];

        int steps = Math.Clamp(Math.Abs(final - current) / 5, 3, 10);
        var result = new List<int>();
        int previous = current;
        for (int i = 1; i <= steps; i++)
        {
            int next = i == steps ? final :
                NearestLevel((int)Math.Round(current + (final - current) * (double)i / steps), levels);
            if (next != previous)
            {
                result.Add(next);
                previous = next;
            }
        }
        return result.ToArray();
    }

    // Keep the same backend for the entire transaction, including readback.
    // Never write via another API after an attempt may have changed the panel.
    internal static bool TryApply(IBrightnessBackend backend, int requested, bool smooth,
        out int applied, out string? error, Action<int>? delay = null, Action? checkDeadline = null)
    {
        applied = -1;
        checkDeadline?.Invoke();
        if (!backend.TryRead(out var initial, out error) || !IsValid(initial))
        {
            error ??= "Invalid brightness readback or supported levels.";
            return false;
        }
        var snapshot = initial!;
        int target = NearestLevel(requested, snapshot.Levels);
        int[] steps = Transition(snapshot.Current, requested, snapshot.Levels, smooth);
        delay ??= Thread.Sleep;
        if (steps.Length == 0)
        {
            applied = snapshot.Current;
            error = null;
            return true;
        }

        for (int i = 0; i < steps.Length; i++)
        {
            int step = steps[i];
            checkDeadline?.Invoke();
            if (!backend.TryWrite(step, out error))
            {
                error ??= "Brightness write failed; the display state may have changed.";
                return false;
            }

            // Verify each step before issuing another write. A provider that
            // silently ignores or delays writes must not receive a blind burst.
            bool verified = false;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                checkDeadline?.Invoke();
                if (backend.TryRead(out var actual, out error) && IsValid(actual) && actual!.Current == step)
                {
                    verified = true;
                    break;
                }
                if (attempt < 4) delay(100);
            }
            if (!verified)
            {
                error = $"Requested supported brightness {step}% could not be verified; transition stopped.";
                return false;
            }
            if (i < steps.Length - 1) delay(100);
        }

        checkDeadline?.Invoke();
        applied = target;
        error = null;
        return true;
    }
}
