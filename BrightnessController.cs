namespace AutoCamBrightness;

public static class BrightnessController
{
    private const string WriteGate = @"Local\AutoCamBrightness_BrightnessWrite";

    private static IBrightnessBackend? OpenBackend(out string? error)
    {
        var status = WmiBrightnessBackend.Probe(out var wmi, out error);
        if (status == WmiProbeStatus.Available) return wmi;
        // An ambiguous or failed WMI query is not proof that WMI is absent.
        if (status != WmiProbeStatus.Unsupported) return null;
        return LegacyBrightnessBackend.TryOpen(out var legacy, out error) ? legacy : null;
    }

    public static bool TryGetBrightness(out int currentBrightness, out string? error) =>
        TryGetBrightnessStatus(out currentBrightness, out _, out _, out error);

    internal static bool TryGetBrightnessStatus(out int currentBrightness, out string? backendName,
        out int[] levels, out string? error)
    {
        currentBrightness = -1;
        backendName = null;
        levels = [];
        using var backend = OpenBackend(out error);
        if (backend is null || !backend.TryRead(out var snapshot, out error) || !BrightnessPolicy.IsValid(snapshot))
        {
            error ??= "No verified screen brightness reading.";
            return false;
        }
        currentBrightness = snapshot!.Current;
        backendName = backend.Name;
        levels = snapshot.Levels;
        return true;
    }

    // Keep the existing call signature for manual slider callers.
    public static bool TrySetBrightness(int targetBrightness, int? currentBrightness, bool smooth, out string? error) =>
        TrySetBrightness(targetBrightness, currentBrightness, smooth, out _, out error);

    public static bool TrySetBrightness(int targetBrightness, int? currentBrightness, bool smooth,
        out int appliedBrightness, out string? error)
    {
        appliedBrightness = -1;
        // Never trust a cached pre-measurement brightness for a write.
        // Re-read the active panel after taking the shared write lock.
        if (CameraMeasurementGate.TryAcquire(out var lease, WriteGate) != CameraGateStatus.Acquired)
        {
            error = I18n.T("Another brightness operation is active or the lock is unavailable.",
                "Başka bir parlaklık işlemi sürüyor veya kilit kullanılamıyor.");
            return false;
        }
        using (lease)
        using (var backend = OpenBackend(out error))
        {
            if (backend is null) return false;
            return BrightnessPolicy.TryApply(backend, targetBrightness, smooth, out appliedBrightness, out error);
        }
    }
}
