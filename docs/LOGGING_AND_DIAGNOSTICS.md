# Registros, depuración y diagnóstico — PADFORGE

## Ubicación de los registros

Los archivos JSONL por sesión se guardan automáticamente en:

```text
%LOCALAPPDATA%\PADFORGE-IO\logs\
```

Patrón de nombre de archivo:

```text
padforge-yyyyMMdd-HHmmss-{sessionId}.jsonl
padforge-yyyyMMdd-HHmmss-{sessionId}-p2.jsonl
```

## Estructura JSONL

Cada línea es un objeto JSON independiente en codificación UTF-8:

| Campo | Tipo | Descripción |
| --- | --- | --- |
| `timestampUtc` | string (ISO 8601) | Fecha y hora UTC exacta del evento. |
| `sessionId` | string | Identificador único de la sesión de PADFORGE. |
| `level` | string | `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`. |
| `category` | string | Categoría lógica (`App`, `OperationalState`, `Isolation`, `IsolationRecovery`, `IsolationProbe`, `HidHide`, `VirtualGamepad`, `Remapping`, `RemapTrace`, `EmergencyStop`, `Logging`). |
| `eventName` | string | Nombre estable del evento. |
| `message` | string | Descripción legible en español. |
| `durationMs` | number | Duración medida en milisegundos cuando aplica. |
| `physicalIdentity` | string? | Clave persistente del mando físico (`loc:...` o `serial:...`). |
| `virtualIdentity` | string? | Identificador lógico del mando virtual (`virtual:...`). |
| `profileId` | string? | Perfil aplicado (`data-frog-s80-efootball`, etc.). |
| `result` | string? | Resultado del evento (`OK`, `Applied`, `Restored`, `PreservedPreexisting`, `RecoveryRequired`, `Dropped`, etc.). |
| `detailsJson` | string? | Detalle JSON estructurado adicional (por ejemplo, salida de `PadForge.IsolationProbe --json`, listas de dispositivos HidHide o estado XInput observado). |

## Cola asíncrona acotada y retención

- Cola acotada (`BoundedChannelFullMode.Wait` con `TryWrite`, nunca bloquea el motor).
- Capacidad predeterminada: `4096` eventos en memoria.
- Tamaño máximo por archivo: `5 MB` (rotación automática a `-p2`, `-p3`, ...).
- Retención predeterminada: `10` archivos / `14` días.
- Si la cola se satura, los eventos excedentes se descartan sin bloquear el hilo de captura, se incrementa `DroppedCount` y el escritor emite un evento `Warning` (`LogQueueSaturated`).
- **La traza continua de pulsaciones (`RemapTrace`) está desactivada por defecto** (`MinimumLevel = Information`, `RemapTraceEnabled = false`).

> Nota técnica: durante la implementación se detectó y corrigió un bug real en `Channel.CreateBounded` con `BoundedChannelFullMode.DropWrite` (donde `TryWrite` devolvía `true` incluso al descartar). Ahora usa `FullMode = Wait` junto con `TryWrite`, garantizando conteo exacto de descartes sin bloquear nunca el motor.

## Trazabilidad de remapeo (opcional y temporal)

Desde **Diagnóstico → Registros y depuración (JSONL)** puedes activar:

- **Activar depuración de remapeo**: baja temporalmente el nivel a `Trace` y registra cada cambio de estado (botones / gatillos) con:
  - Identidad física.
  - Estado original (`IN=[...]`).
  - Perfil aplicado (incluyendo marca explícita `[DataFrogS80:X->Y,Y->X,A->B,B->A]`).
  - Estado transformado (`OUT=[...]`).
  - Identidad virtual (`virtual:...`).
  - Resultado de `SubmitAsync` y duración.
  - Estado XInput observado (`detailsJson.xinputObserved`).

Al desactivar la casilla, el nivel vuelve a `Information`.

## Clasificación del aislamiento y sesión de diagnóstico supervisada

`tools/PadForge.IsolationProbe` ahora emite explícitamente tres dimensiones separadas (`Classification`):

1. **Enumerado (`enumeratedLayerSummary`)**: `PnP_HID_Physical`, `PnP_HID_Virtual`, `RawInput_Physical`.
2. **Accesible (`accessibleLayerSummary`)**: `XInput`, `DirectInput8`, `WinMM`, `GameInputPhysical`, `GameInputConnected`, `HidOpenPhysical`, `HidOpenVirtual`.
3. **Entradas efectivas (`effectiveInputVerified`)**: `false` en ejecución automática en reposo porque no se pulsaron botones físicos durante la sonda.

Política estricta:

- `RawInput` enumerando nodos físicos (`GAME_MODE_RAWINPUT_ENUM_VISIBLE`) se mantiene como **`INCONCLUSIVE` (`EXIT=2`)**. **Nunca se convierte en `PASS`.**
- Por defecto, `GameModeOrchestrator` bloquea la activación y restaura HidHide.
- Solo si el usuario marca explícitamente **Permitir sesión de diagnóstico supervisada (experimental)** en Diagnóstico, se permite mantener la sesión bajo el estado ámbar **`DIAGNÓSTICO SUPERVISADO`** (`IsGameModeActive = false`, `IsExternalIsolationVerified = false`), conservando parada de emergencia y restauración completa.

## Causa raíz del estado residual de HidHide (`--cloak-on` sin `isolation-recovery.json`)

Durante la auditoría del entorno se verificó:

- HidHide estaba en `--cloak-on`, `--inv-off`, con `HidHideCLI.exe` y `PadForge.Desktop.exe` en `--app-list` y las 4 instancias físicas (`IG_00`, `IG_01`, `USB\...\000000000001`, `USB\...\5&230B0289&0&7`) ocultas.
- `%LOCALAPPDATA%\PADFORGE-IO` no contenía `isolation-recovery.json` (creado `19:05:29`, última modificación `19:23:54`) y no se registraron caídas de `PadForge.Desktop` en el Visor de Eventos de Windows.
- **Causa confirmada:** cuando una segunda sesión arrancó mientras HidHide *ya* estaba en `--cloak-on` con esos 4 dispositivos ocultos, `DeviceIsolationService.BeginSessionAsync` guardó `originalState.IsCloakingEnabled = true`, `AddedHiddenDevices = []`, `AddedApplications = []`, `ChangedCloakState = false`. Al cerrar correctamente, `IsolationRecoveryService.RestoreRecordAsync` comprobó que no quedaban cambios propios pendientes (`errors.Count == 0`) y eliminó `isolation-recovery.json`, preservando el estado previo (la sesión 1 huérfana).
- **Corrección implementada:** `DeviceIsolationService` ahora detecta y registra explícitamente `PreexistingStateDetected` (`Warning`, `LastSessionDetectedPreexistingCloak = true`) y `IsolationRecoveryService` registra `RestorePreservedPreexisting` y muestra un aviso preciso en la UI sin borrar nunca cambios ajenos ni el registro de recuperación antes de verificar la restauración.

### Restauración manual de HidHide (solo si deseas limpiar el estado previo ahora)

PADFORGE **no** modifica HidHide automáticamente al iniciar. Si deseas dejar HidHide completamente en estado base antes de tu próxima prueba:

```powershell
$cli = "C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe"
& $cli --cloak-off
& $cli --dev-unhide "HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000"
& $cli --dev-unhide "HID\VID_045E&PID_028E&IG_01\7&1caf1a1&0&0000"
& $cli --dev-unhide "USB\VID_045E&PID_028E\000000000001"
& $cli --dev-unhide "USB\VID_045E&PID_028E\5&230B0289&0&7"
& $cli --cloak-state
& $cli --dev-list
```

## Impacto medido del logging en la latencia interna

Prueba automatizada `PipelineLatency_LoggingOffVsOn_RemainsSubMillisecondAverage` (400 ciclos con identidad física resuelta por `PnPDeviceIdentityResolver`, perfil `Data Frog S80 - eFootball` alternando `X`/`Y` en cada ciclo y sink simulado):

| Escenario | Promedio interno por ciclo |
| --- | --- |
| Logging desactivado (`NullStructuredLogger`) | `0.0023 ms` |
| Depuración `Trace` activa (escribiendo 1 evento por ciclo) | `0.0037 ms` |
| Diferencia (`Delta`) | `+0.0014 ms` |

*(Latencia interna de procesamiento de software, NO latencia física extremo a extremo dentro del juego.)*

## Controles en Diagnóstico

- **Activar depuración de remapeo**: habilita/deshabilita traza `Trace` temporal.
- **Permitir sesión de diagnóstico supervisada (experimental)**: habilita el modo supervisado cuando solo queda enumeración RawInput pendiente.
- **Anonimizar identidades al exportar diagnóstico**: sustituye `physicalIdentity`, `virtualIdentity` y rutas PnP/USB/HID por hashes deterministas (`anon-xxxxxxxxxx`, `virtual:anon-xxxxxxxxxx`) al generar el `.zip`.
- **Diagnosticar estado huérfano**: consulta en solo lectura el estado de HidHide y `isolation-recovery.json` (`RecoveryPending`).
- **Restaurar estado base (confirmar)**: desactiva `--cloak-off` y muestra los dispositivos ocultos únicamente tras confirmación explícita del usuario, preservando aplicaciones externas autorizadas.
- **Abrir carpeta de logs**: abre `%LOCALAPPDATA%\PADFORGE-IO\logs\` en el Explorador.
- **Exportar diagnóstico**: genera un `.zip` con los `.jsonl` y un `summary.json` enriquecido (versión, .NET, SO, modo operacional, métricas, perfiles y estado de HidHide).
- **Limpiar registros históricos**: elimina archivos `.jsonl` antiguos conservando intacto el archivo de la sesión actual.

### Eventos adicionales de ciclo de vida (Sprint 4.3)

- `HidHide/CliCommandStarted` y `HidHide/CliCommandCompleted` (evidencia exacta incluso ante corte durante apagado).
- `IsolationRecovery/RecoveryPending` (registro pendiente detectado al iniciar).
- `App/ShutdownRequested` y `App/ShutdownCompleted` (cierre normal, desde bandeja o `WindowsSessionEnding`).
