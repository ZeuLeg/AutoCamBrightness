using System.Text.RegularExpressions;

namespace AutoCamBrightness;

internal sealed record CameraCandidate(int Index, string Name, bool? HardwareSource, string? Enumerator);

internal enum CameraSelectionStatus
{
    Selected,
    NoSafeAutomaticCamera,
    MultipleAutomaticCameras,
    FilterNotFound,
    AmbiguousFilter
}

internal static class CameraSelection
{
    // A nonzero Media Foundation hardware flag alone is insufficient: kernel-mode
    // virtual capture drivers can advertise it too. Require independent PnP evidence.
    private static readonly HashSet<string> PhysicalEnumerators = new(StringComparer.OrdinalIgnoreCase)
    {
        "USB", "PCI", "ACPI", "I2C", "SPI", "SD", "1394"
    };

    private static readonly string[] VirtualNameHints =
    [
        "virtual", "droidcam", "obs", "nvidia broadcast", "manycam",
        "snap camera", "xsplit vcam", "iriun", "epoccam"
    ];

    private static readonly string[] IntegratedNameHints =
    [
        "integrated", "built-in", "built in", "internal", "dahili"
    ];

    internal static (CameraSelectionStatus Status, CameraCandidate? Camera) Select(
        IReadOnlyList<CameraCandidate> cameras, string? filter)
    {
        if (!string.IsNullOrWhiteSpace(filter))
        {
            filter = filter.Trim();
            var exact = cameras.Where(c => c.Name.Equals(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (exact.Length == 1) return (CameraSelectionStatus.Selected, exact[0]);
            if (exact.Length > 1) return (CameraSelectionStatus.AmbiguousFilter, null);

            var partial = cameras.Where(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            return partial.Length switch
            {
                1 => (CameraSelectionStatus.Selected, partial[0]),
                0 => (CameraSelectionStatus.FilterNotFound, null),
                _ => (CameraSelectionStatus.AmbiguousFilter, null)
            };
        }

        var eligible = cameras.Where(IsSafeAutomaticCandidate).ToArray();
        if (eligible.Length == 0) return (CameraSelectionStatus.NoSafeAutomaticCamera, null);
        if (eligible.Length == 1) return (CameraSelectionStatus.Selected, eligible[0]);

        // Only prefer a built-in-looking device if it is the unique eligible match.
        var integrated = eligible.Where(c => IntegratedNameHints.Any(h =>
            c.Name.Contains(h, StringComparison.OrdinalIgnoreCase))).ToArray();
        return integrated.Length == 1
            ? (CameraSelectionStatus.Selected, integrated[0])
            : (CameraSelectionStatus.MultipleAutomaticCameras, null);
    }

    private static bool IsSafeAutomaticCandidate(CameraCandidate camera)
    {
        if (camera.HardwareSource == false || camera.Enumerator is null ||
            !PhysicalEnumerators.Contains(camera.Enumerator) ||
            string.IsNullOrWhiteSpace(camera.Name) ||
            camera.Name.StartsWith("Camera #", StringComparison.Ordinal))
            return false;

        // Friendly names are a supplementary safeguard, not the evidence of hardware.
        return !VirtualNameHints.Any(h => camera.Name.Contains(h, StringComparison.OrdinalIgnoreCase)) &&
               !camera.Name.Contains("infrared", StringComparison.OrdinalIgnoreCase) &&
               !camera.Name.Contains("ircamera", StringComparison.OrdinalIgnoreCase) &&
               !Regex.IsMatch(camera.Name, @"\bIR\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
