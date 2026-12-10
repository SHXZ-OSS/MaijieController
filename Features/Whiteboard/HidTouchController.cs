using System.Runtime.InteropServices;
using System.Text;

namespace MaijieController;

/// <summary>
/// 白板 USB 通道开/关：不依赖厂商 DLL，直接通过 SetupAPI 启用/禁用
/// 所有 HID 触摸屏设备（Device Manager 里的 “HID-compliant touch screen”）。
/// 需要管理员权限；非管理员会返回明确的错误信息。
/// </summary>
public static class HidTouchController
{
    public sealed record ToggleResult(bool Ok, int Matched, int Changed, string Message, bool NeedsAdmin = false);

    private static readonly Guid HidClassGuid = new("745a17a0-74d3-11d0-b6fe-00a0c90f57da");

    private const uint DigcfPresent = 0x00000002;
    private const uint SpdrpDeviceDesc = 0x00000000;
    private const uint SpdrpHardwareId = 0x00000001;
    private const uint SpdrpFriendlyName = 0x0000000C;

    private const uint DifPropertyChange = 0x00000012;
    private const uint DicsEnable = 0x00000001;
    private const uint DicsDisable = 0x00000002;
    private const uint DicsFlagGlobal = 0x00000001;

    private const int ErrorNoMoreItems = 259;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorAccessDenied = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public int cbSize;
        public Guid ClassGuid;
        public int DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpClassinstallHeader
    {
        public int cbSize;
        public int InstallFunction;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpPropchangeParams
    {
        public SpClassinstallHeader ClassInstallHeader;
        public int StateChange;
        public int Scope;
        public int HwProfile;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData, uint property,
        out uint propertyRegDataType, byte[]? propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData,
        StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiSetClassInstallParams(
        IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData,
        ref SpPropchangeParams classInstallParams, int classInstallParamsSize);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiCallClassInstaller(
        uint installFunction, IntPtr deviceInfoSet, ref SpDevinfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    /// <summary>启用/禁用所有 HID 触摸屏设备。</summary>
    public static ToggleResult Set(bool enable, Action<string>? log = null)
    {
        var matched = 0;
        var changed = 0;
        var errors = new List<string>();
        var needsAdmin = false;

        var classGuid = HidClassGuid;
        IntPtr set = SetupDiGetClassDevs(ref classGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent);
        if (set == IntPtr.Zero || set == new IntPtr(-1))
        {
            return new ToggleResult(false, 0, 0, "枚举 HID 设备失败: " + Marshal.GetLastWin32Error());
        }

        try
        {
            var info = new SpDevinfoData { cbSize = Marshal.SizeOf<SpDevinfoData>() };
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref info); index++)
            {
                var desc = GetStringProperty(set, ref info, SpdrpDeviceDesc);
                var friendly = GetStringProperty(set, ref info, SpdrpFriendlyName);
                var hwids = GetMultiStringProperty(set, ref info, SpdrpHardwareId);
                var instance = GetInstanceId(set, ref info);

                if (!IsTouchScreen(desc, friendly, hwids, instance)) continue;
                matched++;

                var name = string.IsNullOrWhiteSpace(friendly) ? desc : friendly;
                if (string.IsNullOrWhiteSpace(name)) name = instance;

                if (TrySetState(set, ref info, enable, out int error))
                {
                    changed++;
                    log?.Invoke($"{(enable ? "启用" : "禁用")}触摸屏: {name}");
                }
                else if (error == ErrorAccessDenied)
                {
                    needsAdmin = true;
                    errors.Add($"{name}: 需要管理员权限");
                }
                else
                {
                    errors.Add($"{name}: 错误 {error}");
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        if (matched == 0)
        {
            return new ToggleResult(false, 0, 0, "没有找到 HID 触摸屏设备");
        }

        if (needsAdmin)
        {
            return new ToggleResult(false, matched, changed,
                $"找到 {matched} 个触摸屏，改变了 {changed} 个；启用/禁用设备需要管理员权限", true);
        }

        if (errors.Count > 0)
        {
            return new ToggleResult(changed > 0, matched, changed,
                $"触摸屏 {matched} 个，成功 {changed} 个；失败: {string.Join("; ", errors.Take(3))}");
        }

        return new ToggleResult(true, matched, changed,
            $"触摸屏 {matched} 个，已{(enable ? "启用" : "禁用")} {changed} 个");
    }

    private static bool TrySetState(IntPtr set, ref SpDevinfoData info, bool enable, out int error)
    {
        var parameters = new SpPropchangeParams
        {
            ClassInstallHeader = new SpClassinstallHeader
            {
                cbSize = Marshal.SizeOf<SpClassinstallHeader>(),
                InstallFunction = (int)DifPropertyChange
            },
            StateChange = (int)(enable ? DicsEnable : DicsDisable),
            Scope = (int)DicsFlagGlobal,
            HwProfile = 0
        };

        int size = Marshal.SizeOf<SpPropchangeParams>();
        if (!SetupDiSetClassInstallParams(set, ref info, ref parameters, size))
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        if (!SetupDiCallClassInstaller(DifPropertyChange, set, ref info))
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        error = 0;
        return true;
    }

    private static bool IsTouchScreen(string? desc, string? friendly, string? hwids, string? instance)
    {
        var text = $"{friendly} {desc} {instance}".ToLowerInvariant();
        if (text.Contains("touch screen") || text.Contains("touchscreen") ||
            text.Contains("触摸屏") || text.Contains("触摸"))
        {
            return true;
        }

        // HID usage page 0x0D, usage 0x04 = Touch Screen
        if (hwids != null &&
            hwids.Contains("HID_DEVICE_UP:000D_U:0004", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string? GetStringProperty(IntPtr set, ref SpDevinfoData info, uint property)
    {
        var bytes = GetPropertyBytes(set, ref info, property);
        return bytes == null ? null : Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }

    private static string? GetMultiStringProperty(IntPtr set, ref SpDevinfoData info, uint property)
    {
        var bytes = GetPropertyBytes(set, ref info, property);
        if (bytes == null) return null;
        return Encoding.Unicode.GetString(bytes).Replace('\0', ';').Trim(';');
    }

    private static byte[]? GetPropertyBytes(IntPtr set, ref SpDevinfoData info, uint property)
    {
        if (SetupDiGetDeviceRegistryProperty(set, ref info, property, out _,
                null, 0, out uint required) || required == 0)
        {
            if (required == 0) return null;
        }

        var buffer = new byte[required];
        if (!SetupDiGetDeviceRegistryProperty(set, ref info, property, out _,
                buffer, required, out _))
        {
            return null;
        }
        return buffer;
    }

    private static string GetInstanceId(IntPtr set, ref SpDevinfoData info)
    {
        var sb = new StringBuilder(512);
        if (SetupDiGetDeviceInstanceId(set, ref info, sb, (uint)sb.Capacity, out uint required))
        {
            return sb.ToString();
        }
        if (required > sb.Capacity)
        {
            sb = new StringBuilder((int)required + 1);
            if (SetupDiGetDeviceInstanceId(set, ref info, sb, (uint)sb.Capacity, out _))
            {
                return sb.ToString();
            }
        }
        return "";
    }
}
