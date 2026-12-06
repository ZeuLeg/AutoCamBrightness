using System.Runtime.InteropServices;

namespace AutoCamBrightness;

public enum BatteryBrightnessMode { Normal, Eco, Pause }
public enum EnergySaverBrightnessMode { Pause, DimOnly, Normal }
internal enum PowerSource { Unknown, AC, Battery }
internal readonly record struct PowerSnapshot(PowerSource Source, bool? Saver);
internal sealed record PowerConstraint(PowerSnapshot Expected, int Ceiling);
internal readonly record struct PowerDecision(bool Allowed, int Ceiling, bool DimOnly, string Reason)
{
    internal PowerConstraint? Constraint(PowerSnapshot power, int? current) =>
        !Allowed || (DimOnly && current is null) ? null :
        new(power, DimOnly ? Math.Min(Ceiling, current!.Value) : Ceiling);
}

internal static class PowerPolicy
{
    internal static PowerDecision Decide(PowerSnapshot power, BatteryBrightnessMode battery,
        int batteryCeiling, EnergySaverBrightnessMode saver)
    {
        if (power.Source == PowerSource.Unknown || power.Saver is null)
            return new(false, 0, false, "Power status unavailable");
        if (power.Saver == true && saver == EnergySaverBrightnessMode.Pause)
            return new(false, 0, false, "Windows energy saver is active");
        if (power.Source == PowerSource.Battery && battery == BatteryBrightnessMode.Pause)
            return new(false, 0, false, "Automatic brightness paused on battery");
        int ceiling = power.Source == PowerSource.Battery && battery == BatteryBrightnessMode.Eco
            ? Math.Clamp(batteryCeiling, 1, 100) : 100;
        return new(true, ceiling, power.Saver == true && saver == EnergySaverBrightnessMode.DimOnly, "");
    }

    internal static bool IsUnchanged(PowerConstraint constraint, PowerSnapshot current) =>
        current.Source != PowerSource.Unknown && current.Saver.HasValue && constraint.Expected == current;

    internal static PowerSnapshot Decode(bool ok, byte ac, byte saver) =>
        !ok ? new(PowerSource.Unknown, null) : new(
            ac switch { 0 => PowerSource.Battery, 1 => PowerSource.AC, _ => PowerSource.Unknown },
            saver switch { 0 => false, 1 => true, _ => null });

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    internal static PowerSnapshot Read()
    {
        if (!OperatingSystem.IsWindows()) return new(PowerSource.Unknown, null);
        bool ok = GetSystemPowerStatus(out var state);
        return Decode(ok, state.ACLineStatus, state.SystemStatusFlag);
    }
}
internal sealed class PowerChangedException : Exception { }
