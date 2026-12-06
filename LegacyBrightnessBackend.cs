using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AutoCamBrightness;

internal sealed unsafe class LegacyBrightnessBackend : IBrightnessBackend
{
    private const uint QuerySupported = 0x00230494;
    private const uint QueryCurrent = 0x00230498;
    private const uint SetCurrent = 0x0023049C;
    private const byte Ac = 1, Dc = 2;
    private readonly SafeFileHandle _handle;
    private readonly int[] _levels;
    private readonly byte _policy;
    private readonly Action? _checkDeadline;
    public string Name => "IOCTL";
    private LegacyBrightnessBackend(SafeFileHandle handle, int[] levels, byte policy, Action? checkDeadline)
        => (_handle, _levels, _policy, _checkDeadline) = (handle, levels, policy, checkDeadline);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DisplayBrightness
    {
        public byte Policy, AcLevel, DcLevel;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share,
        IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code,
        void* input, uint inputSize, void* output, uint outputSize,
        out uint returned, IntPtr overlapped);

    private static string Failure(string operation) =>
        $"{operation} failed (Win32 error {Marshal.GetLastWin32Error()}).";

    private static bool Query(SafeFileHandle handle, out DisplayBrightness state, out string? error)
    {
        DisplayBrightness data = default;
        bool ok = DeviceIoControl(handle, QueryCurrent, null, 0, &data, 3, out uint returned, IntPtr.Zero);
        state = data;
        error = ok && returned >= 3 ? null : Failure("IOCTL brightness query");
        return error is null;
    }

    internal static bool TryOpen(out LegacyBrightnessBackend? backend, out string? error, Action? checkDeadline = null)
    {
        backend = null;
        var handle = CreateFileW(@"\\.\LCD", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid)
            {
                error = Failure("Open LCD interface");
                return false;
            }
            byte* values = stackalloc byte[256];
            if (!DeviceIoControl(handle, QuerySupported, null, 0, values, 256, out uint count, IntPtr.Zero) ||
                count is 0 or > 256)
            {
                error = Failure("IOCTL supported brightness query");
                return false;
            }
            var levels = BrightnessPolicy.NormalizeLevels(new Span<byte>(values, (int)count).ToArray().Select(v => (int)v));
            if (!Query(handle, out var state, out error)) return false;
            if (state.Policy is not (Ac or Dc) || levels.Length == 0 ||
                !levels.Contains(state.Policy == Ac ? state.AcLevel : state.DcLevel))
            {
                error = "Legacy LCD power state or brightness levels are ambiguous.";
                return false;
            }
            backend = new LegacyBrightnessBackend(handle, levels, state.Policy, checkDeadline);
            return true;
        }
        finally { if (backend is null) handle.Dispose(); }
    }

    public bool TryRead(out BrightnessSnapshot? snapshot, out string? error)
    {
        snapshot = null;
        if (!Query(_handle, out var state, out error)) return false;
        if (state.Policy != _policy)
        {
            error = "LCD power source changed during brightness operation.";
            return false;
        }
        snapshot = new BrightnessSnapshot(_policy == Ac ? state.AcLevel : state.DcLevel, _levels);
        return true;
    }

    public bool TryWrite(int level, out string? error)
    {
        if (!Query(_handle, out var state, out error)) return false;
        if (state.Policy != _policy)
        {
            error = "LCD power source changed; brightness write skipped.";
            return false;
        }
        if (!_levels.Contains(level) || !_levels.Contains(state.AcLevel) || !_levels.Contains(state.DcLevel))
        {
            error = "Unsupported legacy LCD brightness level.";
            return false;
        }
        // Preserve the inactive AC/DC preference, rather than overwriting both.
        if (_policy == Ac) state.AcLevel = (byte)level;
        else state.DcLevel = (byte)level;
        _checkDeadline?.Invoke();
        if (!DeviceIoControl(_handle, SetCurrent, &state, 3, null, 0, out _, IntPtr.Zero))
        {
            error = Failure("IOCTL brightness write");
            return false;
        }
        error = null;
        return true;
    }

    public void Dispose() => _handle.Dispose();
}
