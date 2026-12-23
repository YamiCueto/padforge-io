# Informe HOTFIX 4.3.1 — Integridad transaccional y cierre seguro

**Fecha:** 23 de diciembre de 2026  
**Referencia base:** commit `814c7a819481d6d83bf8821097aeaa13a5c91566`  
**Resultado Release:** **`0` advertencias, `0` errores** (`PadForge.slnx` + `PadForge.IsolationProbe`)  
**Pruebas automatizadas:** **`157/157` aprobadas (`150` unitarias + `7` de integración)**  
**Comentarios en código (`src/`, `tests/`, `tools/`):** **`ZERO COMMENTS FOUND`**

---

## 1. Correcciones aplicadas por hallazgo

| # | Hallazgo | Corrección | Archivo |
| --- | --- | --- | --- |
| 1 | `BeginSessionAsync` podía sobrescribir un registro activo o pendiente | Dentro de `_gate`, rechaza inmediatamente cualquier nueva sesión si `_activeRecord is not null` o existe un registro `IsCompleted == false` en `_recoveryStore` (`DuplicateSessionBlocked` / `PendingRecoveryBlocked`). | [DeviceIsolationService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/DeviceIsolationService.cs) |
| 2 | Prueba `ConcurrentBeginSession_SerializesWithoutCorruption` no comprobaba rechazo ni restauración exacta | Sustituida por `DeviceIsolationService_ConcurrentOrDuplicateBeginSession_PreservesOriginalRecordAndRestoresExactInitialState` y `DeviceIsolationService_BeginSession_WhenPendingRecoveryExists_RejectsWithoutOverwriting`. | [Sprint43StabilizationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/Sprint43StabilizationTests.cs) |
| 3 | Coordinación y timeouts de locks + recuperación durante enrutamiento activo | `BeginSessionAsync`, `EndSessionAsync`, `GetPendingRecoveryAsync`, `RecoverPendingAsync`, `DiagnoseOrphanStateAsync` y `ExplicitRestoreBaselineAsync` comparten `_gate` con timeout acotado (`5 s`). `CaptureSessionService.RecoverPendingIsolationAsync` y `RestoreOrphanBaselineAsync` adquieren `_sessionGate` con timeout (`5 s`) y bloquean toda recuperación manual si hay enrutamiento/Modo Juego/sesión supervisada activos. | [DeviceIsolationService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/DeviceIsolationService.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) |
| 4 | `ExplicitRestoreBaselineAsync` mezclaba recuperación propia con limpieza global | Añadido `allowForeignReset` (`false` por defecto): bloquea desactivar `--cloak-off` o mostrar dispositivos no registrados por la sesión salvo autorización explícita (`allowForeignReset: true`). Revalida estado vivo justo antes de mutar, captura excepciones de lectura/escritura/verificación, verifica `AddedApplications` propias y no borra `isolation-recovery.json` hasta que `errors.Count == 0`. | [DeviceIsolationService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/DeviceIsolationService.cs), [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs) |
| 5 | `Dispose()` / `PerformOrderlyShutdown` registraban `ShutdownCompleted OK` sin verificar `StopOperationResult` | `CaptureSessionService.ShutdownAndDispose()` ejecuta cada etapa de limpieza/dispose en `try/catch` independiente y devuelve `StopOperationResult` real. `App.PerformOrderlyShutdown` registra `OK` únicamente si `Succeeded && !RequiresRecovery`; en caso contrario emite `Error`/`Critical` con `RecoveryRequired`/`Incomplete` y detalle de errores. | [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs), [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs), [App.xaml.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/App.xaml.cs) |
| 6 | Anonimización regex dejaba pasar JSON anidado, rutas de usuario o líneas fallidas | Reemplazada por recorrido estructural `JsonNode` (incluyendo `detailsJson` anidado, `HiddenDeviceInstancePaths`, `AllowedApplications`, `C:\Users\<usuario>\...` escapados y `summary.json`). **Fail-closed:** si una línea no puede parsearse o transformarse, se sustituye por un marcador `AnonymizationRedacted` sin emitir texto original. | [JsonlFileLogger.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Logging/JsonlFileLogger.cs) |
| 7 | Auditoría de `SingleInstanceLease` | Se libera el `Mutex` exclusivamente en `_ownerThreadId` (evita `ApplicationException` en dispose entre hilos), se dispone inmediatamente el handle si no se adquirió, se rastrea `_activationTask` con espera acotada (`1 s`) en `Dispose()` y se maneja `ObjectDisposedException`. **Ámbito documentado:** `Local\` limita la instancia única a la sesión Windows actual (no entre sesiones RDP/usuarios distintos; no se usa `Global\` ni servicios elevados). | [SingleInstanceLease.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/SingleInstanceLease.cs) |
| 8 | Rutas mutables e `IsolationProbe` en distribución | Creado `DistributionPaths`: en layout publicado usa `%LOCALAPPDATA%\PADFORGE-IO\profiles` (copia semillas faltantes desde `seed-profiles\` sin sobrescribir ediciones del usuario) y resuelve `PadForge.IsolationProbe.exe` desde `tools\PadForge.IsolationProbe\` o junto al ejecutable. En desarrollo (presencia de `PadForge.slnx`) conserva compatibilidad con `profiles\` y `bin\Release\`. | [DistributionPaths.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Persistence/DistributionPaths.cs), [App.xaml.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/App.xaml.cs), [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) |

---

## 2. Alcance real y limitaciones de la seudonimización

- La exportación con `AnonymizeIdentities = true` aplica **seudonimización determinista SHA-256 sin secreto** (primeros `10` caracteres hexadecimales: `anon-xxxxxxxxxx`, `virtual:anon-xxxxxxxxxx`).
- Oculta identificadores directos de hardware, rutas PnP/USB/HID y nombres de usuario en rutas `C:\Users\...`, manteniendo intactos nombres de eventos, perfiles, códigos de error y duraciones, y permitiendo correlacionar un mismo dispositivo entre líneas del mismo paquete.
- **No** sustituye un cifrado ni anonimato irreversible frente a fuerza bruta sobre identificadores de baja entropía (p. ej. `VID_045E&PID_028E` o nombres de usuario cortos). `summary.json` incluye explícitamente el campo `pseudonymizationNote` con esta advertencia.

---

## 3. Pruebas ejecutadas

- `dotnet build PadForge.slnx --configuration Release --no-restore` → `0` advertencias, `0` errores.
- `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release --no-restore` → `0` advertencias, `0` errores.
- `PadForge.IntegrationTests`: `7/7` aprobadas.
- `PadForge.UnitTests`: `150/150` aprobadas (incluye `12` pruebas en `Sprint43StabilizationTests` cubriendo doble activación concurrente, registro pendiente, restauración explícita bloqueada sin autorización, fallo de verificación reteniendo registro, anonimización anidada + fail-closed de línea corrupta, `DistributionPaths` publicado y cierre de `_activationTask`).
- Escaneo de comentarios: `ZERO COMMENTS FOUND`.

---

## 4. Validaciones manuales pendientes

- Probar un cierre con fallo simulado/real de `HidHideCLI` para confirmar visualmente en JSONL `ShutdownCompleted` con `result=RecoveryRequired`.
- Probar la publicación real (`dotnet publish` cuando se apruebe el Sprint 5.0) en una carpeta fuera del repositorio y verificar que los perfiles mutables se creen en `%LOCALAPPDATA%\PADFORGE-IO\profiles`.
- Verificar que no se modificó el motor de remapeo, perfiles existentes, drivers, registro ni eFootball.
