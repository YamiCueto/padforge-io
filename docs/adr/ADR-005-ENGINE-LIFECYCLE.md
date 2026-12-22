# ADR-005 — Desacoplamiento del motor de remapeo y ciclo de vida

- **Estado:** Aceptado (Sprint 3.2)
- **Fecha:** 2026-12-22

## Contexto

Hasta Sprint 3.1, `MainViewModel` ejecutaba `RemappingCoordinator.ProcessOnceAsync` desde un `DispatcherTimer` acoplado al refresco gráfico (`16–100 ms`). Esto introducía jitter dependiente de la UI, riesgo de perder pulsaciones rápidas entre fotogramas y bloqueo potencial al minimizar o cargar vistas complejas.

## Decisión

1. Introducir `RemappingEngineService` en `PadForge.Application` con bucle dedicado en segundo plano (`TaskCreationOptions.LongRunning`), señalización por `SemaphoreSlim` (`IInputCaptureEventSource.FrameAvailable`) y espera acotada sin *busy-wait*.
2. Publicar snapshots inmutables mediante `SnapshotPublisher` (`Volatile.Write`/`Volatile.Read`) para que WPF consuma el último estado a su propia frecuencia sin bloquear el motor.
3. Registrar métricas separadas (`InputReceive`, `ProfileProcess`, `SinkSubmit`, `TotalInternal`, `DroppedEvents`, `ErrorCount`, `RetryCount`, `NeutralizeFailures`) en `EngineMetrics` con ventanas circulares fijas (`DurationTracker`).
4. Hacer `RemappingCoordinator` seguro frente a concurrencia (`SemaphoreSlim`), con neutralización **transaccional** (solo marca neutralizado tras completar `NeutralizeAsync`) y reintentos acotados (`MaxNeutralizeRetries = 3`).
5. Separar explícitamente `CaptureReadStatus` (`Valid`, `Idle`, `TransientError`, `PersistentError`, `Disconnected`, `Recovered`) para sostener botones legítimamente mantenidos durante `Idle` y neutralizar ante errores persistentes o desconexión.

## Consecuencias

- Cambiar `UiRefreshIntervalMs` (`16–100 ms`) o minimizar la ventana ya no altera el ciclo del motor.
- Cero `Task.Run` por reporte y cero colas sin cota (`MaxQueuedEventsPerDevice = 256`).
- `StopAsync` y `EmergencyStopAsync` son idempotentes y limpian el estado incluso ante fallos parciales.
