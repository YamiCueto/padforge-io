# PADFORGE-IO — Reporte de Sprint 0 (Fundamentos Arquitectónicos)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fase** | Sprint 0 — Implementación de fundamentos arquitectónicos (modo simulado) |
| **Fecha** | `2026-12-22` |
| **SDK** | .NET `10.0.404` (`global.json`) |
| **Plataforma verificada** | Windows 11 x64, Build `26300` |
| **Veredicto del entregable de Sprint 0 (modo simulado)** | **`PASS`** |
| **Veredicto de integración real / Gates A–E** | **`INCONCLUSIVE` (no ejecutados; permanecen abiertos)** |

> **Alcance explícito:** Este reporte valida exclusivamente los fundamentos arquitectónicos en **modo simulado**. **No** cierra los Gates A–E ni declara validada la integración con hardware real, drivers virtuales, HidHide ni aplicaciones Xbox/UWP.

---

## 1. Archivos creados y estado de archivos existentes

### Archivos existentes preservados sin cambios

- `scripts/Detect-Gamepads.ps1` (intacto)
- `scripts/Test-XInput.ps1` (intacto)
- `docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md` (intacto)

### Archivos creados

- Raíz y configuración: `global.json`, `.gitignore`, `.editorconfig`, `PadForge.slnx`, `README.md`, `AGENTS.md`
- Perfil de ejemplo: `profiles/simulated-default.json`
- `src/PadForge.Domain`: `PadForge.Domain.csproj`, `GamepadButtons.cs`, `TriggerState.cs`, `ThumbstickState.cs`, `GamepadState.cs`, `DeviceOrigin.cs`, `DeviceIdentityKeyKind.cs`, `DeviceDescriptor.cs`, `DeviceIdentity.cs`, `GamepadSample.cs`, `TriggerChannels.cs`, `ButtonMappingRule.cs`, `TriggerMappingRule.cs`, `MappingProfile.cs`
- `src/PadForge.Application`: `PadForge.Application.csproj`, `Contracts/IInputCaptureSource.cs`, `Contracts/IDeviceIdentityResolver.cs`, `Contracts/IMappingEngine.cs`, `Contracts/IVirtualGamepadSink.cs`, `Contracts/IDeviceIsolation.cs`, `Contracts/IProfileStore.cs`, `Models/DeviceCaptureFrame.cs`, `Models/IsolationResult.cs`, `Models/DeviceProcessingStatus.cs`, `Models/DevicePipelineSnapshot.cs`, `Services/DeterministicMappingEngine.cs`, `Services/RemappingCoordinator.cs`
- `src/PadForge.Infrastructure`: `PadForge.Infrastructure.csproj`, `Identity/PnPDeviceIdentityResolver.cs`, `Simulation/SimulatedInputCaptureSource.cs`, `Simulation/SimulatedVirtualGamepadSink.cs`, `Simulation/SimulatedDeviceIsolation.cs`, `Persistence/JsonProfileStore.cs`
- `src/PadForge.Desktop`: `PadForge.Desktop.csproj`, `App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `ViewModels/ObservableObject.cs`, `ViewModels/RelayCommand.cs`, `ViewModels/GamepadCardViewModel.cs`, `ViewModels/MainViewModel.cs`
- `tests/PadForge.UnitTests`: `PadForge.UnitTests.csproj`, `GamepadDomainModelTests.cs`, `PnPDeviceIdentityResolverTests.cs`, `DeterministicMappingEngineTests.cs`, `SimulatedDeviceIsolationTests.cs`, `JsonProfileStoreTests.cs`
- `tests/PadForge.IntegrationTests`: `PadForge.IntegrationTests.csproj`, `SimulatedRemappingPipelineTests.cs`
- Documentación: `docs/ARCHITECTURE.md`, `docs/adr/ADR-001-ARCHITECTURE.md`, `docs/SPRINT_00_REPORT.md`

---

## 2. Decisiones arquitectónicas

1. **Arquitectura Hexagonal estricta** con regla de dependencia verificada sobre los `.csproj`.
2. **Identificación *fail-closed*:** `PnPDeviceIdentityResolver` rechaza nodos virtuales (incluidos aquellos con `VID_045E&PID_028E` bajo `ROOT\SYSTEM\*`, `ROOT\USB\*`, `VHF\*` o `SWD\SYNTHETICGAMEPADENUM`), nodos ambiguos y seriales tipo placeholder (`000000000001`), degradando a `LocationPath` sin usar `VID:PID` ni índices XInput.
3. **Neutralización ante desconexión o desaparición:** `RemappingCoordinator` envía `GamepadState.Neutral` al sink virtual si el dispositivo reporta `IsConnected = false` o deja de aparecer en el frame siguiente.
4. **Separación entrada/salida:** las salidas virtuales usan el identificador lógico `virtual:{PersistentKey}`.
5. **Backends reales diferidos:** ni `ViGEmBus` ni `VIIPER + usbip-win2` han sido seleccionados definitivamente.
6. **Sin comentarios en código fuente:** verificación automatizada sobre `src/`, `tests/` y `profiles/` arrojó `0` coincidencias.

---

## 3. Dependencias y licencias

| Paquete / Runtime | Proyectos | Versión | Licencia | Comercial |
| --- | --- | --- | --- | --- |
| .NET 10 BCL / `System.Text.Json` | Todos (`src/*`, `tests/*`) | SDK `10.0.404` | MIT | No |
| WPF (`net10.0-windows`) | `PadForge.Desktop` | Runtime .NET 10 | MIT | No |
| `Microsoft.NET.Test.Sdk` | `UnitTests`, `IntegrationTests` | `17.14.1` | MIT | No |
| `xunit` | `UnitTests`, `IntegrationTests` | `2.9.3` | Apache-2.0 | No |
| `xunit.runner.visualstudio` | `UnitTests`, `IntegrationTests` | `3.1.0` | Apache-2.0 | No |

Ninguno de los 4 proyectos productivos tiene paquetes NuGet de terceros.

---

## 4. Resultados reales de compilación, pruebas y verificación

### Restauración y compilación (`Release`)

- `dotnet restore PadForge.slnx`: **OK** (exit code `0`; todos los proyectos actualizados).
- `dotnet build PadForge.slnx --configuration Release --no-restore` (`TreatWarningsAsErrors=true`): **`Compilación correcta. 0 Advertencia(s), 0 Errores`**, tiempo `00:00:02.00`.

### Pruebas (`dotnet test PadForge.slnx --configuration Release --no-build --verbosity normal`)

| Proyecto | Ejecutadas | Aprobadas | Fallidas | Tiempo |
| --- | --- | --- | --- | --- |
| `PadForge.UnitTests` | `30` | `30` | `0` | `0,9041 s` |
| `PadForge.IntegrationTests` | `4` | `4` | `0` | `0,8804 s` |
| **Total** | **`34`** | **`34`** | **`0`** | — |

### Verificación de arranque real WPF

- Ejecutable: `src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe`
- Resultado observado tras 3 s de ejecución:
  - `PID`: `29364`
  - `HasExited`: `False`
  - `Responding`: `True`
  - `MainWindowTitle`: `PADFORGE-IO (Modo Simulado - Sprint 0)`
  - `MainWindowHandle`: `1313114`
  - Cierre ordenado (`CloseMainWindow()`): `Closed cleanly: True | ExitCode: 0`

### Verificación de regla de dependencia hexagonal

- `PadForge.Domain.csproj` → sin referencias, sin paquetes.
- `PadForge.Application.csproj` → `PadForge.Domain.csproj`, sin paquetes.
- `PadForge.Infrastructure.csproj` → `PadForge.Application.csproj`, `PadForge.Domain.csproj`, sin paquetes.
- `PadForge.Desktop.csproj` → `PadForge.Application.csproj`, `PadForge.Infrastructure.csproj`, `PadForge.Domain.csproj`, sin paquetes.
- `PadForge.UnitTests.csproj` / `PadForge.IntegrationTests.csproj` → `Domain`, `Application`, `Infrastructure` + xUnit/Test.Sdk.

### Verificación de cero comentarios en código

- Escaneo de `*.cs`, `*.xaml`, `*.csproj`, `*.json` en `src/`, `tests/` y `profiles/` (excluyendo `bin/` y `obj/`): **`0` coincidencias**.

---

## 5. Riesgos abiertos y limitaciones

### Limitaciones del Sprint 0 actual

- No hay captura real de hardware (ni XInput ni GameInput ni HID directo).
- No hay emulación real de Xbox 360 virtual.
- No hay aislamiento real de dispositivos (HidHide no está instalado en el host).
- La UI WPF únicamente visualiza datos simulados generados por `SimulatedInputCaptureSource`.
- `PnPDeviceIdentityResolver` opera sobre `DeviceDescriptor`; aún no consulta `CfgMgr32`/`SetupAPI` reales.

### Riesgos abiertos heredados de la revisión técnica (Gates A–E pendientes)

- **Gate A (Identidad):** validar intercambio real entre puertos 2 y 7 y nodos bajo `ROOT\SYSTEM\0002`, `ROOT\SYSTEM\0004`, `ROOT\USB\0000` y `ROOT\USB\0001`.
- **Gate B (Emulación):** resolver coexistencia `usbip2_ude` + `usbipne_ude`, evaluar deuda EOL de `ViGEmBus 1.21.442.0` e incompatibilidad CLI DS4Windows Nexus/VIIPER, y medir latencia P50/P95/P99.
- **Gate C (Duplicados & Bucles):** validar ocultamiento real (HidHide v1.5.230 o alternativa) en juegos Win32 y apps Xbox/UWP/Game Bar.
- **Gate D (Slots XInput):** validar comportamiento ante el límite de 4 slots con los 2 mandos Bluetooth presentes.
- **Gate E (Seguridad):** definir privilegios mínimos, binding exclusivamente en loopback para VIIPER y trazabilidad de licencias/binarios (`GPL-3.0`).

---

## 6. Criterios de aceptación de Sprint 0

| Criterio | Estado | Evidencia |
| --- | --- | --- |
| Repositorio Git inicializado (sin push) | **`PASS`** | `git init -b main` ejecutado. |
| `README.md`, `AGENTS.md`, `.gitignore`, `.editorconfig`, `global.json`, `PadForge.slnx` | **`PASS`** | Archivos creados y validados. |
| Estructura `src/`, `tests/`, `docs/adr/`, `docs/reviews/`, `profiles/`, `scripts/` | **`PASS`** | Estructura creada; scripts originales intactos. |
| Cumplimiento de regla de dependencia hexagonal | **`PASS`** | Verificado en los 6 `.csproj`. |
| Modelos de dominio y 5 contratos mínimos (+ `IProfileStore`) | **`PASS`** | Implementados en `Domain` y `Application`. |
| Adaptadores simulados, motor determinista y WPF MVVM funcional | **`PASS`** | Compilado sin advertencias y arranque WPF verificado. |
| Pruebas unitarias e integración en verde | **`PASS`** | `34/34` aprobadas (`30` unitarias + `4` integración). |
| Sin drivers instalados, sin cambios de registro, sin tocar reWASD, sin push | **`PASS`** | Restricciones respetadas íntegramente. |
| Integración real con hardware / Gates A–E | **`INCONCLUSIVE`** | Fuera de alcance de Sprint 0; no simulados como cerrados. |

## 7. Veredicto final

- **Fundamentos arquitectónicos en modo simulado (Sprint 0):** **`PASS`**
- **Preparación para remapeo productivo con hardware real:** **`INCONCLUSIVE`** (pendiente de revisión humana y ejecución de PoCs para Gates A–E).

Trabajo de Sprint 0 finalizado. Detenido a la espera de revisión humana.
