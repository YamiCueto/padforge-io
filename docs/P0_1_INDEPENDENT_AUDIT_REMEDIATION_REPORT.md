# PADFORGE-IO — Informe de Remediación de Auditoría Independiente (P0.1)

Fecha: 2026-12-29
Commit auditado (línea base): `c8ac2187152f2af2453586b65fdcaf65576691a1`
Línea base de pruebas previa: `192/192`
Resultado actual de pruebas: **`207/207`** (`200` unitarias + `7` integración)
Estado: **LISTO PARA NUEVA AUDITORÍA INDEPENDIENTE (sin empaquetar `beta.3`)**

## 1. Matriz de trazabilidad de hallazgos

| ID | Severidad | Causa técnica original | Archivos corregidos | Pruebas de regresión | Estado |
|---|---|---|---|---|---|
| **C-01** | Crítica | `ViGEmVirtualGamepadSink.RemoveAsync` / `RemoveAllAsync` eliminaban la entrada de `_controllers` antes de confirmar `Disconnect()` y `SafeDisconnect()` silenciaba excepciones. `CaptureSessionService` y `GameModeOrchestrator` no marcaban `RecoveryRequired` por salidas virtuales residuales ni conservaban su registro como virtuales propios. | [IViGEmControllerFactory.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/IViGEmControllerFactory.cs), [ViGEmVirtualGamepadSink.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs), [GameModeOrchestrator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/GameModeOrchestrator.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs), [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs) | `C01_ViGEmSink_DisconnectFailure_RetainsControllerPropagatesErrorAndRecoversOnRetry`, `C01_ViGEmSink_RemoveAll_PartialFailure_RemovesHealthyAndRetainsFailed`, `C01_CleanupWithResidualVirtuals_StillRestoresHidHideAndSetsRecoveryRequired` | **Corregido en código; pendiente de validación física** |
| **C-02** | Crítica | `tools/PadForge.IsolationProbe/Program.cs` deduplicaba mediante `seenPhysicalIds` y descartaba el resultado de apertura de interfaces HID secundarias del mismo dispositivo físico. `DirectInput8` y `WinMM` tampoco validaban adecuadamente códigos de retorno de enumeración. | [IsolationProbeEvaluator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/IsolationProbeEvaluator.cs), [Program.cs](file:///c:/Users/YAMI/projects/padforge-io/tools/PadForge.IsolationProbe/Program.cs) | `C02_IsolationProbeEvaluator_TwoInterfacesSameDevice_OneDeniedOneOpened_ReturnsFail`, `C02_IsolationProbeEvaluator_TwoInterfacesSameDevice_OneDeniedOneNotFound_BlocksPass` | **Corregido en código; pendiente de validación física** |
| **A-01** | Alta | `EnsureInitialized()` podía registrar callbacks nativos mientras `Dispose()` liberaba el registro; `SetRuntimeHandles()` retornaba sin asumir propiedad ni liberar handles/tokens COM. Múltiples `Dispose()` concurrentes no esperaban finalización de `UnregisterCallback`. | [GameInputDeviceRegistry.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs), [GameInputV4PhysicalCaptureSource.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs) | `A01_GameInputSource_InitializeConcurrentWithDispose_ReleasesExactlyOnceWithoutDeadlock`, `A01_GameInputSource_ConcurrentMultipleDisposeCalls_WaitSafelyAndReleaseOnce` | **Corregido en código; pendiente de validación física** |
| **A-02** | Alta | Ante fallos persistentes de `SubmitAsync()`, la ruta afectada conservaba indefinidamente el último estado enviado, sin umbral de retirada, cuarentena anti-recreación ni *rate-limit* de logs. | [RemappingCoordinator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/RemappingCoordinator.cs), [RemappingEngineService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/RemappingEngineService.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | `A02_PressedButtonFollowedByPersistentSubmitFailures_QuarantinesWithoutInfiniteRecreateAndRateLimitsLogs`, `A02_PersistentSubmitFailureOnPad1WithFailedRemove_CallsOnRouteFaultedAndKeepsPad2Running` | **Corregido en código; pendiente de validación física** |
| **A-03** | Alta | `ExternalProbeResultParser` no versionaba el esquema ni validaba completamente GameInput, interfaces HID, correspondencia de `ExitCode`/`Verdict`/`ExpectedMode`, contadores negativos ni `AllNonRawLayersIsolated` antes de autorizar diagnóstico supervisado. | [GameModeResults.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/GameModeResults.cs), [ExternalProbeResultParser.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/ExternalProbeResultParser.cs), [GameModeOrchestrator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/GameModeOrchestrator.cs), [Program.cs](file:///c:/Users/YAMI/projects/padforge-io/tools/PadForge.IsolationProbe/Program.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | `A03_ExternalProbeResultParser_RejectsContradictoryGameInputAndPreventsSupervisedFalsePositive`, `A03_GameModeOrchestrator_BlocksSupervisedWhenAllNonRawLayersNotIsolated`, `A05_ExternalProbeResultParser_RejectsExitZeroWithInvalidOrIncompleteJson` | **Corregido en código; pendiente de validación física** |
| **A-04** | Alta | `OnDeviceDisconnected` mediante identidad alternativa podía desconectar una conexión nueva ante un evento tardío de un puntero anterior. El drenaje de cola capturaba generación y vaciaba fuera del mismo bloqueo. No se rechazaban timestamps regresivos dentro de la misma generación. | [GameInputDeviceRegistry.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs), [GameInputV4PhysicalCaptureSource.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs) | `A04_LateDisconnectForPreviousPointer_DoesNotAffectReconnectedDevice`, `A04_DrainEvents_OnlyReturnsCurrentGenerationAndRejectsOlderTimestamps` | **Corregido en código; pendiente de validación física** |

## 2. Revisiones complementarias (Sección 4)

| Elemento | Evidencia / Cambio aplicado | Archivo(s) | Prueba |
|---|---|---|---|
| `ReadingNotFound` persistente sin error previo | Se añadió `ReadingNotFoundSinceTick` y `readingNotFoundExpiryDuration` (`500 ms` por defecto). Si un botón no neutral permanece bajo `ReadingNotFound` pasado el umbral (incluso con `ConsecutiveErrors == 0`), escala a `PersistentError` + `GamepadState.Neutral`. Un botón mantenido sano (`hr == 0` → `TryCommitReading`) no se ve afectado. | [GameInputDeviceRegistry.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs) | `Section4_ReadingNotFoundPersistingWithoutPriorError_ExpiresHeldButtonToNeutral` |
| Aislamiento de telemetría tras timeout de detención | Se añadió `_activeGeneration` en `RateLimitedHealthReporter` y parámetro `stopTimeout` (`3 s` por defecto). Los ticks o errores tardíos de una sesión expirada se descartan sin incrementar `_errorCount` ni invocar callbacks de la nueva sesión. | [RateLimitedHealthReporter.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/RateLimitedHealthReporter.cs) | `Section4_LateHealthTelemetryFromTimedOutSession_DoesNotPolluteNewSession` |
| Consistencia de métricas de neutralización y eliminación | `ViGEmVirtualGamepadSink` solo incrementa `NeutralizeCount` tras `ApplyAndSubmit(Neutral)` exitoso y solo incrementa `RemovedCount` tras `Disconnect()` exitoso; añade `DisconnectFailureCount` y `FaultedDeviceIds`. | [ViGEmVirtualGamepadSink.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs) | `C01_ViGEmSink_DisconnectFailure_RetainsControllerPropagatesErrorAndRecoversOnRetry`, `C01_ViGEmSink_RemoveAll_PartialFailure_RemovesHealthyAndRetainsFailed` |
| Acumulación de procesos `IsolationProbe` | `VerifyExternalIsolationAsync` invoca `TryTerminateProcess` (`Kill(entireProcessTree: true)`) en `catch` de timeout/excepción y en `finally` si el proceso sigue vivo. | [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | Inspección estática (sin prueba de proceso colgado real) |
| Detención acotada del motor | `RemappingEngineService.StopInternalAsync` espera `_loopTask.WaitAsync(TimeSpan.FromSeconds(3))` y registra error si excede plazo. `OnRoutingFaulted` nunca detiene el motor desde su propio hilo. | [RemappingEngineService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/RemappingEngineService.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | Inspección estática y suite existente de `RemappingEngineService` |
| Doble consumo concurrente de frames | Se reemplazó `await _gameInputSource.ReadFramesAsync(CancellationToken.None)` tras arrancar `_realRoutingEngine` por la lectura no destructiva `GetConnectedDescriptorsSnapshot()`. | [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs), [GameInputDeviceRegistry.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs) | Inspección estática |
| Realimentación físico-virtual con residuales | `RemoveAllRealVirtualsInternalAsync` solo desregistra IDs efectivamente desconectados (`beforeIds.Except(remainingIds)`), manteniendo los residuales registrados como virtuales propios. | [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | Inspección estática |
| Memoria, hilos y handles sostenidos | Sin cambios regresivos; `HealthSnapshot` sigue emitiendo `workingSetMb`, `privateMemoryMb`, `threadCount`, `handleCount` y contadores diferenciados de ViGEm cada 30 s durante enrutamiento activo. | [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | Pendiente de validar en prueba real de 30 min |

## 3. Decisiones arquitectónicas

1. **Abstracciones de testabilidad dentro de `PadForge.Infrastructure.Windows`:**
   - `IViGEmXbox360Controller` / `IViGEmClientAdapter` permiten ejercitar el adaptador productivo `ViGEmVirtualGamepadSink` real con fallos controlados de `Disconnect()` y `SubmitReport()` sin exponer tipos de `Nefarius.ViGEm.Client` hacia `Application` ni `Domain`.
   - `IGameInputNativeBackend` permite probar carreras reales de `EnsureInitialized()` + `Dispose()` y múltiples `Dispose()` concurrentes directamente sobre `GameInputV4PhysicalCaptureSource` con barreras deterministas (`ManualResetEventSlim`).
   - `IsolationProbeEvaluator` concentra la evaluación pura por interfaz HID/RawInput y la precedencia de escenarios (`FAIL` ante fuga real nunca se degrada a `INCONCLUSIVE`).
2. **Orden estricto de bloqueos en `GameInputDeviceRegistry`:**
   - Jerarquía fija: `_lifecycleGate` → `StateGate` → `_queueGate`.
   - `UnregisterCallback`, `_initCompleted.Wait()`, `_disposeCompleted.Wait()` y `_release(...)` se ejecutan **siempre fuera** de `_lifecycleGate`.
   - Los delegados `_readingCallback` y `_deviceCallback` únicamente se anulan en el callback `onBeforeClearDelegates` después de que todos los `UnregisterCallback` han finalizado.
3. **Política fail-closed en `ViGEmVirtualGamepadSink` y `CaptureSessionService`:**
   - Ningún controlador se retira de `_controllers` ni incrementa `RemovedCount` hasta confirmar `Disconnect()`.
   - Ante fallo de desconexión, `RemoveAllAsync` sigue intentando desconectar los demás virtuales, HidHide se restaura para no dejar mandos físicos ocultos indefinidamente, `RequiresRecovery` se activa como estado operativo real y `CaptureSessionService.StartRoutingCoreAsync` bloquea reactivaciones mientras `CurrentOperationalMode == OperationalMode.RecoveryRequired` o existan salidas virtuales residuales.
4. **Esquema JSON v2 de `PadForge.IsolationProbe`:**
   - `ExternalProbeResultParser` exige `SchemaVersion == 2`, presencia de todos los campos de capas (incluyendo interfaces HID individuales, `GameInputOtherCount`, `ExpectedMode` y `ExpectedPhysicalKeysMatched`), ausencia de valores negativos y coherencia estricta `exitCode == reportedExit == Verdict`.
   - `GameModeOrchestrator` exige `AllNonRawLayersIsolated == true` para permitir diagnóstico supervisado.
5. **ADR de UX y Modo Juego de 1 clic:**
   - Documentado en [ADR-008-GAME-MODE-RAWINPUT-AND-UX.md](file:///c:/Users/YAMI/projects/padforge-io/docs/adr/ADR-008-GAME-MODE-RAWINPUT-AND-UX.md), recomendando para P1 la Opción B (certificación interactiva `WM_INPUT` ligada a topología/versiones + advertencia preventiva si eFootball ya está abierto), sin relajar `INCONCLUSIVE` ni implementar el asistente todavía.

## 4. Evidencia verificable de ejecución

| Comando / Comprobación | Resultado |
|---|---|
| `dotnet build PadForge.slnx --configuration Release` | **PASS** — `0` advertencias, `0` errores (`4.25 s`) |
| `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release` | **PASS** — `0` advertencias, `0` errores (`1.46 s`) |
| `PadForge.UnitTests` (`Release`, `--no-build`) | **PASS** — `200/200` aprobadas (`350 ms`, `+15` nuevas pruebas en [P01AuditRemediationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/P01AuditRemediationTests.cs)) |
| `PadForge.IntegrationTests` (`Release`, `--no-build`) | **PASS** — `7/7` aprobadas (`84 ms`) |
| Total suite automatizada | **PASS** — **`207/207` aprobadas**, `0` fallidas, `0` omitidas |
| `git diff --check` | **PASS** — salida limpia, sin errores de formato ni espacios finales |
| Escaneo de comentarios (`src/`, `tests/`, `tools/`) | **PASS** — `ZERO COMMENTS FOUND` |
| Verificación de dependencias `.csproj` | **PASS** — `Domain` (ninguna), `Application` (`Domain`), `Infrastructure` (`Application`, `Domain`, `Nefarius.ViGEm.Client 1.21.256`), `Desktop` (`Application`, `Infrastructure`, `Domain`) |

Nota: en [P0RuntimeStabilizationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/P0RuntimeStabilizationTests.cs) únicamente se actualizó el fixture JSON `validPass` al nuevo esquema `SchemaVersion = 2` obligatorio; no se debilitó ninguna aserción existente.

## 5. Archivos creados y modificados

**Nuevos:**
- `src/PadForge.Infrastructure/Windows/IViGEmControllerFactory.cs`
- `src/PadForge.Infrastructure/Windows/IsolationProbeEvaluator.cs`
- `tests/PadForge.UnitTests/P01AuditRemediationTests.cs`
- `docs/adr/ADR-008-GAME-MODE-RAWINPUT-AND-UX.md`
- `docs/P0_1_INDEPENDENT_AUDIT_REMEDIATION_REPORT.md`

**Modificados (`13` archivos, `+1409 / -686` líneas):**
- `src/PadForge.Application/Models/GameModeResults.cs`
- `src/PadForge.Application/Services/ExternalProbeResultParser.cs`
- `src/PadForge.Application/Services/GameModeOrchestrator.cs`
- `src/PadForge.Application/Services/RateLimitedHealthReporter.cs`
- `src/PadForge.Application/Services/RemappingCoordinator.cs`
- `src/PadForge.Application/Services/RemappingEngineService.cs`
- `src/PadForge.Desktop/Services/CaptureSessionService.cs`
- `src/PadForge.Desktop/ViewModels/MainViewModel.cs`
- `src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs`
- `src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs`
- `src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs`
- `tools/PadForge.IsolationProbe/Program.cs`
- `tests/PadForge.UnitTests/P0RuntimeStabilizationTests.cs`

## 6. Riesgos residuales y hallazgos pendientes

1. **No validado todavía en hardware real / vivo:** ninguna de las correcciones de P0.1 ha sido ejecutada aún frente a `GameInputRedist.dll`, `ViGEmBus.sys`, `HidHide.sys` ni ambos mandos físicos **Data Frog S80** tras este cambio. Las pruebas con dobles/fakes **no** sustituyen la validación física.
2. **Causa raíz del congelamiento de eFootball — PENDIENTE:** los eventos NVIDIA `LKD_0x141` indican un *timeout* gráfico pero no demuestran su causa subyacente; no se atribuye a PADFORGE ni a terceros sin evidencia reproducible.
3. **Asistente interactivo `WM_INPUT` y Modo Juego de 1 clic:** pendiente de aprobación de `ADR-008` y desarrollo en P1; mientras tanto, `GAME_MODE_RAWINPUT_ENUM_VISIBLE` continúa devolviendo `INCONCLUSIVE` (`EXIT=2`) sin auto-convertirse a `PASS`.
4. **Inmutabilidad del registro externo durante `IsolationProbe`:** un proceso tercero con privilegios elevados podría modificar HidHide después de finalizar la sonda; no existe garantía continua sin supervisión periódica o certificación `WM_INPUT`.
5. **No existe aún prueba de proceso real colgado** para `TryTerminateProcess` de `IsolationProbe` (solo verificación por análisis estático).

## 7. Procedimiento de validación manual de 30 minutos (ambos Data Frog S80)

1. Confirmar en solo lectura que no queden procesos residuales (`PadForge.Desktop`, `PesConsole`, `DS4Windows`), que HidHide esté en `--cloak-off` y que no exista `isolation-recovery.json`.
2. Iniciar `src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe` **antes** de abrir eFootball.
3. Confirmar ambos **Data Frog S80** detectados como `Physical` en `GameInput v4` con perfil `Data Frog S80 - eFootball`.
4. Probar **Activar Modo Juego** normal y verificar en el log JSONL el nuevo esquema `SchemaVersion = 2` (`IsolationProbe.Completed`) con todas las interfaces HID comprobadas y que mantiene `INCONCLUSIVE` (`EXIT=2`) si RawInput sigue enumerando rutas nominales.
5. Activar manualmente **Diagnóstico supervisado** y confirmar 2 virtuales creados, `0` errores y `AllNonRawLayersIsolated=true`.
6. Abrir eFootball recién en este punto y jugar **30 minutos** continuos en amistoso local alternando actividad e intervalos de 1–2 min en reposo total.
7. Verificar en ambos mandos de forma independiente: `X↔Y`, `A↔B`, gatillos LT/RT simultáneos y joysticks.
8. Al finalizar: cerrar eFootball primero, detener Diagnóstico supervisado en PADFORGE, confirmar `0` virtuales residuales y HidHide restaurado (`--cloak-off`, `devs:` vacío), y cerrar PADFORGE normalmente.
9. Inspeccionar el `.jsonl` generado en `%LOCALAPPDATA%\PADFORGE-IO\logs\` comprobando:
   - `workingSetMb`, `privateMemoryMb`, `threadCount` y `handleCount` estables sin crecimiento sostenido en los `Diagnostics.HealthSnapshot`.
   - `skippedUnchangedSubmits` creciendo en reposo mientras `effectiveSubmits` permanece estable.
   - `drops = 0`, `errors = 0`, `submitErrors = 0`, `neutralizeFailures = 0`, `virtualRemovalsAfterFailure = 0`.
   - `ShutdownCompleted OK` con `RemainingVirtualCount = 0`.

## 8. Dictamen

- **Para iniciar validación manual controlada (P2) tras nueva revisión de código por ChatGPT:** **GO CONDICIONAL** (sujeto a que la nueva auditoría independiente sobre los cambios P0.1 no encuentre nuevos bloqueantes).
- **Para empaquetar/publicar `beta.3`:** **NO-GO**. Impedimentos abiertos:
  1. Falta nueva auditoría independiente de estos cambios P0.1.
  2. Falta completar la prueba manual real de 30 minutos con ambos Data Frog S80 (y validación sin PADFORGE / 90 min si procede).
  3. Causa raíz del congelamiento de eFootball (`LKD_0x141` / `Event 26`) sigue **PENDIENTE**.
  4. Experiencia de Modo Juego de 1 clic (`ADR-008`) pendiente de aprobación e implementación en P1.

No se ejecutó `git commit`, `git push`, eFootball ni generación del instalador `beta.3`. No se modificaron drivers, registro de Windows, HidHide global, DS4Windows, NVIDIA ni logs históricos.
