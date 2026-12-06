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

    // The legacy battery-saver flag is not sufficient on Windows 11 24H2+.
    // Standard and High Savings both count as active; an unknown modern
    // status is not evidence that energy saver is off.
    internal static bool? ResolveSaver(bool? legacy, bool modernRequired, int modernStatus)
    {
        if (!modernRequired) return legacy;
        if (legacy == true || modernStatus is 1 or 2) return true;
        return modernStatus == 0 && legacy == false ? false : null;
    }

    private static class ModernEnergySaver
    {
        private static readonly Guid Setting = new("550E8400-E29B-41D4-A716-446655440000");
        private static readonly ManualResetEventSlim Initial = new(false);
        private static int _status = -1;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint Notification(IntPtr context, uint type, IntPtr setting);
        // Root the native callback for the lifetime of this short-lived process.
        private static readonly Notification Callback = OnNotification;
        [StructLayout(LayoutKind.Sequential)]
        private struct Subscription
        {
            internal IntPtr Callback, Context;
        }
        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingRegisterNotification(ref Guid guid, uint flags,
            ref Subscription recipient, out IntPtr handle);

        private static readonly Lazy<bool> Registered = new(Register);

        private static bool Register()
        {
            var guid = Setting;
            var recipient = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(Callback) };
            try
            {
                // One subscription per process, not one subscription per transition
                // step. Windows releases it at process exit; no resident service.
                if (PowerSettingRegisterNotification(ref guid, 2, ref recipient, out _) != 0) return false;
                Initial.Wait(500);
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { return false; }
        }

        private static uint OnNotification(IntPtr context, uint type, IntPtr setting)
        {
            if (type == 0x8013 && setting != IntPtr.Zero &&
                Marshal.ReadInt32(setting, 16) == 4 &&
                Marshal.PtrToStructure<Guid>(setting) == Setting)
            {
                Volatile.Write(ref _status, Marshal.ReadInt32(setting, 20));
                Initial.Set();
            }
            return 0;
        }

        internal static int Read() => Registered.Value ? Volatile.Read(ref _status) : -1;
    }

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
        var legacy = Decode(ok, state.ACLineStatus, state.SystemStatusFlag);
        if (!ok) return legacy;
        bool modern = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100);
        return legacy with { Saver = ResolveSaver(legacy.Saver, modern, modern ? ModernEnergySaver.Read() : -1) };
    }
}
internal sealed class PowerChangedException : Exception { }
