using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RaceFlags.App {
    public sealed class InterfaceInfo {
        public string Path { get; set; } = string.Empty;
        public string? DeviceId { get; set; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort OutputReportBytes { get; set; }
        public string? Error { get; set; }
        public bool IsM18LedInterface {
            get { return Error == null && UsagePage == 0xFFA0 && Usage == 1 && OutputReportBytes == 1025; }
        }
    }

    public static class Hid {
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData {
            public int Size;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidAttributes {
            public int Size;
            public ushort VendorID, ProductID, VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HidCaps {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                          NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                          NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HidAttributes attributes);
        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint needed, IntPtr info);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle device, byte[] buffer, uint size, out uint written, IntPtr overlapped);

        private static bool KnownId(ushort vid, ushort pid) {
            return (vid == 0x5548 && pid == 0x1000) ||
                   (vid == 0x6603 && (pid == 0x1009 || pid == 0x1012));
        }

        private static bool KnownPath(string p) {
            string s = p.ToLowerInvariant();
            return s.Contains("vid_5548&pid_1000") ||
                   s.Contains("vid_6603&pid_1009") ||
                   s.Contains("vid_6603&pid_1012");
        }

        private static Win32Exception LastError(string action) {
            int code = Marshal.GetLastWin32Error();
            return new Win32Exception(code, action + ": " + new Win32Exception(code).Message);
        }

        private static InterfaceInfo Inspect(string path) {
            InterfaceInfo result = new InterfaceInfo();
            result.Path = path;
            // Access 0 requests metadata only. No report is read or written.
            using (SafeFileHandle handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                if (handle.IsInvalid) {
                    result.Error = LastError("Open metadata").Message;
                    return result;
                }
                HidAttributes attr = new HidAttributes();
                attr.Size = Marshal.SizeOf(typeof(HidAttributes));
                if (!HidD_GetAttributes(handle, ref attr)) {
                    result.Error = LastError("Get HID attributes").Message;
                    return result;
                }
                result.DeviceId = String.Format("{0:X4}:{1:X4}", attr.VendorID, attr.ProductID);
                if (!KnownId(attr.VendorID, attr.ProductID)) {
                    result.Error = "Unexpected vendor/product ID";
                    return result;
                }
                IntPtr data;
                if (!HidD_GetPreparsedData(handle, out data)) {
                    result.Error = LastError("Get HID preparsed data").Message;
                    return result;
                }
                try {
                    HidCaps caps;
                    int status = HidP_GetCaps(data, out caps);
                    if (status != 0x00110000) {
                        result.Error = String.Format("HidP_GetCaps status 0x{0:X8}", status);
                        return result;
                    }
                    result.UsagePage = caps.UsagePage;
                    result.Usage = caps.Usage;
                    result.OutputReportBytes = caps.OutputReportByteLength;
                } finally {
                    HidD_FreePreparsedData(data);
                }
            }
            return result;
        }

        public static InterfaceInfo[] List() {
            Guid guid;
            HidD_GetHidGuid(out guid);
            IntPtr set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) throw LastError("Enumerate HID devices");
            List<InterfaceInfo> result = new List<InterfaceInfo>();
            try {
                for (uint index = 0; ; index++) {
                    InterfaceData data = new InterfaceData();
                    data.Size = Marshal.SizeOf(typeof(InterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data)) {
                        if (Marshal.GetLastWin32Error() == 259) break;
                        throw LastError("Enumerate HID interface");
                    }
                    uint size;
                    SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size == 0) throw LastError("Get HID path length");
                    IntPtr detail = Marshal.AllocHGlobal((int)size);
                    try {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        uint needed;
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out needed, IntPtr.Zero))
                            throw LastError("Get HID device path");
                        string? path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (path != null && KnownPath(path)) result.Add(Inspect(path));
                    } finally {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            } finally {
                SetupDiDestroyDeviceInfoList(set);
            }
            return result.ToArray();
        }

        public static void Send(string path, byte[] report) {
            if (!KnownPath(path) || !Inspect(path).IsM18LedInterface)
                throw new InvalidOperationException("Refusing to write: interface does not match the known M18 HID signature.");
            byte[] header = {0,0x43,0x52,0x54,0,0,0x53,0x45,0x54,0x4C,0x42};
            if (report == null || report.Length != 1025)
                throw new ArgumentException("Unexpected LED report length.");
            for (int i = 0; i < header.Length; i++)
                if (report[i] != header[i]) throw new ArgumentException("Unexpected LED command.");
            for (int i = 83; i < report.Length; i++)
                if (report[i] != 0) throw new ArgumentException("Unexpected LED report padding.");
            using (SafeFileHandle handle = CreateFileW(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                if (handle.IsInvalid) throw LastError("Open M18 for writing");
                uint written;
                if (!WriteFile(handle, report, (uint)report.Length, out written, IntPtr.Zero))
                    throw LastError("Write M18 LED report");
                if (written != report.Length)
                    throw new InvalidOperationException("Incomplete LED report write: " + written + " bytes.");
            }
        }
    }
}

