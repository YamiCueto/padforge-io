# Informe de Sprint 3.2 — Estabilización del motor y captura

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Commit de referencia** | `bb0c1ab` |
| **Fecha** | `2026-12-22` |
| **Compilación Release** | `0` errores, `0` advertencias |
| **Pruebas automatizadas** | `98/98` aprobadas (`91` unitarias + `7` integración) |
| **Veredicto Sprint 3.2** | **`PASS`** |

## 1. Hallazgos auditados y corregidos

1. **Desacoplamiento total de WPF:** se eliminó la ejecución de `RemappingCoordinator.ProcessOnceAsync` desde `DispatcherTimer`. Ahora `RemappingEngineService` corre en segundo plano (`TaskCreationOptions.LongRunning` + `SemaphoreSlim` sin *busy-wait*) y publica snapshots inmutables vía `SnapshotPublisher`. WPF solo lee `CurrentDisplaySnapshots` a su frecuencia (`16–100 ms`).
2. **Captura por eventos en `GameInputV4PhysicalCaptureSource`:** se registró `IGameInput::RegisterReadingCallback` (`vtbl[7]`) verificado contra `v4\GameInput.h` oficial (`GameInputReadingCallback`, `IGameInputReading::GetDevice` `vtbl[5]`, `GetTimestamp` `vtbl[4]`, `GetGamepadState` `vtbl[18]`, `UnregisterCallback` `vtbl[9]`), usando cola acotada por dispositivo (`256` eventos) que preserva el orden temporal de pulsaciones rápidas.
3. **Política de errores y recuperación:** se añadió `CaptureReadStatus` (`Valid`, `Idle`, `TransientError`, `PersistentError`, `Disconnected`, `Recovered`). Ausencia de cambios (`Idle`) mantiene botones presionados; `TransientError` retiene brevemente; `PersistentError` (`>= 3` errores) y `Disconnected` neutralizan inmediatamente y solo recuperan tras recibir estado válido.
4. **Neutralización transaccional:** `RemappingCoordinator` ahora ejecuta `NeutralizeAsync` **antes** de marcar `_neutralizedVirtualDeviceIds`, con `SemaphoreSlim` de serialización, reintentos acotados (`MaxNeutralizeRetries = 3`) y propagación correcta de cancelación.
5. **Perfil `eFootball personalizado` corregido:** tanto `DefaultProfilesFactory.cs` como `profiles/efootball-personalizado.json` ahora configuran únicamente `X → Y` y `Y → X`, manteniendo `A`, `B`, `LB`, `RB`, `LT`, `RT`, sticks, cruceta, `Start`, `Back`, `LS` y `RS` sin cambios.
6. **Reducción de responsabilidades de `MainViewModel`:** extraídos `CaptureSessionService` y `VirtualLabService` en `src/PadForge.Desktop/Services/`.

## 2. Nuevas pruebas añadidas (`EngineStabilizationTests.cs`)

- Perfil `eFootball`: solo `X ↔ Y` intercambiados y resto intacto.
- Motor independiente en segundo plano y prevención de inicios duplicados.
- Preservación del orden temporal en pulsaciones rápidas y gatillos simultáneos `255`/`255`.
- Botones mantenidos en `Idle`, `TransientError`, `PersistentError` y recuperación `Recovered`.
- Reintentos en neutralización fallida (excepción) y límite `MaxNeutralizeRetries = 3`.
- Propagación de cancelación en `NeutralizeAllAsync` sin marcar neutralizado.
- Dos dispositivos independientes, cambio de perfil en ejecución y exclusión de virtuales propios.
- Presupuesto de latencia interna (`P95 < 5 ms`, `P99 < 10 ms`) sobre 500 ciclos sintéticos.
- Publicación inmutable en `SnapshotPublisher`.

## 3. Verificaciones

- `dotnet build PadForge.slnx --configuration Release --no-restore`: `0` advertencias, `0` errores.
- `dotnet test PadForge.slnx --configuration Release --no-build`: **`98/98` aprobadas** (`91` unitarias + `7` integración).
- Escaneo de comentarios en `src/` y `tests/`: **`ZERO COMMENTS FOUND`**.
