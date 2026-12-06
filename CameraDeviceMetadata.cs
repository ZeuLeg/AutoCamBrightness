using System.Runtime.InteropServices;
using System.Text;

namespace AutoCamBrightness;

// Resolve the opaque Media Foundation symbolic link through SetupAPI rather
// than parsing it or exposing device-instance identifiers in application logs.
internal static class CameraDeviceMetadata
{
    private const int ErrorInsufficientBuffer = 122;
    private const uint DevPropTypeString = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevicePropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr parentWindow);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiOpenDeviceInterfaceW(IntPtr set, string path, uint flags,
        ref DeviceInterfaceData interfaceData);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set,
        ref DeviceInterfaceData interfaceData, IntPtr detail, uint detailSize,
        out uint requiredSize, ref DeviceInfoData deviceData);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref DeviceInfoData deviceData,
        ref DevicePropertyKey key, out uint propertyType, [Out] byte[] buffer,
        uint bufferSize, out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    internal static string? GetEnumerator(string? symbolicLink)
    {
        if (string.IsNullOrWhiteSpace(symbolicLink)) return null;

        IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1) || set == IntPtr.Zero) return null;
        try
        {
            var interfaceData = new DeviceInterfaceData
            {
                Size = (uint)Marshal.SizeOf<DeviceInterfaceData>()
            };
            if (!SetupDiOpenDeviceInterfaceW(set, symbolicLink, 0, ref interfaceData)) return null;

            var deviceData = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
            // Microsoft documents that a zero-sized detail request still fills
            // DeviceInfoData when the interface exists (ERROR_INSUFFICIENT_BUFFER).
            if (!SetupDiGetDeviceInterfaceDetailW(set, ref interfaceData, IntPtr.Zero, 0,
                    out _, ref deviceData) && Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                return null;

            var key = new DevicePropertyKey
            {
                FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
                PropertyId = 24 // DEVPKEY_Device_EnumeratorName
            };
            byte[] buffer = new byte[512];
            if (!SetupDiGetDevicePropertyW(set, ref deviceData, ref key, out uint type,
                    buffer, (uint)buffer.Length, out uint size, 0) ||
                type != DevPropTypeString || size < 2 || size > buffer.Length || size % 2 != 0)
                return null;

            string value = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }
}
