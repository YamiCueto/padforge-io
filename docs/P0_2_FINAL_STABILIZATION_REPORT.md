# PADFORGE-IO — Informe de Cierre Focalizado de Estabilidad (P0.2)

Fecha: 2026-12-29
Commit auditado (línea base): `0b43c347e3bea7d5867fdd0b96189962c01ecf91`
Línea base de pruebas previa: `207/207` (`215/215` en el cierre inicial de P0.2)
Resultado actual de pruebas: **`217/217`** (`210` unitarias + `7` integración)
Estado: **LISTO PARA REVISIÓN INDEPENDIENTE Y VALIDACIÓN FÍSICA CON AMBOS DATA FROG S80** (sin instalador `beta.3` ni `ADR-008`)

## 1. Resumen de los 5 defectos cerrados

| # | Componente | Defecto original | Corrección aplicada | Prueba determinista |
|---|---|---|---|---|
| 1 | `RemappingEngineService` / `GameModeOrchestrator` | Tras timeout de detención se descartaba `_loopTask`, se publicaba `Stopped` y no se impedía un reinicio concurrente ni se propagaba el fallo al orquestador. | `StopInternalAsync` conserva `_loopTask` y `_loopCts` si vence `_stopTimeout`, cambia a `EngineLifecycleState.Faulted`, ejecuta limpieza acotada si aplica y relanza `TimeoutException`. `StartAsync` rechaza reinicio con `InvalidOperationException` mientras `_loopTask` siga activa (conservando idempotencia si `State` es `Running`/`Starting`). `GameModeOrchestrator.ExecuteIndependentCleanupAsync` marca `requiresRecovery = true` cuando falla la detención del motor. `Dispose()` evita liberar `_wakeupSignal`/`_lifecycleGate` si `HasActiveLoopTask` sigue en `true`. | `Engine_BlockedLoopExceedingTimeout_RemainsFaultedKeepsTaskAndBlocksRestart` |
| 2 | `ViGEmVirtualGamepadSink` | Las llamadas nativas (`Connect`, `ApplyAndSubmit`, `Disconnect`) se ejecutaban bajo `lock (_gate)` global sin distinguir cancelación cooperativa de timeout real. | Se limitó `_gate` exclusivamente al estado en memoria (`_controllers`, `_events`, `_client`). Cada controlador dispone de `SemaphoreSlim OperationGate` propio y `EntryState` (`Creating`, `Active`, `Removing`, `Faulted`, `Removed`). `AcquireEntryOperationAsync` propaga `OperationCanceledException` ante cancelación cooperativa y `TimeoutException` (`OperationTimeoutCount++`) ante bloqueo nativo sin usar `Task.Run` ni invocar operaciones concurrentes peligrosas. `RemoveAsync`/`RemoveAllAsync` operan por controlador sin bloquear al segundo mando. `Dispose()` omite controladores ocupados y retiene `_client` si quedan operaciones en vuelo o residuales. | `ViGEmSink_BlockedNativeSubmit_SeparatesCancelVsTimeoutAndKeepsOtherControllerUnblocked` |
| 3 | `CaptureSessionService` / `RouteFaultRecoveryCoordinator` | `OnRoutingFaulted` solo actualizaba el estado visual sin programar recuperación efectiva fuera del hilo del motor ni preservar rutas saludables. | Se creó [RouteFaultRecoveryCoordinator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/RouteFaultRecoveryCoordinator.cs) y se integró en `CaptureSessionService.OnRoutingFaulted`. Programa recuperación serializada fuera del hilo del motor: intenta retirar de forma dirigida la salida virtual fallida y, si se confirma su eliminación con `>= 1` ruta saludable restante, preserva la sesión saludable; si falla la retirada o no quedan rutas saludables, ejecuta teardown completo seguro (fuera del hilo del motor), restaura HidHide y transiciona efectivamente a `RecoveryRequired`/`Faulted`. | `RouteFaultRecovery_ResidualVirtualTriggersTeardownAndRecoveryRequired_OffEngineThread`, `RouteFaultRecovery_RemovedFaultedVirtualWithHealthyRoute_PreservesHealthySession` |
| 4 | `GameInputDeviceRegistry` / `GameInputV4PhysicalCaptureSource` | La publicación de `IsRuntimeAvailable`/`IsReadingCallbackActive` ocurría fuera de `_lifecycleGate` y los fallos de limpieza nativa podían impedir la señalización o perder referencias/delegados. | `IsRuntimeAvailable` e `IsReadingCallbackActive` ahora se publican y limpian atómicamente bajo `_lifecycleGate` dentro de `TryCommitInitialization` y `BeginShutdown`. Cada `UnregisterCallback` y `Release` se aísla en su propio `try/catch`; los recursos fallidos se retienen (`LifecycleState.DisposeFaulted`, `HasRetainedNativeResources`, `HasUnregisteredCallbacksRemaining`, `CleanupErrors`), manteniendo vivos los delegados mientras queden tokens sin desregistrar. `_initCompleted.Set()` y `_disposeCompleted.Set()` se señalizan siempre en `finally`. Se añade `TryRecoverRetainedResources()`. | `GameInput_NativeCleanupFailure_SignalsCompletionRetainsResourcesAndRecovers`, `GameInput_LateInitializationAfterDispose_NeverPublishesAvailable` |
| 5 | `IsolationProbe` / `ExternalProbeResultParser` / `GameModeResults` / `CaptureSessionService` | No verificaba explícitamente qué instancias virtuales pertenecían a PADFORGE, `AllNonRawLayersIsolated` tenía default permisivo (`true`) y no se comprobaba estabilidad de topología antes del veredicto. | Se cambió el default de `ExternalProbeResult.AllNonRawLayersIsolated` a `false` (fail-closed). Se elevó el esquema a `SchemaVersion = 3` con `ExpectedVirtualInstanceIds`, `ObservedVirtualInstanceIds`, `ExpectedVirtualIdsMatched`, `ForeignVirtualCount`, `TopologyStable` y `TopologyStabilityChecks`. `CaptureSessionService` captura virtuales preexistentes antes de crear los propios y pasa los nuevos IDs creados a `PadForge.IsolationProbe.exe` y `ExternalProbeResultParser.Parse`. Dispositivos virtuales ajenos que coincidan en cantidad o topología inestable devuelven `INCONCLUSIVE` y bloquean tanto `PASS` como diagnóstico supervisado. | `IsolationProbe_ForeignVirtualMatchingExpectedCount_ReturnsInconclusiveAndBlocksSupervised`, `IsolationProbe_DefaultsAndIncompleteEvidence_AreFailClosed` |

## 2. Archivos creados y modificados

**Nuevos:**
- `src/PadForge.Application/Services/RouteFaultRecoveryCoordinator.cs`
- `tests/PadForge.UnitTests/P02FinalStabilizationTests.cs`
- `docs/P0_2_FINAL_STABILIZATION_REPORT.md`

**Modificados:**
- `src/PadForge.Application/Models/GameModeResults.cs`
- `src/PadForge.Application/Services/ExternalProbeResultParser.cs`
- `src/PadForge.Application/Services/GameModeOrchestrator.cs`
- `src/PadForge.Application/Services/RemappingEngineService.cs`
- `src/PadForge.Desktop/Services/CaptureSessionService.cs`
- `src/PadForge.Infrastructure/Windows/GameInputDeviceRegistry.cs`
- `src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs`
- `src/PadForge.Infrastructure/Windows/IsolationProbeEvaluator.cs`
- `src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs`
- `tools/PadForge.IsolationProbe/Program.cs`
- `tests/PadForge.UnitTests/HotfixGameModeActivationTests.cs`
- `tests/PadForge.UnitTests/LoggingAndIsolationClassificationTests.cs`
- `tests/PadForge.UnitTests/P01AuditRemediationTests.cs`
- `tests/PadForge.UnitTests/P0RuntimeStabilizationTests.cs`

Nota: en los 4 archivos de pruebas existentes únicamente se explicitó `AllNonRawLayersIsolated: true` o se actualizó el fixture JSON al nuevo `SchemaVersion = 3`; no se debilitó ninguna aserción existente.

## 3. Cierre puntual de P0.2 (sobre `0ad91abfb35185b7edc7eae2fe97eba764394bb1`)

1. **Estabilidad de topología `A → B → B`:** Se extrajo `IsolationProbeEvaluator.VerifyTopologyStabilityAsync` comparando **siempre** cada lectura de confirmación contra `initialSignature` (nunca actualizando `previous = current`). Una secuencia `A → B → B` o `A → A → B` invalida inmediatamente la evaluación (`INCONCLUSIVE_UNSTABLE_TOPOLOGY`). `tools/PadForge.IsolationProbe/Program.cs` delega en este método puro.
   - Prueba: `TopologyStability_SequenceA_B_B_ReturnsUnstable`.
2. **Aislamiento generacional de recuperaciones asíncronas:** `RouteFaultRecoveryCoordinator` incorpora `_activeSessionGeneration`, `BeginSession()` e `InvalidateSession()`. `CaptureSessionService` captura la generación al iniciar cada sesión de enrutamiento y la vincula al callback `OnRoutingFaulted(sessionGeneration, ...)`. `RunRecoveryAsync` verifica la vigencia de la generación antes de adquirir el gate, tras adquirirlo, antes de retirar el virtual, antes del teardown completo y antes de transicionar el modo operativo. Una recuperación antigua jamás altera una sesión posterior. Durante el teardown iniciado por la propia recuperación (`invalidateRecoverySession: false`), la sesión no se auto-invalida antes de publicar el resultado final.
   - Prueba: `RouteFaultRecovery_StaleRecoveryFromPreviousSession_DoesNotMutateNewSession`.

## 4. Alcance real de los timeouts de ViGEm y limpieza de emergencia

Es fundamental no sobreprometer garantías que el stack nativo de Windows no ofrece:

- **Las llamadas nativas de `Nefarius.ViGEm.Client` (`Connect`, `SubmitReport`, `Disconnect`) son síncronas y NO soportan cancelación nativa mientras se ejecutan dentro del driver `ViGEmBus.sys`.**
- `ViGEmVirtualGamepadSink` deliberadamente **no** envuelve estas llamadas en `Task.Run` para simular una cancelación falsa (ya que el hilo nativo seguiría bloqueado y se arriesgaría corrupción o doble acceso al controlador).
- Los parámetros `operationLockTimeout` y `CancellationToken` en `ViGEmVirtualGamepadSink` protegen exclusivamente:
  - La espera de adquisición del `SemaphoreSlim OperationGate` por controlador.
  - Las pausas entre reintentos (por ejemplo, entre intentos de `Disconnect()`).
- Si una llamada nativa queda bloqueada indefinidamente en el kernel:
  - Los intentos concurrentes sobre **ese mismo controlador** reciben `TimeoutException` (o `OperationCanceledException` si el token ya estaba cancelado) sin ejecutar operaciones nativas peligrosas en paralelo.
  - El **segundo mando virtual** permanece operativo gracias al bloqueo independiente por controlador.
  - En `Dispose()` y en limpieza de emergencia, ese controlador ocupado se omite de forma segura y `_client` se retiene para evitar corrupción nativa; de forma análoga, `RemappingEngineService` no descarta `_loopTask`, no libera `_wakeupSignal`/`_lifecycleGate` y transiciona a `Faulted` (nunca a `Stopped`) si el bucle no termina dentro de `_stopTimeout`.
  - La restauración de HidHide continúa ejecutándose de forma independiente en `GameModeOrchestrator.ExecuteIndependentCleanupAsync` para no dejar los mandos físicos ocultos.
  - En este escenario extremo, la recuperación final del proceso/dispositivo residual puede requerir cerrar/reiniciar PADFORGE o intervención humana (y así se refleja mediante `RecoveryRequired`).

## 5. Evidencia de validación

| Comprobación | Resultado |
|---|---|
| `dotnet build PadForge.slnx --configuration Release` | **PASS** — `0` advertencias, `0` errores |
| `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release` | **PASS** — `0` advertencias, `0` errores |
| `PadForge.UnitTests` (`Release`, `--no-build`) | **PASS** — `210/210` aprobadas (`+2` nuevas pruebas de cierre puntual P0.2) |
| `PadForge.IntegrationTests` (`Release`, `--no-build`) | **PASS** — `7/7` aprobadas |
| Total suite automatizada | **PASS** — **`217/217` aprobadas**, `0` fallidas, `0` omitidas |
| `git diff --check` | **PASS** — limpio |
| Escaneo de comentarios (`src/`, `tests/`, `tools/`) | **PASS** — `ZERO COMMENTS FOUND` |

**Observación transparente de ejecución:** en la primera corrida previa al ajuste de orden en `RemappingEngineService.StartAsync`, la prueba preexistente no modificada `Sprint43StabilizationTests.SingleInstanceLease_RejectsSecondConcurrentInstance_AndAllowsReacquireAfterDispose` falló una vez (reentrancia de `Mutex` de Windows en el mismo hilo del *ThreadPool*) y pasó en la ejecución siguiente (`208/208`). No se modificó `SingleInstanceLease` por estar fuera del alcance P0.2.

## 4. Riesgos pendientes y exclusiones

- **No validado aún en hardware real:** las correcciones P0.2 deben validarse ahora en una prueba manual controlada y reproducible con ambos **Data Frog S80** (verificando en JSONL `SchemaVersion = 3`, `TopologyStable = true`, `ForeignVirtualCount = 0`, `HealthSnapshot` estable y cierre limpio sin residuales).
- **Fuera de alcance respetado:** no se implementó `ADR-008`, no se amplió el alcance, no se generó el instalador `beta.3`, no se ejecutó eFootball, no se modificaron drivers ni configuraciones del sistema, y no se realizaron `git commit` ni `git push`.

## 5. Lista breve para la prueba manual segura (ambos Data Frog S80)

1. Verificar ausencia de procesos residuales (`PadForge.Desktop`, `PesConsole`, `DS4Windows`), HidHide en `--cloak-off` y sin `isolation-recovery.json`.
2. Abrir `src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe` **antes** de abrir eFootball.
3. Confirmar ambos Data Frog S80 detectados como `Physical` en `GameInput v4` con perfil `Data Frog S80 - eFootball`.
4. Intentar Modo Juego normal y verificar en el log JSONL `SchemaVersion = 3`, `TopologyStable = true`, `ExpectedVirtualIdsMatched = true`, `ForeignVirtualCount = 0` y que se mantiene `INCONCLUSIVE` (`EXIT=2`) si RawInput sigue enumerando rutas nominales.
5. Activar manualmente Diagnóstico supervisado, verificar 2 rutas activas, abrir eFootball y realizar la prueba de estabilidad de 30 minutos alternando actividad y reposo.
6. Cerrar eFootball primero, detener Diagnóstico supervisado en PADFORGE, verificar `0` virtuales residuales y HidHide restaurado (`--cloak-off`, `devs:` vacío), cerrar PADFORGE normalmente y revisar el JSONL generado en `%LOCALAPPDATA%\PADFORGE-IO\logs\`.
