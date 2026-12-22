param(
    [int]$BenchmarkMs = 1000
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

public static class PadForgeIdentityProbe
{
    public static Guid HidGuid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
    public static Guid XusbGuid = new Guid("EC87F1E3-C13B-4100-B5F7-8B84D54260CB");

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_GAMEPAD
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftThumbX;
        public short LeftThumbY;
        public short RightThumbX;
        public short RightThumbY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_STATE
    {
        public uint PacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_Interface_List_SizeW(out uint len, ref Guid guid, string devId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string devId, char[] buffer, uint len, uint flags);

    [DllImport("xinput1_4.dll")]
    public static extern uint XInputGetState(uint userIndex, out XINPUT_STATE state);

    public static string[] ListInterfaces(Guid guid)
    {
        uint len;
        if (CM_Get_Device_Interface_List_SizeW(out len, ref guid, null, 0) != 0 || len <= 1)
        {
            return new string[0];
        }
        var buf = new char[len];
        if (CM_Get_Device_Interface_ListW(ref guid, null, buf, len, 0) != 0)
        {
            return new string[0];
        }
        return new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
    }

    public static string BenchmarkXInputPolling(int durationMs)
    {
        var intervals = new List<double>(4096);
        var sw = Stopwatch.StartNew();
        long prev = sw.ElapsedTicks;
        double ticksToMs = 1000.0 / Stopwatch.Frequency;
        long polls = 0;
        XINPUT_STATE st;

        while (sw.ElapsedMilliseconds < durationMs)
        {
            for (uint i = 0; i < 4; i++)
            {
                XInputGetState(i, out st);
            }
            long now = sw.ElapsedTicks;
            intervals.Add((now - prev) * ticksToMs);
            prev = now;
            polls++;
            System.Threading.Thread.SpinWait(50);
        }

        intervals.Sort();
        double sum = 0;
        foreach (var v in intervals) sum += v;
        double avg = sum / intervals.Count;
        double p50 = intervals[(int)(intervals.Count * 0.50)];
        double p95 = intervals[(int)(intervals.Count * 0.95)];
        double p99 = intervals[(int)(intervals.Count * 0.99)];
        double max = intervals[intervals.Count - 1];
        double hz = polls / (sw.ElapsedMilliseconds / 1000.0);
        return string.Format("polls={0} durationMs={1} hz={2:F1} avgMs={3:F4} p50Ms={4:F4} p95Ms={5:F4} p99Ms={6:F4} maxMs={7:F4}",
            polls, sw.ElapsedMilliseconds, hz, avg, p50, p95, p99, max);
    }
}
"@

function Get-AncestorChain {
    param([string]$InstanceId)
    $chain = @()
    $current = $InstanceId
    for ($i = 0; $i -lt 10; $i++) {
        $prop = Get-PnpDeviceProperty -InstanceId $current -KeyName 'DEVPKEY_Device_Parent' -ErrorAction SilentlyContinue
        if (-not $prop -or [string]::IsNullOrWhiteSpace($prop.Data) -or $prop.Data -eq 'HTREE\ROOT\0') {
            break
        }
        $current = $prop.Data
        $chain += $current
    }
    return $chain
}

function Get-OriginClassification {
    param([string]$InstanceId, [string[]]$Ancestors, [string]$Inf)
    $allNodes = @($InstanceId) + $Ancestors
    foreach ($n in $allNodes) {
        if ($n -match '^(ROOT\\SYSTEM\\|ROOT\\USB\\|VHF\\|SWD\\SYNTHETICGAMEPADENUM)' -or
            $n -match '(VIGEMBUS|USBIP2_UDE|USBIPNE_UDE|USBIP_WIN2|USBIPNE_WIN|XDC06HIDD|SDVHID|LOGI_JOY_BUS_ENUM)') {
            return 'VirtualKnown'
        }
    }
    if ($Inf -match '(vigembus|usbip2|usbipne|xdc06hidd|sdvhid|logi_joy)') {
        return 'VirtualKnown'
    }
    foreach ($n in $Ancestors) {
        if ($n -match '^(USB\\ROOT_HUB|PCI\\|BTHENUM\\)') {
            return 'Physical'
        }
    }
    return 'Ambiguous'
}

Write-Output "=== PADFORGE-IO DEVICE IDENTITY REPORT ==="
$devices = Get-PnpDevice -PresentOnly | Where-Object {
    $_.InstanceId -match 'VID_045E&PID_028E|VIGEM|USBIP|XDC06HIDD|SYNTHETICGAMEPAD'
} | Sort-Object InstanceId

foreach ($d in $devices) {
    $props = Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName @(
        'DEVPKEY_Device_Parent',
        'DEVPKEY_Device_ContainerId',
        'DEVPKEY_Device_LocationPaths',
        'DEVPKEY_Device_EnumeratorName',
        'DEVPKEY_Device_DriverInfPath',
        'DEVPKEY_Device_BusReportedDeviceDesc'
    ) -ErrorAction SilentlyContinue
    $map = @{}
    foreach ($p in $props) {
        $map[$p.KeyName] = $p.Data
    }
    $ancestors = Get-AncestorChain -InstanceId $d.InstanceId
    $origin = Get-OriginClassification -InstanceId $d.InstanceId -Ancestors $ancestors -Inf "$($map['DEVPKEY_Device_DriverInfPath'])"
    $loc = if ($map['DEVPKEY_Device_LocationPaths'] -is [array]) { $map['DEVPKEY_Device_LocationPaths'] -join ' | ' } else { "$($map['DEVPKEY_Device_LocationPaths'])" }
    Write-Output "DEVICE: $($d.InstanceId)"
    Write-Output "  FriendlyName: $($d.FriendlyName)"
    Write-Output "  Origin: $origin"
    Write-Output "  Parent: $($map['DEVPKEY_Device_Parent'])"
    Write-Output "  Ancestors: $($ancestors -join ' -> ')"
    Write-Output "  ContainerId: $($map['DEVPKEY_Device_ContainerId'])"
    Write-Output "  LocationPaths: $loc"
    Write-Output "  Enumerator: $($map['DEVPKEY_Device_EnumeratorName'])"
    Write-Output "  DriverInfPath: $($map['DEVPKEY_Device_DriverInfPath'])"
    Write-Output "  BusReportedDesc: $($map['DEVPKEY_Device_BusReportedDeviceDesc'])"
}

Write-Output "=== XUSB INTERFACES (ORDER NOT GUARANTEED TO MATCH XINPUT) ==="
[PadForgeIdentityProbe]::ListInterfaces([PadForgeIdentityProbe]::XusbGuid) | ForEach-Object {
    Write-Output "  $_"
}

Write-Output "=== XINPUT SLOTS (UNBOUND DIAGNOSTIC ONLY) ==="
0..3 | ForEach-Object {
    $st = New-Object 'PadForgeIdentityProbe+XINPUT_STATE'
    $rc = [PadForgeIdentityProbe]::XInputGetState($_, [ref]$st)
    Write-Output "  Slot $_ => rc=$rc pkt=$($st.PacketNumber) btn=0x$($st.Gamepad.Buttons.ToString('X4')) LT=$($st.Gamepad.LeftTrigger) RT=$($st.Gamepad.RightTrigger) LS=($($st.Gamepad.LeftThumbX),$($st.Gamepad.LeftThumbY)) RS=($($st.Gamepad.RightThumbX),$($st.Gamepad.RightThumbY))"
}

if ($BenchmarkMs -gt 0) {
    Write-Output "=== XINPUT API POLLING CADENCE (NOT END-TO-END LATENCY) ==="
    Write-Output "  $([PadForgeIdentityProbe]::BenchmarkXInputPolling($BenchmarkMs))"
}
