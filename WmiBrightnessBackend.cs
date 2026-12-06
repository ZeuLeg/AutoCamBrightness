using System.Management;
using System.Runtime.InteropServices;

namespace AutoCamBrightness;

internal enum WmiProbeStatus { Available, Unsupported, Unsafe }

internal sealed class WmiBrightnessBackend : IBrightnessBackend
{
    private const string Namespace = @"root\WMI";
    private readonly string _instance;
    private readonly Action? _checkDeadline;
    public string Name => "WMI";
    private WmiBrightnessBackend(string instance, Action? checkDeadline) => (_instance, _checkDeadline) = (instance, checkDeadline);

    private static bool ExpectedException(Exception ex) =>
        ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException;

    private static bool Unsupported(Exception ex) => ex is ManagementException m &&
        m.ErrorCode is ManagementStatus.InvalidNamespace or ManagementStatus.InvalidClass or ManagementStatus.NotSupported;

    private static List<(string Instance, BrightnessSnapshot Snapshot)> ReadActive()
    {
        using var searcher = new ManagementObjectSearcher(Namespace,
            "SELECT InstanceName, CurrentBrightness, Level FROM WmiMonitorBrightness WHERE Active = TRUE");
        using var rows = searcher.Get();
        var result = new List<(string, BrightnessSnapshot)>();
        foreach (ManagementObject row in rows)
        {
            using (row)
            {
                if (row["InstanceName"] is not string instance || string.IsNullOrWhiteSpace(instance) ||
                    row["CurrentBrightness"] is not byte current || row["Level"] is not byte[] levels)
                    throw new InvalidOperationException("Invalid WMI monitor data.");
                var snapshot = new BrightnessSnapshot(current, BrightnessPolicy.NormalizeLevels(levels.Select(v => (int)v)));
                if (!BrightnessPolicy.IsValid(snapshot))
                    throw new InvalidOperationException("Invalid WMI brightness levels.");
                result.Add((instance, snapshot));
            }
        }
        return result;
    }

    internal static WmiProbeStatus Probe(out WmiBrightnessBackend? backend, out string? error, Action? checkDeadline = null)
    {
        backend = null;
        error = null;
        try
        {
            var active = ReadActive();
            if (active.Count == 0) return WmiProbeStatus.Unsupported;
            if (active.Count != 1)
            {
                error = "Multiple active WMI brightness displays; automatic selection is unsafe.";
                return WmiProbeStatus.Unsafe;
            }
            backend = new WmiBrightnessBackend(active[0].Instance, checkDeadline);
            return WmiProbeStatus.Available;
        }
        catch (Exception ex) when (ExpectedException(ex))
        {
            if (Unsupported(ex)) return WmiProbeStatus.Unsupported;
            error = $"WMI brightness query failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).";
            return WmiProbeStatus.Unsafe;
        }
    }

    public bool TryRead(out BrightnessSnapshot? snapshot, out string? error)
    {
        snapshot = null;
        error = null;
        try
        {
            var active = ReadActive();
            if (active.Count != 1 || !StringComparer.OrdinalIgnoreCase.Equals(active[0].Instance, _instance))
            {
                error = "The active WMI monitor changed or became ambiguous.";
                return false;
            }
            snapshot = active[0].Snapshot;
            return true;
        }
        catch (Exception ex) when (ExpectedException(ex))
        {
            error = $"WMI brightness read failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).";
            return false;
        }
    }

    public bool TryWrite(int level, out string? error)
    {
        error = null;
        try
        {
            using var searcher = new ManagementObjectSearcher(Namespace,
                "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
            using var rows = searcher.Get();
            string? path = null;
            int matches = 0;
            int active = 0;
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    active++;
                    if (row["InstanceName"] is string instance &&
                        StringComparer.OrdinalIgnoreCase.Equals(instance, _instance))
                    {
                        matches++;
                        path = row.Path.Path;
                    }
                }
            }
            if (active != 1 || matches != 1 || string.IsNullOrWhiteSpace(path))
            {
                error = "No unique active WMI brightness method for the selected display.";
                return false;
            }
            using var monitor = new ManagementObject(path);
            using var parameters = monitor.GetMethodParameters("WmiSetBrightness");
            parameters["Timeout"] = 0u;
            parameters["Brightness"] = (byte)level;
            _checkDeadline?.Invoke();
            using var result = monitor.InvokeMethod("WmiSetBrightness", parameters, null);
            object? status = result?.Properties.Cast<PropertyData>()
                .FirstOrDefault(p => p.Name.Equals("ReturnValue", StringComparison.OrdinalIgnoreCase))?.Value;
            if (BrightnessPolicy.CanVerifyWmiWrite(status)) return true;
            error = $"WmiSetBrightness failed (return value {status}).";
            return false;
        }
        catch (Exception ex) when (ExpectedException(ex))
        {
            error = $"WMI brightness write failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).";
            return false;
        }
    }

    public void Dispose() { }
}
