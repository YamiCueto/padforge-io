# PADFORGE-IO — Reporte de Sprint 2 (Emulación Real Experimental Xbox 360)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fase** | Sprint 2 — Emulación real experimental de mandos Xbox 360 virtuales |
| **Fecha** | `2026-12-22` |
| **Baseline** | Sprint 1.1 (`57/57` pruebas, `0` errores, `0` advertencias) |
| **Compilación final (`Release`)** | **`0` advertencias, `0` errores** (`TreatWarningsAsErrors=true`) |
| **Pruebas automatizadas finales** | **`58/58` aprobadas, `0` fallidas** (`52` unitarias + `6` integración) |
| **Veredicto técnico Sprint 2** | **`PASS`** (alcance experimental aislado, sin vincular a entrada física) |
| **Selección de backend definitivo** | **`INCONCLUSIVE` (ViGEmBus NO seleccionado definitivamente)** |

---

## 1. Investigación del contador elevado de neutralizaciones (Actividad 14)

**Causa raíz confirmada en código (`RemappingCoordinator.cs`):**

- `_activeVirtualDeviceIds` no registraba si un dispositivo virtual ya había sido neutralizado.
- Mientras un dispositivo reportaba `IsConnected == false` o estaba ausente del frame actual (por ejemplo, durante la ventana de ~`900 ms` de arranque asíncrono o tras una desconexión), `RemappingCoordinator.ProcessOnceAsync` invocaba `IVirtualGamepadSink.NeutralizeAsync` **en cada tick (~`16 ms`, ~`62` llamadas/s redundantes)**.
- **Corrección implementada:** se añadió `_neutralizedVirtualDeviceIds` (`HashSet<string>`). Ahora `NeutralizeAsync` solo se invoca en la **transición real** de estado activo a neutralizado/desconectado, y se vuelve a armar al recibir datos activos (`SubmitAsync`).
- **Prueba automatizada añadida:** `NeutralizeTransitionTests.Coordinator_NeutralizesOnlyOncePerDisconnectAndReArmsOnReconnect` verifica exactamente `1` llamada por transición de desconexión/desaparición.

---

## 2. Auditoría de solo lectura de ViGEmBus y cliente .NET

- `C:\Windows\System32\drivers\ViGEmBus.sys` **`1.21.442.0`**, `Running / System`, firma Authenticode **`Valid`** (`Microsoft Windows Hardware Compatibility Publisher`, `NotAfter: 2023-01-06`).
- PnP: `ROOT\SYSTEM\0002` (`OK`), interfaz `\\?\ROOT#SYSTEM#0002#{96e42b22-f5e9-42f8-b043-ed0f932f014f}`.
- Updater heredado: **ausente** en carpetas `Nefarius Software Solutions` (`Program Files`, `Program Files (x86)`, `ProgramData`, `AppData`), servicios, tareas programadas y claves de registro consultadas en solo lectura. No se detectó riesgo activo de actualización insegura en este host.
- Paquete .NET oficial evaluado y añadido **únicamente** a `PadForge.Infrastructure.csproj`: **`Nefarius.ViGEm.Client` `1.21.256`** (MIT, `2023-02-05`, `.NETStandard2.0`, `0` dependencias transitivas).

---

## 3. Archivos creados y modificados

- **Nuevos:**
  - `src/PadForge.Infrastructure/Windows/VirtualSinkLifecycleEvent.cs`
  - `src/PadForge.Infrastructure/Windows/ViGEmReportMapper.cs`
  - `src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs`
  - `tests/PadForge.UnitTests/NeutralizeTransitionTests.cs`
  - `docs/adr/ADR-003-VIRTUAL-OUTPUT.md`
  - `docs/reviews/GATE_B_VIRTUAL_EMULATION.md`
  - `docs/SPRINT_02_REPORT.md`
- **Modificados:**
  - `src/PadForge.Infrastructure/PadForge.Infrastructure.csproj` (`Nefarius.ViGEm.Client 1.21.256`)
  - `src/PadForge.Application/Services/RemappingCoordinator.cs` (deduplicación de neutralizaciones por transición)
  - `src/PadForge.Desktop/ViewModels/MainViewModel.cs` (comandos manuales aislados de laboratorio virtual + limpieza en `Dispose`)
  - `src/PadForge.Desktop/MainWindow.xaml` (controles manuales de laboratorio virtual)
  - `src/PadForge.Desktop/App.xaml.cs` (inyección de `ViGEmVirtualGamepadSink`)
- **Preservados intactos:**
  - `PadForge.Domain` y `PadForge.Application` sin referencias a ViGEm.
  - `SimulatedVirtualGamepadSink` conservado como salida por defecto.
  - `scripts/Detect-Gamepads.ps1`, `scripts/Test-XInput.ps1`, `scripts/Test-DeviceIdentity.ps1`.
  - Sin vincular entrada física a salida virtual real; sin inicio automático; sin pruebas en eFootball.

---

## 4. Resultados de validación y pruebas

### Compilación y pruebas automatizadas

- `dotnet restore PadForge.slnx`: OK.
- `dotnet build PadForge.slnx --configuration Release --no-restore`: **`0` advertencias, `0` errores** (`00:00:02.87`).
- `dotnet test PadForge.slnx --configuration Release --no-build --verbosity minimal`: **`58/58` aprobadas, `0` fallidas** (`52` unitarias en `147 ms`, `6` integración en `101 ms`).

### Validación experimental en vivo (`ViGEmBus` + `XInput` + `PnP` + `GameInput v4`)

- **1 mando virtual:** `XInput` `3/4` (`Slot 2`: `0x1100`, `LT=255`, `RT=64`, `LS=(16000,-16000)`, `RS=(-8000,8000)`); `PnP` `IG_02` bajo `ROOT\SYSTEM\0002` → `VirtualKnown | Eligible=False`; `GameInput v4` → `IgnoredVirtual | Eligible=False`; tras `RemoveAsync`: `2/4` XInput, `2` PnP físicos.
- **2 mandos virtuales simultáneos:** `XInput` `4/4` (`Slot 2`: `0x1000`, `LT=255`, `RT=0`, `LS=(20000,0)`, `RS=(0,0)`; `Slot 3`: `0x8000`, `LT=0`, `RT=255`, `LS=(0,0)`, `RS=(0,-20000)`); `PnP` (`IG_02` y `IG_05` bajo `ROOT\SYSTEM\0002`) y `GameInput v4` excluyeron ambos como `VirtualKnown / IgnoredVirtual`; post-cleanup: **`2/4` XInput, `2` PnP físicos, `0` residuales**.

### Arranque WPF, dependencias y cero comentarios

- `PadForge.Desktop.exe`: `PID 43300`, `Responding: True`, `Title: PADFORGE-IO (Sprint 2 — Lab Virtual ViGEmBus Aislado)`, `Handle: 921054`, `Closed cleanly: True | ExitCode: 0`.
- Regla de dependencia hexagonal: verificada en los 6 `.csproj` (`Nefarius.ViGEm.Client` presente exclusivamente en `PadForge.Infrastructure`).
- Comentarios en `src/`, `tests/`, `profiles/`: **`0` coincidencias**.

---

## 5. Criterios de aceptación

| Criterio | Estado | Evidencia |
| --- | --- | --- |
| Crear 1 mando Xbox 360 virtual reconocido por Windows | **`PASS`** | Validado en XInput (`3/4`), PnP y GameInput v4. |
| Crear 2 mandos virtuales independientes | **`PASS`** | Validado en XInput (`4/4`) con estados distintos. |
| Emitir botones, sticks y gatillos controlados y verificarlos en XInput | **`PASS`** | Valores exactos confirmados en ambos mandos. |
| Excluir mandos virtuales de la captura física | **`PASS`** | Ambos rechazados como `VirtualKnown / IgnoredVirtual`. |
| Neutralizar y eliminar sin dispositivos residuales | **`PASS`** | Post-cleanup `2/4` XInput, `2` PnP físicos, 15 eventos registrados sin errores. |
| Investigar y corregir contador elevado de neutralizaciones | **`PASS`** | Causa raíz confirmada y corregida; test `NeutralizeTransitionTests` aprobado. |
| Todas las pruebas automatizadas en verde y 0 warnings/errors | **`PASS`** | `58/58` aprobadas; `0` advertencias, `0` errores. |
| Sin instalar drivers, sin tocar registro/reWASD, sin eFootball, sin push | **`PASS`** | Restricciones respetadas íntegramente. |
| Gate B completo (30 min soak, latencia E2E, elección final de backend) | **`INCONCLUSIVE`** | Diferido; ViGEmBus no se selecciona definitivamente. |

Detenido a la espera de revisión humana.
