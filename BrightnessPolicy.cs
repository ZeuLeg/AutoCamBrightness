namespace AutoCamBrightness;

public enum BrightnessTransitionMode { Instant, Fast, Natural, Subtle }
internal readonly record struct BrightnessStep(int Level, int AtMs);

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

    internal static int Duration(int from, int to, BrightnessTransitionMode mode)
    {
        int difference = Math.Abs(to - from);
        if (difference == 0 || mode is BrightnessTransitionMode.Instant or BrightnessTransitionMode.Fast)
            return 0;
        // Dimming is deliberately slower. The time is a target, not a guarantee.
        return mode == BrightnessTransitionMode.Subtle
            ? Math.Clamp(difference * (to < from ? 1200 : 900), 15000, 30000)
            : Math.Clamp(difference * (to < from ? 700 : 450), 5000, 20000);
    }

    internal static BrightnessStep[] Plan(int from, int target, int[] levels, BrightnessTransitionMode mode)
    {
        int final = NearestLevel(target, levels);
        int duration = Duration(from, final, mode);
        if (duration == 0) return Transition(from, final, levels, mode == BrightnessTransitionMode.Fast)
            .Select((level, i) => new BrightnessStep(level, i * 100)).ToArray();

        // Smoothstep sampling and quantization to actual supported hardware levels.
        int count = (duration + 249) / 250;
        var steps = new List<BrightnessStep>();
        int previous = from;
        for (int i = 1; i <= count; i++)
        {
            double t = (double)i / count;
            double ease = t * t * (3 - 2 * t);
            int level = NearestLevel((int)Math.Round(from + (final - from) * ease), levels);
            if (level == previous) continue;
            steps.Add(new(level, (int)Math.Round(t * duration)));
            previous = level;
        }
        return steps.ToArray();
    }

    // Keep the same backend for the entire transaction, including readback.
    // Never write via another API after an attempt may have changed the panel.
    internal static bool TryApply(IBrightnessBackend backend, int requested, bool smooth,
        out int applied, out string? error, Action<int>? delay = null, Action? checkDeadline = null) =>
        TryApply(backend, requested, smooth ? BrightnessTransitionMode.Fast : BrightnessTransitionMode.Instant,
            out applied, out error, delay, checkDeadline);

    internal static bool TryApply(IBrightnessBackend backend, int requested, BrightnessTransitionMode mode,
        out int applied, out string? error, Action<int>? delay = null,
        Action? checkDeadline = null, int? expectedInitial = null, int maximumTarget = 100)
    {
        applied = -1;
        checkDeadline?.Invoke();
        if (!backend.TryRead(out var initial, out error) || !IsValid(initial))
        {
            error ??= "Invalid brightness readback or supported levels.";
            return false;
        }
        var snapshot = initial!;
        if (expectedInitial is int expected && snapshot.Current != expected)
        {
            error = "Brightness changed after measurement; adjustment cancelled.";
            return false;
        }
        int[] allowedTargets = snapshot.Levels.Where(v => v <= maximumTarget).ToArray();
        if (allowedTargets.Length == 0)
        {
            error = "No supported brightness level within the power limit.";
            return false;
        }
        int target = NearestLevel(Math.Min(requested, maximumTarget), allowedTargets);
        // Descending from above the ceiling may pass through higher levels,
        // but never increases towards them.
        var steps = Plan(snapshot.Current, target, snapshot.Levels, mode);
        bool gradual = mode is BrightnessTransitionMode.Natural or BrightnessTransitionMode.Subtle;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int previous = snapshot.Current;
        delay ??= Thread.Sleep;
        if (steps.Length == 0)
        {
            applied = snapshot.Current;
            error = null;
            return true;
        }

        for (int i = 0; i < steps.Length; i++)
        {
            int step = steps[i].Level;
            checkDeadline?.Invoke();
            if (gradual)
            {
                int wait = Math.Max(0, steps[i].AtMs - (int)clock.ElapsedMilliseconds);
                if (wait > 0) delay(wait);
                checkDeadline?.Invoke();
                if (!backend.TryRead(out var before, out error) || !IsValid(before) || before!.Current != previous)
                {
                    error ??= "Brightness changed outside this transition; adjustment cancelled.";
                    return false;
                }
            }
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
            previous = step;
            if (i < steps.Length - 1) delay(100);
        }

        checkDeadline?.Invoke();
        applied = target;
        error = null;
        return true;
    }
}
