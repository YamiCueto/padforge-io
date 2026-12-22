# PADFORGE-IO — Evaluación Gate A: Identidad de Dispositivos (Sprint 1)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Gate evaluado** | Gate A — Identificación persistente y diferenciación físico vs virtual |
| **Fecha** | `2026-12-22` |
| **Entorno** | Windows 11 x64, Build `26300`, .NET `10.0.404` |
| **Script de diagnóstico** | [`scripts/Test-DeviceIdentity.ps1`](../../scripts/Test-DeviceIdentity.ps1) |
| **Veredicto Gate A completo** | **`INCONCLUSIVE` (PARCIAL — NO CERRADO)** |

> [!IMPORTANT]
> **Gate A NO se declara cerrado.** Aunque se validó experimentalmente la enumeración PnP real (`CfgMgr32`), la clasificación física de ambos mandos USB, la lectura real de sus interfaces HID y la detección de `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` como `VirtualKnown`, **no** se ejecutó una prueba experimental interactiva con un mando virtual activo creado por `ViGEmBus` o `VIIPER + usbip-win2`, ni pruebas manuales humanas de intercambio físico de puertos USB / botones / gatillos / sticks.

---

## 1. Inventario PnP real verificado (`2026-12-22`)

Obtenido mediante [`scripts/Test-DeviceIdentity.ps1`](../../scripts/Test-DeviceIdentity.ps1) y la clase compilada `Win32PnPDeviceEnumerator` (`cfgmgr32.dll`):

| `InstanceId` | `Origin` | `ContainerId` | `LocationPaths` | `Parent` / Ancestro raíz | `DriverInfPath` | `PersistentKey` resuelta |
| --- | --- | --- | --- | --- | --- | --- |
| `HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000` | `Physical` | `{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}` | `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` | `USB\VID_045E&PID_028E&IG_00\...` → `USB\VID_045E&PID_028E\000000000001` → `USB\ROOT_HUB30\4&43afe80&0&0` → `PCI\VEN_8086&DEV_7F6E...` | `xusb22.inf` (heredado del padre USB) | `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` |
| `HID\VID_045E&PID_028E&IG_01\7&1caf1a1&0&0000` | `Physical` | `{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}` | `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)` | `USB\VID_045E&PID_028E&IG_01\...` → `USB\VID_045E&PID_028E\5&230b0289&0&7` → `USB\ROOT_HUB30\4&43afe80&0&0` → `PCI\VEN_8086&DEV_7F6E...` | `xusb22.inf` (heredado del padre USB) | `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)` |
| `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` | `VirtualKnown` | `{00000000-0000-0000-FFFF-FFFFFFFFFFFF}` | — | `HTREE\ROOT\0` | `oem33.inf` | *(rechazado; fail-closed)* |

Notas adicionales:
- El mando en puerto `2` reporta serial `000000000001`, rechazado por el heurístico de placeholder de `PnPDeviceIdentityResolver` y degradado de forma segura a `LocationPath`.
- El mando en puerto `7` no expone serial USB (`''`) y también se identifica por `LocationPath`.
- En el historial PnP del host (inspeccionado en Sprint 0) constan nodos fantasma `USB\VID_045E&PID_028E\1&431A56F&1&00000001` y `00000002` cuyo padre es `ROOT\SYSTEM\0004` (`xdc06hidd` / Remap Union), confirmando que **`VID_045E&PID_028E` no diferencia físico vs virtual**.

---

## 2. Evaluación experimental de estrategias de correlación y captura

| Estrategia | Evidencia experimental (`2026-12-22`) | Correlación PnP verificable | Limitación detectada | Veredicto |
| --- | --- | --- | --- | --- |
| **XInput (`xinput1_4.dll`)** | `Slot 0 => rc=0 pkt=134041`, `Slot 1 => rc=0 pkt=131829`, `Slot 2/3 => rc=1167`. `CM_Get_Device_Interface_ListW(EC87F1E3-...)` devolvió `5&230b0289&0&7` (`IG_01`) **antes** que `000000000001` (`IG_00`). | ❌ **No** (no expone `InstanceId`, `ContainerId`, `LocationPaths` ni `Parent` por slot `0..3`; el orden de enumeración no garantiza orden XInput). | Imposible vincular `dwUserIndex` con un nodo PnP de forma segura sin inventar correspondencias. | **`FAIL` como fuente de identidad** |
| **Direct HID (`4D1E55B2-...` + `hid.dll`)** | Ambas interfaces `HID\VID_045E&PID_028E&IG_00` y `IG_01` abrieron vía `CreateFileW` (`InLen=15`, `UsagePage=0x01`, `Usage=0x05`) y entregaron `102` y `101` muestras reales en ~`1,2 s`. | ✅ **Sí (1:1 determinista)** (`DevicePath` → `CM_Locate_DevNodeW` → cadena completa de ancestros `CM_Get_Parent`). | **Limitación de driver `xusb22`:** `HIDP_VALUE_CAPS` solo expone 5 ejes (`0x30`, `0x31`, `0x33`, `0x34`, `0x32`) + Hat (`0x39`). **LT y RT están combinados en el eje Z (`0x32`)**, perdiendo pulsaciones simultáneas LT+RT. `HidD_GetInputReport` devolvió error `87` (exige `ReadFile`). | **`PASS` para identidad; `INCONCLUSIVE` para fidelidad total de gatillos simultáneos** |
| **Microsoft GameInput v4 (`GameInputRedist.dll 4.0.306.0`)** | Exporta `GameInputCreate`. Sin headers `GameInput.h` ni wrapper .NET oficial en el workspace. | ⚠️ Documentalmente favorable (`GetDeviceId`, `GetContainerId`, consulta índice XInput en v4). | Sin validar experimentalmente en C#/.NET 10; requiere interop COM/vtable oficial (`GameInput.h`) o paquete `Microsoft.GameInput`. | **`INCONCLUSIVE` (candidato para Sprint 2)** |

**Decisión de Sprint 1:** Implementar `DirectHidPhysicalCaptureSource` como primer adaptador físico real porque es la **única** opción verificable sin inventar correlaciones ni añadir dependencias externas, documentando explícitamente la limitación del eje Z combinado en `xusb22` y manteniendo `XInputDiagnosticProbe` exclusivamente como diagnóstico no vinculado.

---

## 3. Métricas reales medidas con `Stopwatch`

> Estas métricas miden **cadencia de lectura / polling e intervalo entre entregas**, **NO** latencia real de extremo a extremo (físico → aplicación → juego).

| Medición | Resultado real observado | Notas técnicas |
| --- | --- | --- |
| `XInputGetState(0..3)` free-poll (1000 ms, `Test-DeviceIdentity.ps1`) | `4127,0 Hz` (`4127` polls), `avg=0,2423 ms`, `p50=0,2135 ms`, `p95=0,3702 ms`, `p99=0,5983 ms`, `max=1,3189 ms` | Coste de llamada a API en reposo; **no** refleja frecuencia USB (~125 Hz). |
| Direct HID `IG_00` (`DirectHidPhysicalCaptureSource`, ~1,2 s en reposo) | `102` muestras, **`127,5 Hz`**, `avg=7,84 ms`, `p50=0,00 ms`, `p95=0,01 ms`, `p99=264,01 ms`, `max=264,86 ms` | Patrón en ráfagas (~32 reportes seguidos tras espera `~264 ms` relacionada con `ReadFile`/timeout de 250 ms en reposo). Requiere afinación con pruebas interactivas de movimiento continuo. |
| Direct HID `IG_01` (`DirectHidPhysicalCaptureSource`, ~1,2 s en reposo) | `101` muestras, **`126,3 Hz`**, `avg=7,92 ms`, `p50=0,00 ms`, `p95=0,01 ms`, `p99=263,98 ms`, `max=264,73 ms` | Mismo comportamiento de ráfaga en reposo. |

---

## 4. Criterios del Gate A (`PASS` / `FAIL` / `INCONCLUSIVE`)

| # | Criterio Gate A | Estado | Evidencia / Pendiente |
| --- | --- | --- | --- |
| **GA-01** | Enumeración PnP real de `InstanceId`, `ContainerId`, `LocationPaths`, `Parent`, `EnumeratorName` y `DriverInfPath` vía API Windows (`CfgMgr32`) | **`PASS`** | Validado en `Test-DeviceIdentity.ps1` y en `Win32PnPDeviceEnumerator` con ambos mandos físicos. |
| **GA-02** | Exclusión de `VID:PID` e índices XInput como identidad persistente única | **`PASS`** | `PersistentKey` basada en `LocationPath` / `ValidatedSerial`; `XInputSlotHint = null` en captura física. |
| **GA-03** | Correlación determinista dispositivo PnP ↔ lectura de entrada sin inventar correspondencias | **`PASS`** | Direct HID abre el `DevicePath` exacto asociado al `DevNode` verificado. |
| **GA-04** | Diferenciación experimental de `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` como virtual | **`PASS`** | Clasificado como `VirtualKnown` en `Test-DeviceIdentity.ps1`. |
| **GA-05** | Diferenciación experimental de mandos Xbox 360 virtuales **activos** (`ViGEmBus` / `usbip-win2` / `xdc06hidd`) compartiendo `VID_045E&PID_028E` | **`INCONCLUSIVE`** | Validado solo en pruebas unitarias/integración con descriptores reales históricos (`ROOT\SYSTEM\0004`, `ROOT\SYSTEM\0002`, `ROOT\USB\0000`, `ROOT\USB\0001`). **Pendiente probar con dispositivo virtual activo en vivo.** |
| **GA-06** | Pruebas manuales de desconexión, reconexión e intercambio físico de puertos USB 2 ↔ 7 | **`INCONCLUSIVE`** | Requiere intervención humana física sobre los cables USB. |
| **GA-07** | Fidelidad simultánea de gatillos LT + RT bajo captura física | **`FAIL` (en Direct HID `xusb22`)** | Eje Z (`0x32`) combinado por el driver HID; requiere evaluar GameInput v4 en Sprint 2 para LT+RT independientes. |

**Conclusión:** El Gate A queda en estado **`INCONCLUSIVE` (parcialmente validado)** y **no se cierra**. Se detiene la ejecución a la espera de pruebas manuales humanas y aprobación para avanzar a Sprint 2.
