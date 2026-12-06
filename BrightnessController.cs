namespace AutoCamBrightness;

public static class BrightnessController
{
    private const string WriteGate = @"Local\AutoCamBrightness_BrightnessWrite";
    public static bool TryGetBrightness(out int currentBrightness, out string? error) =>
        TryGetBrightnessStatus(out currentBrightness, out _, out _, out error);

    internal static bool TryGetBrightnessStatus(out int currentBrightness, out string? backendName,
        out int[] levels, out string? error)
    {
        var reply = BrightnessWorker.Execute(false, 0, BrightnessTransitionMode.Instant, null);
        currentBrightness = reply.Applied;
        backendName = reply.Backend;
        levels = reply.Levels ?? [];
        error = reply.Error;
        return reply.Ok;
    }

    public static bool TrySetBrightness(int targetBrightness, int? currentBrightness, bool smooth, out string? error) =>
        TrySetBrightness(targetBrightness, currentBrightness, smooth, out _, out error);

    public static bool TrySetBrightness(int targetBrightness, int? currentBrightness, bool smooth,
        out int appliedBrightness, out string? error) =>
        TrySetBrightness(targetBrightness, currentBrightness, smooth ? BrightnessTransitionMode.Fast : BrightnessTransitionMode.Instant,
            out appliedBrightness, out error);

    public static bool TrySetBrightness(int targetBrightness, int? currentBrightness, BrightnessTransitionMode mode,
        out int appliedBrightness, out string? error)
    {
        var reply = BrightnessWorker.Execute(true, Math.Clamp(targetBrightness, 0, 100), mode, currentBrightness);
        appliedBrightness = reply.Applied;
        error = reply.Error;
        return reply.Ok;
    }

    internal static BrightnessReply ExecuteInWorker(BrightnessRequest request)
    {
        var deadline = new CameraDeadline(request.Deadline);
        deadline.ThrowIfExpired();
        if (CameraMeasurementGate.TryAcquire(out var lease, WriteGate) != CameraGateStatus.Acquired)
            return new(false, -1, null, null, "Another brightness operation is active or the lock is unavailable.");
        using (lease)
        {
            deadline.ThrowIfExpired();
            var status = WmiBrightnessBackend.Probe(out var wmi, out string? error, deadline.ThrowIfExpired);
            IBrightnessBackend? selected = wmi;
            if (status == WmiProbeStatus.Unsupported)
            {
                deadline.ThrowIfExpired();
                LegacyBrightnessBackend.TryOpen(out var legacy, out error, deadline.ThrowIfExpired);
                selected = legacy;
            }
            using var backend = selected;
            if (backend is null) return new(false, -1, null, null, error);
            deadline.ThrowIfExpired();
            if (!request.Write)
            {
                if (!backend.TryRead(out var snapshot, out error) || !BrightnessPolicy.IsValid(snapshot))
                    return new(false, -1, null, null, error ?? "Invalid brightness reading.");
                deadline.ThrowIfExpired();
                return new(true, snapshot!.Current, backend.Name, snapshot.Levels, null);
            }
            bool ok = BrightnessPolicy.TryApply(backend, request.Target, request.Mode, out int applied,
                out error, checkDeadline: deadline.ThrowIfExpired, expectedInitial: request.Expected);
            return new(ok, applied, backend.Name, null, error);
        }
    }
}
