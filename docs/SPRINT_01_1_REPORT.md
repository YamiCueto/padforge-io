# PADFORGE-IO — Reporte de Sprint 1.1 (Fidelidad de Captura y Evaluación de GameInput v4)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fase** | Sprint 1.1 — Fidelidad de captura y evaluación de Microsoft GameInput v4 |
| **Fecha** | `2026-12-22` |
| **Baseline** | Sprint 1 (`49/49` pruebas, `0` errores, `0` advertencias) |
| **Compilación final (`Release`)** | **`0` advertencias, `0` errores** (`TreatWarningsAsErrors=true`) |
| **Pruebas automatizadas finales** | **`57/57` aprobadas, `0` fallidas** (`51` unitarias + `6` integración) |
| **Estado general Sprint 1.1** | **`INCONCLUSIVE` (implementación y smoke test técnico `PASS`; pruebas físicas manuales humanas pendientes)** |

---

## 1. Investigación y diagnóstico técnico

### 1.1 Causa raíz de las ráfagas en Direct HID (`p99 ≈ 264 ms`)

Prueba directa con `ReadFile` overlapped y timeout de `1000 ms` sobre `HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000` en reposo (`2000 ms` totales):

| Métrica | Valor observado |
| --- | --- |
| `TotalReads` | `32` |
| `syncImmediate` | `32` |
| `asyncWait` | `0` |
| `queueDrain (< 0,25 ms)` | `32` |
| `timeouts` (en `2000 ms`) | `2` |
| `ArrivalDelta` | `avg=0,01 ms`, `p50=0,00 ms`, `p95=0,00 ms`, `p99=0,20 ms`, `max=0,20 ms` |
| `CallWaitMs` | `avg=0,00 ms`, `p50=0,00 ms`, `p95=0,00 ms`, `p99=0,01 ms`, `max=0,01 ms` |

**Conclusión empírica:** Windows `hidclass` entrega **32 reportes acumulados** en el ring buffer de entrada inmediatamente al abrir el handle (`queueDrain=32`), y en reposo no emite nuevos reportes (`timeouts=2`). El `p99 ≈ 264 ms` de Sprint 1 correspondía a la espera/cancelación periódica de `250 ms` seguida de drenaje de cola, **no** a la latencia real del mando ni a una frecuencia real de `127 Hz` en reposo.

### 1.2 Compatibilidad con Microsoft GameInput v4

- Header oficial inspeccionado (en carpeta temporal `scratch`, sin instalar nada en el sistema ni en el repo): **`Microsoft.GameInput` `4.0.306`**, `native/include/GameInput.h` (**MIT**).
- Runtime del host: `C:\Windows\System32\GameInputRedist.dll` **`4.0.306.0`** (`GameInputRedistService` `Running / Automatic`), exporta **`GameInputInitialize`** y `GameInputCreate`.
- `GameInput.dll` inbox (`0.2309.26100.10248`) **no** exporta `GameInputInitialize`.
- **Ningún GUID, IID, struct ni índice de vtable fue inventado:** verificados línea por línea contra `GameInput.h` oficial `4.0.306`.

### 1.3 Defecto crítico detectado y corregido durante el smoke test

Al ejecutar el primer smoke test de `GameInputV4PhysicalCaptureSource`, ambos mandos recibieron erróneamente la misma clave `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)` porque `Win32PnPDeviceEnumerator.BuildDescriptor` consultaba `KeyLocationPaths` primero en el **nodo padre** (`USB\ROOT_HUB30`) en lugar del propio nodo USB (`USB\VID_045E&PID_028E\...`).

**Corrección aplicada:** consultar `KeyLocationPaths` en `devInst` primero y extraer serial también del nodo raíz USB. Verificación posterior:

| Dispositivo | `Origin` | `KeyKind` | `PersistentKey` | `ContainerId` |
| --- | --- | --- | --- | --- |
| `USB\VID_045E&PID_028E\5&230B0289&0&7` | `Physical` | `LocationPath` | `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)` | `{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}` |
| `USB\VID_045E&PID_028E\000000000001` | `Physical` | `LocationPath` | `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` | `{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}` |

### 1.4 Hallazgos adicionales en vivo (GameInput v4)

- Descubrimiento asíncrono por callback (`RegisterDeviceCallback`): `0` dispositivos a `300 ms` y `600 ms`, **`2` dispositivos conectados a `900 ms`**.
- `DeviceId` (`APP_LOCAL_DEVICE_ID` de 32 bytes) distinto para cada mando.
- `DeviceFamily`: `2` (`GameInputFamilyXbox360`).
- `HasXInputIndex`: `False` al momento de la conexión inicial (no se usa como identidad; solo informativo).
- En **reposo (`1500 ms`)**, `RegisterReadingCallback` disparó **`0` callbacks espurios** (comportamiento limpio orientado a eventos, sin drenaje de cola).
- `Global GetCurrentReading(Gamepad)` antes de la llegada de callbacks devuelve `0x838A0003` (`GAMEINPUT_E_READING_NOT_FOUND`).

---

## 2. Archivos creados y modificados

- **Nuevos:**
  - `src/PadForge.Infrastructure/Windows/GameInputStateMapper.cs`
  - `src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs`
  - `src/PadForge.Desktop/ViewModels/CaptureMode.cs`
  - `tests/PadForge.UnitTests/GameInputStateMapperTests.cs`
  - `tests/PadForge.IntegrationTests/GameInputIdentityPipelineTests.cs`
  - `docs/adr/ADR-002-INPUT-CAPTURE.md`
  - `docs/SPRINT_01_1_REPORT.md`
- **Modificados:**
  - `src/PadForge.Infrastructure/PadForge.Infrastructure.csproj` (`AllowUnsafeBlocks=true`)
  - `src/PadForge.Infrastructure/Windows/Win32PnPDeviceEnumerator.cs` (lee `KeyLocationPaths` y serial del propio nodo raíz USB)
  - `src/PadForge.Desktop/ViewModels/MainViewModel.cs` (3 modos: `Simulado`, `GameInput v4`, `Direct HID`)
  - `src/PadForge.Desktop/MainWindow.xaml` (botones de selección de modo y título Sprint 1.1)
  - `src/PadForge.Desktop/App.xaml.cs` (inyección de `GameInputV4PhysicalCaptureSource`)
- **Preservados intactos:**
  - `DirectHidPhysicalCaptureSource.cs` (mantenido como alternativa explícitamente limitada)
  - `scripts/Detect-Gamepads.ps1`, `scripts/Test-XInput.ps1`, `scripts/Test-DeviceIdentity.ps1`
  - Todas las 49 pruebas previas (en verde)

---

## 3. Verificaciones ejecutadas

- `dotnet build PadForge.slnx --configuration Release --no-restore`: **`0` advertencias, `0` errores** (`00:00:02.48`).
- `dotnet test PadForge.slnx --configuration Release --no-build --verbosity minimal`: **`57/57` aprobadas** (`51` unitarias en `125 ms`, `6` integración en `89 ms`).
- Arranque real WPF (`PadForge.Desktop.exe`): `PID 32796`, `Responding: True`, `Title: PADFORGE-IO (Sprint 1.1 — Simulado, GameInput v4 y Direct HID)`, `Handle: 2689668`, `Closed cleanly: True | ExitCode: 0`.
- Escaneo de comentarios en `src/`, `tests/`, `profiles/`: **`0` coincidencias**.

---

## 4. Criterios de aceptación (`PASS` / `FAIL` / `INCONCLUSIVE`)

| Criterio | Estado | Evidencia / Pendiente |
| --- | --- | --- |
| Preservar implementación Direct HID y las 49 pruebas | **`PASS`** | Direct HID intacto; `57/57` pruebas aprobadas (0 regresiones). |
| Validar ABI oficial `Microsoft.GameInput` v4 sin inventar firmas | **`PASS`** | Verificado contra `GameInput.h` oficial `4.0.306` (MIT) y `GameInputRedist.dll 4.0.306.0`. |
| Correlación `DeviceId` + `ContainerId` + `PnpPath` + árbol PnP | **`PASS`** | Ambos mandos resueltos a claves distintas (`USB(2)` y `USB(7)`) con `ContainerId` exacto y `Parent = USB\ROOT_HUB30\...`. |
| Diagnóstico de ráfagas Direct HID (drenaje de cola vs lectura) | **`PASS`** | Probado: 32 reportes drenados síncronamente en `0,01 ms` y 0 reportes en `2000 ms` de reposo. |
| Captura en reposo GameInput v4 sin callbacks espurios | **`PASS`** | `0` callbacks en `1500 ms` de reposo. |
| Compilación sin errores/advertencias y arranque WPF | **`PASS`** | `0` advertencias, `0` errores; WPF OK. |
| LT y RT independientes y **simultáneos** con hardware real | **`INCONCLUSIVE`** | Validado a nivel de API/struct (`float leftTrigger`, `float rightTrigger`) y pruebas unitarias; **requiere prueba manual humana manteniendo ambos gatillos físicamente**. |
| Botones, sticks, cruceta y gatillos en ambos mandos | **`INCONCLUSIVE`** | **Requiere prueba manual humana en WPF (`GameInput v4`).** |
| Desconexión, reconexión e intercambio de puertos USB (2 ↔ 7) | **`INCONCLUSIVE`** | **Requiere prueba manual humana desconectando/intercambiando cables USB.** |
| Cadencia e intervalos bajo actividad continua real | **`INCONCLUSIVE`** | **Requiere prueba manual humana moviendo sticks/gatillos continuamente.** |

---

## 5. Checklist de pruebas manuales solicitadas al usuario

Ejecuta `PadForge.Desktop.exe` (o `dotnet run --project src/PadForge.Desktop/PadForge.Desktop.csproj --configuration Release`), pulsa **`GameInput v4 (LT/RT ind.)`** y verifica:

1. Que aparecen **ambos** mandos con claves distintas `USB(2)` y `USB(7)` tras ~1 segundo.
2. En cada mando por separado: pulsar `A`, `B`, `X`, `Y`, `LB`, `RB`, `Back`, `Start`, `LS`, `RS` y cruceta (`Up/Down/Left/Right`).
3. Presionar **`LT` solo**, **`RT` solo**, y **ambos `LT + RT` simultáneamente** (confirmar que ambos suben a `255` a la vez en estado original).
4. Mover **ambos joysticks** en extremos y confirmar actualización independiente por mando y perfil `Swap A<->B / LT<->RT` en Mando 1.
5. Observar la telemetría `GameInput Cambios (NO E2E)` mientras mueves un stick continuamente durante ~5 s.
6. Desconectar un cable USB (confirmar neutralización a `0` / `DisconnectedNeutralized`), reconectarlo y probar intercambio de puertos 2 ↔ 7.

Detenido a la espera de los resultados de las pruebas físicas manuales y tu aprobación.
