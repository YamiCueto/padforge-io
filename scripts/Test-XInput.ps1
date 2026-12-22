Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class PadForgeXInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftStickX;
        public short LeftStickY;
        public short RightStickX;
        public short RightStickY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct State
    {
        public uint PacketNumber;
        public Gamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    public static extern uint XInputGetState(
        uint userIndex,
        out State state
    );
}
"@

$previous = @{}

Write-Host "PADFORGE - XINPUT TEST" -ForegroundColor Cyan
Write-Host "Presiona botones de ambos mandos. Ctrl+C para salir."

while ($true) {
    foreach ($index in 0..3) {
        $state = New-Object 'PadForgeXInput+State'
        $result = [PadForgeXInput]::XInputGetState(
            $index,
            [ref]$state
        )

        if ($result -eq 0) {
            if ($previous[$index] -ne $state.PacketNumber) {
                $previous[$index] = $state.PacketNumber
                $gamepad = $state.Gamepad

                Write-Host (
                    "Mando {0} | BTN: 0x{1:X4} | LT: {2} | RT: {3} | LS: ({4},{5}) | RS: ({6},{7})" -f
                    ($index + 1),
                    $gamepad.Buttons,
                    $gamepad.LeftTrigger,
                    $gamepad.RightTrigger,
                    $gamepad.LeftStickX,
                    $gamepad.LeftStickY,
                    $gamepad.RightStickX,
                    $gamepad.RightStickY
                )
            }
        }
    }

    Start-Sleep -Milliseconds 16
}