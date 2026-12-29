#Requires -Version 5.1
<#
.SYNOPSIS
Sets the 24 RGB accent LEDs on a VSDinside M18 to a solid or flashing colour.
.EXAMPLE
.\Set-M18LedColour.ps1 -Colour Yellow
.EXAMPLE
.\Set-M18LedColour.ps1 -Colour Green -FlashSeconds 5
.EXAMPLE
.\Set-M18LedColour.ps1 -Colour Yellow -FlashSeconds 5 -IntervalMs 250 -Verbose
.EXAMPLE
.\Set-M18LedColour.ps1 -Colour '#00A0FF'
.EXAMPLE
.\Set-M18LedColour.ps1 -List
.EXAMPLE
.\Set-M18LedColour.ps1 -Colour Blue -DryRun
.NOTES
Experimental, direct USB HID output; no external SDK or module required.
Protocol reference:
https://github.com/ibanks42/opendeck-m18/blob/main/src/mappings.rs
https://docs.rs/crate/mirajazz/0.16.2/source/src/device.rs
This sends only SETLB, never initialization, display, profile or firmware commands.
VSD Craft may override the LEDs or hold exclusive access.
#>
[CmdletBinding()]
param(
    [Parameter(Position=0)]
    [Alias('Color')]
    [string]$Colour,

    [switch]$List,
    [switch]$DryRun,

    # Zero (default) sets a solid colour. Positive values flash, then hold the colour.
    [ValidateRange(0,60)]
    [double]$FlashSeconds = 0,

    # Length of each on/off phase in milliseconds (500 = one flash per second).
    [ValidateRange(250,5000)]
    [int]$IntervalMs = 500,

    # Optional exact USB HID interface path returned by -List.
    [string]$DevicePath
)
$ErrorActionPreference = 'Stop'

$colours = @{
    Red = 'FF0000'; Green = '00FF00'; Blue = '0000FF'
    Yellow = 'FFFF00'; White = 'FFFFFF'; Off = '000000'; Black = '000000'
    Orange = 'FF8000'; Purple = '8000FF'; Cyan = '00FFFF'
    Magenta = 'FF00FF'; Pink = 'FF4080'
}

if (-not $List) {
    if (-not [string]::IsNullOrWhiteSpace($Colour) -and $colours.ContainsKey($Colour)) {
        $hex = $colours[$Colour]
    } elseif ($Colour -match '^#?[0-9a-fA-F]{6}$') {
        $hex = $Colour.TrimStart('#')
    } else {
        throw "Specify -Colour followed by one of: $($colours.Keys -join ', '), or a hex RGB value such as '#00A0FF'. Use -List to discover your M18."
    }
    [byte[]]$rgb = @(
        [Convert]::ToByte($hex.Substring(0,2),16)
        [Convert]::ToByte($hex.Substring(2,2),16)
        [Convert]::ToByte($hex.Substring(4,2),16)
    )

    # M18 extended output report: report ID 0, CRT\0\0SETLB, 24 RGB triplets,
    # zero padded to 1025 bytes (1 report ID + 1024 byte payload).
    [byte[]]$report = New-Object byte[] 1025
    [byte[]]$header = @(0,0x43,0x52,0x54,0,0,0x53,0x45,0x54,0x4C,0x42)
    [Array]::Copy($header, $report, $header.Length)
    for ($i=0; $i -lt 24; $i++) {
        [Array]::Copy($rgb,0,$report,$header.Length+3*$i,3)
    }

    # Off is also a SETLB command, with all 24 RGB triplets set to zero.
    [byte[]]$offReport = $report.Clone()
    [Array]::Clear($offReport,$header.Length,24*3)

    # Plan transitions against a monotonic clock. Always finish on solid colour.
    $durationMs = [int][Math]::Round($FlashSeconds * 1000)
    $schedule = @(
        if ($durationMs -gt 0) {
            $on = $true
            for ($ms = 0; $ms -lt $durationMs; $ms += $IntervalMs) {
                [pscustomobject]@{ TimeMs = $ms; State = $(if ($on) {'On'} else {'Off'}) }
                $on = -not $on
            }
        }
        [pscustomobject]@{ TimeMs = $durationMs; State = 'Solid' }
    )

    if ($DryRun) {
        [pscustomobject]@{
            Colour = $Colour
            Hex = "#$($hex.ToUpperInvariant())"
            Red = $rgb[0]; Green = $rgb[1]; Blue = $rgb[2]
            LEDCount = 24
            ReportLength = $report.Length
            Header = [BitConverter]::ToString($header)
            Report = $report
            OffReport = $offReport
            FlashSeconds = $FlashSeconds
            IntervalMs = $IntervalMs
            Timeline = $schedule
        }
        return
    }
} elseif ($DryRun -or $FlashSeconds -gt 0) {
    throw '-List is separate from the colour and flash test options.'
}

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'This proof of concept requires Windows.'
}

if (-not ('M18LedPoc.Hid' -as [type])) {
    Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace M18LedPoc {
    public sealed class InterfaceInfo {
        public string Path { get; set; }
        public string DeviceId { get; set; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort OutputReportBytes { get; set; }
        public string Error { get; set; }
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
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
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
"@
}

$interfaces = @([M18LedPoc.Hid]::List())
if ($List) {
    if (-not $interfaces.Count) {
        Write-Warning 'No supported M18 HID interface found. Check that the dock is connected.'
    } else {
        $interfaces | Select-Object DeviceId, @{n='UsagePage';e={'0x{0:X4}' -f $_.UsagePage}}, Usage, OutputReportBytes, IsM18LedInterface, Path, Error
    }
    return
}

$devices = @($interfaces | Where-Object { $_.IsM18LedInterface })
if ($DevicePath) {
    $devices = @($devices | Where-Object { $_.Path -eq $DevicePath })
}
if ($devices.Count -eq 0) {
    $metadataErrors = @($interfaces | Where-Object { $_.Error })
    if ($metadataErrors.Count) {
        $details = ($metadataErrors | ForEach-Object { $_.Error } | Select-Object -Unique) -join '; '
        throw "M18 detected but no compatible LED interface could be verified ($details). Try from a normal PowerShell terminal. VSD Craft may have exclusive access. Run -List for details."
    }
    throw 'No compatible M18 LED interface detected. Run with -List to inspect detected devices and report lengths.'
}
if ($devices.Count -gt 1) {
    throw 'Multiple compatible interfaces detected. Run -List and pass the desired exact path using -DevicePath.'
}
try {
    if ($durationMs -gt 0) {
        Write-Host "Flashing $Colour for $FlashSeconds seconds ($IntervalMs ms per on/off phase), then holding solid."
    }
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $writeTimes = @()
    $skipped = 0
    for ($i = 0; $i -lt $schedule.Count; $i++) {
        $phase = $schedule[$i]
        $until = $phase.TimeMs - $timer.Elapsed.TotalMilliseconds
        if ($until -gt 0) {
            Start-Sleep -Milliseconds ([int][Math]::Ceiling($until))
        }
        # If a HID write or scheduling delay took too long, don't fire a burst
        # of missed transitions. Skip obsolete phases, but always send Solid.
        if (($i + 1 -lt $schedule.Count) -and
            ($timer.Elapsed.TotalMilliseconds -ge $schedule[$i+1].TimeMs)) {
            $skipped++
            continue
        }

        $payload = if ($phase.State -eq 'Off') { $offReport } else { $report }
        $actualMs = $timer.Elapsed.TotalMilliseconds
        [M18LedPoc.Hid]::Send($devices[0].Path, [byte[]]$payload)
        $elapsedWriteMs = $timer.Elapsed.TotalMilliseconds - $actualMs
        $writeTimes += $elapsedWriteMs
        Write-Verbose ('{0,5} ms planned | {1,7:F1} ms actual | {2,-5} | USB request {3:F1} ms' -f $phase.TimeMs,$actualMs,$phase.State,$elapsedWriteMs)
    }

    if ($durationMs -gt 0) {
        $stats = $writeTimes | Measure-Object -Average -Maximum
        Write-Host ('Flash completed: {0} reports, {1} missed phases, {2:F1} ms average / {3:F1} ms max per request.' -f $writeTimes.Count,$skipped,$stats.Average,$stats.Maximum)
    }
} catch {
    throw "LED write failed. VSD Craft may have exclusive access to the HID interface. No application or driver has been stopped. Details: $($_.Exception.Message)"
}

Write-Host "M18 LED report sent: $Colour (#$($hex.ToUpperInvariant())) to all 24 LEDs."
Write-Host 'Check the dock visually; VSD Craft may override the colour.'
