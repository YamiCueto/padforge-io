# PADFORGE-IO — Reporte de Sprint 1 (Captura Física Real y Validación Gate A)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fase** | Sprint 1 — Captura física real y evaluación del Gate A |
| **Fecha** | `2026-12-22` |
| **Baseline** | Sprint 0 (`34/34` pruebas, `0` errores, `0` advertencias) |
| **Resultado de compilación (`Release`)** | **`0` advertencias, `0` errores** (`TreatWarningsAsErrors=true`) |
| **Resultado de pruebas automatizadas** | **`49/49` aprobadas, `0` fallidas** (`44` unitarias + `5` integración) |
| **Veredicto Sprint 1 (implementación técnica en alcance)** | **`PASS`** (con limitación conocida LT/RT en Direct HID) |
| **Veredicto Gate A completo** | **`INCONCLUSIVE` (NO CERRADO — pendiente validación virtual en vivo y pruebas manuales físicas)** |

---

## 1. Archivos creados y modificados

### Archivos existentes preservados sin cambios

- `scripts/Detect-Gamepads.ps1` (intacto)
- `scripts/Test-XInput.ps1` (intacto)
- `docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md` (intacto)
- `docs/SPRINT_00_REPORT.md` (intacto)

### Archivos nuevos

- `src/PadForge.Application/Models/CaptureTimingMetrics.cs`
- `src/PadForge.Application/Models/XInputSlotSnapshot.cs`
- `src/PadForge.Application/Services/CaptureMetricsTracker.cs`
- `src/PadForge.Infrastructure/Windows/DirectHidReportDecoder.cs`
- `src/PadForge.Infrastructure/Windows/Win32PnPDeviceEnumerator.cs`
- `src/PadForge.Infrastructure/Windows/DirectHidPhysicalCaptureSource.cs`
- `src/PadForge.Infrastructure/Windows/XInputDiagnosticProbe.cs`
- `tests/PadForge.UnitTests/PnPAncestorChainTests.cs`
- `tests/PadForge.UnitTests/DirectHidReportDecoderTests.cs`
- `tests/PadForge.UnitTests/CaptureMetricsTrackerTests.cs`
- `tests/PadForge.IntegrationTests/MultiLevelPnPPipelineTests.cs`
- `scripts/Test-DeviceIdentity.ps1`
- `docs/reviews/GATE_A_DEVICE_IDENTITY.md`
- `docs/SPRINT_01_REPORT.md`

### Archivos modificados

- `src/PadForge.Domain/DeviceDescriptor.cs` (campos opcionales `ContainerId`, `AncestorInstanceIds`, `DevicePath`)
- `src/PadForge.Domain/DeviceIdentity.cs` (campo opcional `ContainerId`)
- `src/PadForge.Application/Models/DevicePipelineSnapshot.cs` (campo opcional `SourceDescriptor`)
- `src/PadForge.Application/Services/RemappingCoordinator.cs` (propaga `SourceDescriptor`)
- `src/PadForge.Infrastructure/Identity/PnPDeviceIdentityResolver.cs` (inspección de cadena completa de ancestros y propagación de `ContainerId`)
- `src/PadForge.Desktop/ViewModels/GamepadCardViewModel.cs`
- `src/PadForge.Desktop/ViewModels/MainViewModel.cs`
- `src/PadForge.Desktop/MainWindow.xaml`
- `src/PadForge.Desktop/App.xaml.cs`

---

## 2. Verificación de línea base y resultados finales

### Línea base (inicio de Sprint 1)

- `dotnet test PadForge.slnx --configuration Release --no-build --verbosity minimal`: **`34/34` aprobadas** (`30` unitarias + `4` integración).

### Compilación y pruebas finales

- `dotnet build PadForge.slnx --configuration Release --no-restore`: **`0` advertencias, `0` errores** (`00:00:02.77`).
- `dotnet test PadForge.slnx --configuration Release --no-build --verbosity minimal`:

| Proyecto | Ejecutadas | Aprobadas | Fallidas | Duración |
| --- | --- | --- | --- | --- |
| `PadForge.UnitTests` | `44` | `44` | `0` | `111 ms` |
| `PadForge.IntegrationTests` | `5` | `5` | `0` | `76 ms` |
| **Total** | **`49`** | **`49`** | **`0`** | — |

### Verificación de arranque real WPF

- Ejecutable: `src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe`
- Observado tras 3 s:
  - `PID`: `46004`
  - `Responding`: `True`
  - `Title`: `PADFORGE-IO (Sprint 1 — Simulado y Captura Física)`
  - `Handle`: `658910`
  - Cierre ordenado: `Closed cleanly: True | ExitCode: 0`

### Verificación de dependencias y cero comentarios

- `PadForge.Domain`: sin referencias, sin paquetes.
- `PadForge.Application`: solo `PadForge.Domain`, sin paquetes.
- `PadForge.Infrastructure`: `Application`, `Domain`, sin paquetes.
- `PadForge.Desktop`: composition root (`Application`, `Infrastructure`, `Domain`), sin paquetes.
- Escaneo de comentarios en `src/`, `tests/` y `profiles/`: **`0` coincidencias**.

---

## 3. Evidencia real con hardware USB conectado

- `scripts/Test-DeviceIdentity.ps1 -BenchmarkMs 1000` (exit code `0`):
  - Detectó ambos mandos físicos con sus cadenas completas hasta `USB\ROOT_HUB30\4&43afe80&0&0` → `PCI\VEN_8086&DEV_7F6E...` y distintos `ContainerId`.
  - Clasificó `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` como `VirtualKnown`.
  - Demostró que `CM_Get_Device_Interface_ListW(XUSB)` devolvió `IG_01` antes que `IG_00`.
  - Cadencia API `XInputGetState(0..3)` (no latencia E2E): `4127,0 Hz`, `avg=0,2423 ms`, `p50=0,2135 ms`, `p95=0,3702 ms`, `p99=0,5983 ms`, `max=1,3189 ms`.
- Prueba directa del código compilado (`Win32PnPDeviceEnumerator` + `PnPDeviceIdentityResolver` + `DirectHidPhysicalCaptureSource` + `RemappingCoordinator`):
  - `HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000` → `Status=Mapped`, `Conn=True`, `Key=loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)`, **`102` muestras**, **`127,5 Hz`**, `avg=7,84 ms`, `p50=0,00 ms`, `p95=0,01 ms`, `p99=264,01 ms`, `max=264,86 ms`.
  - `HID\VID_045E&PID_028E&IG_01\7&1caf1a1&0&0000` → `Status=Mapped`, `Conn=True`, `Key=loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)`, **`101` muestras**, **`126,3 Hz`**, `avg=7,92 ms`, `p50=0,00 ms`, `p95=0,01 ms`, `p99=263,98 ms`, `max=264,73 ms`.

---

## 4. Criterios de aceptación de Sprint 1

| Criterio | Estado | Detalle |
| --- | --- | --- |
| Detectar los dos mandos físicos USB | **`PASS`** | Validado vía `Win32PnPDeviceEnumerator` y `Test-DeviceIdentity.ps1`. |
| Visualizar entradas independientes en WPF (modos Simulado y Física) | **`PASS`** | UI actualizada y verificada en arranque real; **pendiente inspección visual manual por usuario pulsando ambos mandos**. |
| Validar botones, gatillos y ambos sticks (simultáneos) | **`INCONCLUSIVE`** | Decodificación probada unitariamente y lectura en reposo validada; falta prueba manual humana y **Direct HID combina LT/RT en eje Z (`0x32`)**. |
| Detectar desconexiones y reconexiones | **`INCONCLUSIVE`** | Implementado en `DirectHidPhysicalCaptureSource` y `RemappingCoordinator` (y probado en integración simulada); falta prueba física desconectando cables reales. |
| No identificar dispositivos únicamente mediante `VID:PID` | **`PASS`** | Validado en código y pruebas. |
| No confundir índices XInput con identidades persistentes | **`PASS`** | `XInputSlotHint = null` en captura física; `XInputDiagnosticProbe` desvinculado. |
| No aceptar dispositivos ambiguos o virtuales como fuentes autorizadas | **`PASS`** | Política *fail-closed* verificada en pruebas y con `SYNTHETICGAMEPAD0` real. |
| Mantener la salida virtual simulada | **`PASS`** | Únicamente `SimulatedVirtualGamepadSink`. |
| Compilación sin errores ni advertencias | **`PASS`** | `0` advertencias, `0` errores. |
| Todas las pruebas automatizadas aprobadas | **`PASS`** | `49/49` aprobadas. |
| Sin drivers instalados, sin modificar registro/reWASD, sin `push`, sin comentarios en código | **`PASS`** | Restricciones respetadas íntegramente. |
| Cierre completo del Gate A | **`INCONCLUSIVE`** | No cerrado; falta prueba con mando virtual activo y pruebas físicas manuales. |

---

## 5. Limitaciones y próximos pasos sugeridos (Sprint 2)

1. **Pruebas manuales humanas pendientes:** en `Modo Captura Física` de WPF, accionar botones, gatillos, sticks, desconectar/reconectar cada mando e intercambiar puertos 2 y 7.
2. **Gatillos simultáneos LT+RT:** evaluar integración con **Microsoft GameInput v4** (`Microsoft.GameInput` NuGet / `GameInput.h`) para recuperar LT y RT independientes manteniendo `ContainerId` y `APP_LOCAL_DEVICE_ID`.
3. **Afinación de espera `ReadFile`:** investigar el patrón de ráfagas (`p50=0,00`, `p99=264 ms`) bajo movimiento continuo real y reemplazar timeout de `250 ms` si se confirma que `CancelIoEx` provoca reencolado.
4. **Cierre formal de Gate A:** probar clasificación *fail-closed* con un mando virtual activo creado por el backend elegido en el entorno controlado.

Trabajo de Sprint 1 finalizado. Detenido a la espera de aprobación humana.
