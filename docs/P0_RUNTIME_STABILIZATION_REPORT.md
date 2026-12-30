# PADFORGE-IO — Informe de Estabilización P0

Fecha: 2026-12-29
Commit base: `963e3d5`
Estado de revisión: **LISTO PARA NUEVA REVISIÓN INDEPENDIENTE**

## 1. Resumen ejecutivo

Se ejecutó el ciclo de estabilización **P0** sobre los **14 hallazgos** (`2` críticos, `5` altos, `5` medios y `2` bajos) reportados por la auditoría independiente de Codex, conservando las optimizaciones válidas previas (deduplicación de reportes idénticos, protección `AddRef`/`Release` y telemetría periódica) y respetando estrictamente la arquitectura hexagonal y la regla de cero comentarios.

- Compilación `Release` de `PadForge.slnx`: **0 errores, 0 advertencias**.
- Compilación `Release` de `PadForge.IsolationProbe`: **0 errores, 0 advertencias**.
- Pruebas automatizadas `Release`: **192/192 aprobadas** (`185` unitarias + `7` integración; `+11` nuevas pruebas P0 respecto a las `181` previas).
- Escaneo de comentarios (`src/`, `tests/`, `tools/`): **`ZERO COMMENTS FOUND`**.
- **Rectificación del informe anterior:** se actualizó [CRITICAL_RUNTIME_STABILITY_REPORT.md](file:///c:/Users/YAMI/projects/padforge-io/docs/CRITICAL_RUNTIME_STABILITY_REPORT.md) para dejar explícito que el evento NVIDIA `LKD_0x141` solo identifica un *timeout* gráfico (no su causa subyacente), que la ausencia de registros de PADFORGE no demuestra por sí sola que el proceso estuviera cerrado, y que la causa raíz del congelamiento permanece **PENDIENTE**.

## 2. Matriz de trazabilidad de los 14 hallazgos

| ID | Severidad | Evidencia | Corrección | Prueba | Estado |
|---|---|---|---|---|---|
| C-01 | Crítica | `Dispose()` retenía `_lifecycleGate` durante `UnregisterCallback`, susceptible a bloqueo AB-BA con callbacks `OnDeviceEvent` que esperan ese lock. | Cierre por fases en `GameInputDeviceRegistry.DisposePhased`: fase 1 marca `_disposed` y captura handles/tokens bajo `_lifecycleGate`; fase 2 ejecuta `UnregisterCallback` **fuera** del lock conservando delegados vivos; fase 3 limpia tablas y libera COM **fuera** del lock. | `C01_DisposePhased_ConcurrentWithConnectionCallback_DoesNotDeadlockAndReleasesAllRefs` | **FIXED (test determinista)** |
| C-02 | Crítica | `GetRawInputDeviceList` y `GetRawInputDeviceInfoW` no validaban retornos `(uint)-1`, `Marshal.GetLastWin32Error()` ni fallos parciales/cambios de topología. | Nuevo `RawInputEnumerator` con validación de todos los retornos y errores Win32, distinción entre lista vacía válida vs error/parcial y hasta 3 reintentos ante `ERROR_INSUFFICIENT_BUFFER` (`122`). Todo fallo o parcialidad fuerza `INCONCLUSIVE_RAWINPUT_ENUM_ERROR` (`EXIT=2`), nunca `PASS`. | `C02_RawInputEnumerator_HandlesCountFailurePartialFailureRetryAndValidEmpty` | **FIXED (test determinista)** |
| A-01 | Alta | Lecturas pendientes de `GetCurrentReading` podían confirmar estado obsoleto tras una reconexión concurrente. | `ConnectionGeneration` monotónico por `TrackedEntry` incrementado en cada conexión/reconexión y desconexión; `TryAcquireForRead` captura puntero COM, descriptor y generación de forma coherente y `TryCommitReading` descarta resultados de generaciones anteriores. | `A01_A04_ReconnectDuringPendingReadAndStaleQueuedEvents_DiscardsOldGeneration` | **FIXED (test determinista)** |
| A-02 | Alta | Tras 3 fallos consecutivos de neutralización, `ProcessOnceAsync` seguía reportando `DisconnectedNeutralized` dejando botones potencialmente presionados. | Nuevo flujo `TryNeutralizeOrRemoveAsync` + `TryControlledRemoveAfterFailureAsync`: agota reintentos y desconecta controladamente la salida virtual (`NeutralizeFailedRemoved`). Si `RemoveAsync` también falla, retiene seguimiento, marca `NeutralizeFaulted` e invoca `_onRouteFaulted` → `OperationalMode.RecoveryRequired`. Nunca declara `DisconnectedNeutralized` sin éxito real. | `A02_ThreeConsecutiveNeutralizeFailures_RemovesVirtualAndDoesNotReportNeutralized`, `A02_ThreeNeutralizeFailuresAndFailedRemove_MarksRouteFaultedAndNotifies` | **FIXED (test determinista)** |
| A-03 | Alta | Una excepción en `SubmitAsync` del mando 1 abortaba `ProcessOnceAsync` e impedía procesar pulsaciones, liberaciones y desconexiones del mando 2. | Aislamiento de fallos de `SubmitAsync` por dispositivo (`DeviceProcessingStatus.SubmitFailed`) preservando cancelación cooperativa (`OperationCanceledException`), registro en `EngineMetrics.SubmitErrors` y continuidad del mando 2. La propagación de fallo en `EnsureCreatedAsync` se preservó para respetar el contrato fail-fast de Sprint 4.2. | `A03_PersistentSubmitFailureOnPad1_DoesNotBlockPad2`, `RemappingCoordinator_RetriesSubmitAfterTransientSubmitFailure` | **FIXED (test determinista)** |
| A-04 | Alta | Eventos encolados por callbacks podían pertenecer a una conexión previa y reintroducirse tras una reconexión. | Cada frame encolado lleva `ConnectionGeneration`; `TryEnqueueReadingFromCallback` verifica conexión/puntero/generación, y `DrainEventsForGeneration` descarta todo frame de generaciones anteriores. | `A01_A04_ReconnectDuringPendingReadAndStaleQueuedEvents_DiscardsOldGeneration` | **FIXED (test determinista)** |
| A-05 | Alta | `IsolationProbe` mezclaba `AccessDenied` con `NotFound`, no verificaba solapamiento físico/virtual ni unicidad por dispositivo, y `CaptureSessionService` aceptaba `ExitCode=0` con JSON vacío/inválido. | `Program.cs` separa `AccessDenied` de `NotFound`, cuenta IDs únicos con `HashSet`, detecta `HasIdentityOverlap` y reporta `INCONCLUSIVE_API_ERROR` si `DirectInput8`/`WinMM` fallan. Nuevo `ExternalProbeResultParser.Parse` exige JSON válido, esquema completo y coherencia total de cada capa para aceptar `EXIT=0`. | `A05_ExternalProbeResultParser_RejectsExitZeroWithInvalidOrIncompleteJson`, `GameModeOrchestrator_RawInputPending_OnlyAllowsSupervisedWhenOptedIn_AndNeverClaimsGameModePass` | **FIXED (test determinista)** |
| M-01 | Media | `System.Threading.Timer` no cancelaba ni esperaba callbacks en vuelo al detener/reiniciar sesiones de telemetría. | Nuevo `RateLimitedHealthReporter` basado en `PeriodicTimer` por sesión con `CancellationTokenSource`, etiqueta `healthSession`, espera acotada (`StopAsync`) antes de iniciar la siguiente sesión y disposición ordenada. | `M01_B01_HealthReporter_WaitsForInFlightPreventsCrossSessionAndRateLimitsErrors` | **FIXED (test determinista)** |
| M-02 | Media | Dos cachés de deduplicación independientes (`RemappingCoordinator` y `ViGEmVirtualGamepadSink`) podían desincronizarse al recrear una salida virtual con el mismo ID lógico. | Autoridad única de deduplicación en `RemappingCoordinator` acoplada a `_virtualGenerationById` + `NotifyVirtualRecreated(virtualId)`. Se eliminó la caché duplicada `_lastSubmittedStates` en `ViGEmVirtualGamepadSink`. | `M02_B02_RecreatedVirtualInvalidatesDedupAndTracksDifferentiatedMetrics` | **FIXED (test determinista)** |
| M-03 | Media | Tras errores de lectura seguidos de `ReadingNotFound`, un botón podía permanecer retenido indefinidamente. | `ConsecutiveErrorSinceTick` y caducidad `errorExpiryDuration` (`250 ms` por defecto) en `GameInputDeviceRegistry`: `TryHandleReadingNotFound` escala a `PersistentError` + `GamepadState.Neutral` si hubo error previo vencido, sin afectar botones legítimamente mantenidos en estado sano (`Idle`). | `M03_M04_DefersPnPEnrichmentAndExpiresHeldStateAfterReadError` | **FIXED (test determinista)** |
| M-04 | Media | `OnDeviceEvent` invocaba `_pnpEnumerator.BuildDescriptor` (consultas PnP/registro) directamente en el hilo del callback nativo de GameInput. | `OnDeviceEvent` solo lee metadatos COM ligeros; `OnDeviceDisconnected` no consulta PnP; `EnsurePnPEnriched` ejecuta el enriquecimiento PnP en el hilo del motor usando únicamente strings inmutables (`InstanceId`, `DevicePath`) sin trasladar referencias COM entre hilos. | `M03_M04_DefersPnPEnrichmentAndExpiresHeldStateAfterReadError` | **FIXED (test determinista)** |
| M-05 | Media | `_realRoutingEngine.StartAsync` comenzaba a emitir entradas de juego antes de verificar el aislamiento externo en `enableIsolation == true`. | Creación de salidas virtuales neutrales, espera breve y verificación de aislamiento primero; `GameModeOrchestrator.FinalizeIsolationAsync` ahora invoca `enableRoutingAfterIsolationAsync` **únicamente** tras `PASS` o *opt-in* explícito de diagnóstico supervisado con `RawInputAccessBlocked == true`. | `M05_GameModeOrchestrator_EnablesRoutingOnlyAfterIsolationPassOrSupervisedOptIn` | **FIXED (test determinista)** |
| B-01 | Baja | `EmitHealthSnapshot` silenciaba excepciones con `catch {}` vacío. | `RateLimitedHealthReporter` contabiliza `ErrorCount` y reporta `Diagnostics.HealthSnapshotError` con *cooldown* acotado (5 min por defecto) para dar observabilidad sin inundar el logger. | `M01_B01_HealthReporter_WaitsForInFlightPreventsCrossSessionAndRateLimitsErrors` | **FIXED (test determinista)** |
| B-02 | Baja | Faltaban métricas diferenciadas para distinguir envíos efectivos, omitidos, inicializaciones, neutralizaciones, eliminaciones tras fallo y errores. | Extendido `EngineMetrics` / `EngineMetricsSnapshot` (`EffectiveSubmits`, `SkippedUnchangedSubmits`, `VirtualInitializations`, `NeutralizationsSucceeded`, `VirtualRemovalsAfterFailure`, `SubmitErrors`) y contadores en `ViGEmVirtualGamepadSink` (`InitializedCount`, `SubmitCount`, `NeutralizeCount`, `RemovedCount`), incluidos en `HealthSnapshot`. | `M02_B02_RecreatedVirtualInvalidatesDedupAndTracksDifferentiatedMetrics` | **FIXED (test determinista)** |

## 3. Archivos creados y modificados

**Nuevos:**
- `src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs`
- `src/PadForge.Infrastructure/Windows/RawInputEnumerator.cs`
- `src/PadForge.Application/Services/ExternalProbeResultParser.cs`
- `src/PadForge.Application/Services/RateLimitedHealthReporter.cs`
- `tests/PadForge.UnitTests/P0RuntimeStabilizationTests.cs`
- `docs/P0_RUNTIME_STABILIZATION_REPORT.md`

**Modificados:**
- `src/PadForge.Application/Models/DeviceCaptureFrame.cs`
- `src/PadForge.Application/Models/DeviceProcessingStatus.cs`
- `src/PadForge.Application/Models/EngineMetricsSnapshot.cs`
- `src/PadForge.Application/Services/EngineMetrics.cs`
- `src/PadForge.Application/Services/GameModeOrchestrator.cs`
- `src/PadForge.Application/Services/RemappingCoordinator.cs`
- `src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs`
- `src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs`
- `src/PadForge.Desktop/Services/CaptureSessionService.cs`
- `tools/PadForge.IsolationProbe/Program.cs`
- `tests/PadForge.UnitTests/EngineStabilizationTests.cs`
- `tests/PadForge.UnitTests/LoggingAndIsolationClassificationTests.cs`
- `docs/CRITICAL_RUNTIME_STABILITY_REPORT.md`

## 4. Defectos confirmados vs riesgos de análisis estático

- **Confirmados mediante pruebas deterministas:** todos los comportamientos cubiertos en la matriz anterior (C-01, C-02, A-01, A-02, A-03, A-04, A-05, M-01, M-02, M-03, M-04, M-05, B-01, B-02) disponen ahora de pruebas reproducibles en `PadForge.UnitTests`.
- **No probados todavía en hardware real / vivo:**
  - Ejecución en vivo de `GameInputRedist.dll` bajo *hotplug* físico repetido y cierre simultáneo.
  - Ejecución en vivo de `PadForge.IsolationProbe.exe` con ambos Data Frog S80 y HidHide activo.
  - Prueba controlada de estabilidad de 30 y 90 minutos en eFootball.
  - Causa raíz exacta de los eventos `LKD_0x141` y `Event 26` (**PENDIENTE**).

## 5. Resultados de validación

| Comprobación | Resultado |
|---|---|
| `dotnet build PadForge.slnx --configuration Release` | **PASS** — `0` errores, `0` advertencias (`4.22 s`) |
| `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release` | **PASS** — `0` errores, `0` advertencias (`0.96 s`) |
| `PadForge.UnitTests` (Release) | **PASS** — `185/185` (`360 ms`) |
| `PadForge.IntegrationTests` (Release) | **PASS** — `7/7` (`76 ms`) |
| Total pruebas automatizadas | **PASS** — **`192/192` aprobadas** |
| Escaneo de comentarios (`src/`, `tests/`, `tools/`) | **PASS** — `ZERO COMMENTS FOUND` |
| Pruebas físicas / hardware / eFootball | **NO EJECUTADAS** (requieren validación manual en P2) |

## 6. Riesgos pendientes y exclusiones de alcance

- **Fuera de alcance de P0 (diferido a P1):** asistente interactivo `WM_INPUT` para resolver `GAME_MODE_RAWINPUT_ENUM_VISIBLE` y refactorización completa de sesiones virtuales.
- **No ejecutado:** no se modificaron drivers, registro de Windows, NVIDIA, Armoury Crate ni archivos del juego; no se inició eFootball; no se generó instalador `beta.3`; no se realizaron commits ni push.
- **Nota de integración:** `RemappingCoordinator` propaga fallos de `EnsureCreatedAsync` (fail-fast de Sprint 4.2) mientras aísla fallos de `SubmitAsync` y `NeutralizeAsync` por dispositivo.
