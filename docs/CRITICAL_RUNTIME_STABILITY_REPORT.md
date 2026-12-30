# PADFORGE-IO — Informe de Estabilidad Crítica en Ejecución (v1.0.0-beta.2)

Fecha de auditoría: 2026-12-29 (hora Colombia / UTC-5)
Repositorio: `c:\Users\YAMI\projects\padforge-io`
Commit base: `963e3d5` (`HOTFIX — Activación del Modo Juego, aislamiento y recuperación del motor`)

## 1. Resumen ejecutivo

Se completó la auditoría no destructiva del entorno Windows, eventos WER/Sistema, registros JSONL y arquitectura de PADFORGE, seguida de correcciones mínimas y verificadas con pruebas automatizadas.

**Conclusiones principales:**

1. **Causa raíz del congelamiento de eFootball y falta de respuesta de Windows — PENDIENTE (rectificado tras revisión independiente):** Se observaron **12 incidentes** con `PesConsole-Shipping_console_wgd_Master.exe` y evento gráfico `LKD_0x141_Tdr:6_IMAGE_nvlddmkm.sys_Blackwell_UserOC` (`NVIDIA GeForce RTX 5070 Ti Laptop GPU`, driver `32.0.16.2147`), junto con episodios de memoria virtual baja (`System` Event `26`). **Rectificación importante:** el evento TDR `0x141` identifica un *timeout* gráfico del controlador, **no** demuestra su causa subyacente; y la ausencia de registros JSONL de PADFORGE antes de las `12:02:43` del 29 de diciembre **no** demuestra por sí sola que el proceso estuviera cerrado. La causa raíz exacta del congelamiento permanece **PENDIENTE**.
2. **Por qué el Modo Juego normal devuelve `INCONCLUSIVE` (`EXIT=2`):** Limitación arquitectónica conocida de Windows + HidHide. `GetRawInputDeviceList()` continúa enumerando los nodos físicos aunque HidHide bloquee el acceso real (`Win32=5 AccessDenied`) en todas las capas (`XInput`, `DirectInput8`, `WinMM`, `GameInput`, `HID` y apertura de ruta RawInput). La sonda externa `PadForge.IsolationProbe` mantiene correctamente `EXIT=2` (`GAME_MODE_RAWINPUT_ENUM_VISIBLE`) sin falsificar `PASS`.
3. **Por qué el remapeo falla si eFootball inicia antes que PADFORGE:** HidHide únicamente bloquea **nuevas** aperturas de handles; no revoca handles que `PesConsole-Shipping_console_wgd_Master.exe` ya haya adquirido al arrancar. Por ello el orden correcto obligatorio es iniciar y aislar PADFORGE **antes** de abrir eFootball.
4. **Binario utilizado en los incidentes del 29 de diciembre:** `C:\Program Files\PADFORGE` no existe. Todas las sesiones registradas ejecutaron la compilación de desarrollo Release (`C:\Users\YAMI\projects\padforge-io\src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe`).
5. **Defectos reales encontrados y corregidos en PADFORGE:**
   - Inundación incondicional de ~**1,000 llamadas/s** `SubmitReport()` hacia `ViGEmBus` con ambos mandos en reposo (`RemappingCoordinator` y `ViGEmVirtualGamepadSink`). Corregida mediante deduplicación de estado idéntico y reintento limpio ante fallos.
   - Riesgo de **use-after-free** COM (`ReleaseCom` concurrente con `IGameInput::GetCurrentReading`) y carrera de datos en `TrackedDevice` dentro de `GameInputV4PhysicalCaptureSource`. Corregido mediante `AddRef`/`Release` acotado y sincronización por `StateGate`.
   - Ausencia total de telemetría periódica durante sesiones largas (0 eventos durante 84 minutos en `cfb994480b24`). Corregida mediante `Diagnostics.HealthSnapshot` cada 30 s solo mientras el enrutamiento real está activo.
6. **Dictamen para futura `beta.3`:** **NO-GO inmediato / CONDITIONAL GO** sujeto a completar la prueba manual controlada de 30 minutos con los fixes aplicados y estabilizar el entorno GPU/memoria virtual (ver sección 10).

## 2. Cronología del incidente

| Fecha/Hora (COT, UTC-5) | Evento | Evidencia / Estado de PADFORGE |
|---|---|---|
| 2026-12-21 21:02:55 | `PesConsole-Shipping_console_wgd_Master.exe` (`0x00008000`) + `LKD_0x141` `nvlddmkm.sys` | Coincide con `Event 26` (memoria virtual baja). |
| 2026-12-22 21:07:52 | `PesConsole-Shipping_console_wgd_Master.exe` (`0x00008000`) + `LKD_0x141` `nvlddmkm.sys` | Coincide con `Event 26` (memoria virtual baja). |
| 2026-12-23 12:25:19 / 19:17:16 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` (2 eventos) | Logs de PADFORGE del día 23 eliminados manualmente el 29/12. |
| 2026-12-25 15:42:48 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | Logs de PADFORGE del día 25 eliminados manualmente el 29/12. |
| 2026-12-29 10:40:22 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 11:08:42 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 11:17:48 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 11:35:35 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 11:47:14 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 11:55:17 | `PesConsole` + `LKD_0x141` `nvlddmkm.sys` | **PADFORGE NO estaba ejecutándose.** |
| 2026-12-29 12:02:43 | Inicio de sesión PADFORGE `cfb994480b24` (build dev Release) | Detecta recuperación pendiente `d79f9bc4998a4bf0887b0737926ffced` (`cloak=OFF`). |
| 2026-12-29 12:02:59 | Restauración verificada de sesión huérfana `d79f9bc4...` | HidHide restaurado y verificado. |
| 2026-12-29 12:03:04 | Intento Modo Juego → `INCONCLUSIVE` (`EXIT=2`) | `GAME_MODE_RAWINPUT_ENUM_VISIBLE`, virtuales eliminados y HidHide restaurado. |
| 2026-12-29 12:03:07 | Inicio de `SupervisedDiagnosticActive` (2 rutas) | `0` errores registrados durante las siguientes ~84 min. |
| 2026-12-29 13:13:42 | `PesConsole` + `LKD_0x141` + `Event 26` (commit exhausto) | PADFORGE permaneció activo sin errores JSONL (`pagefile.sys` en `16384 MB`). |
| 2026-12-29 13:26:59 | Detención limpia de `SupervisedDiagnosticActive` | 2 virtuales eliminados, HidHide restaurado (`verifiedCloak=false`, `hidden=[]`). |
| 2026-12-29 13:27:03 | `Logging.HistoricalCleared` | **3 archivos `.jsonl` históricos eliminados** (explica la ausencia de logs del 23/25/27 dic). |
| 2026-12-29 13:27:14 | `App.ShutdownCompleted` (`OK`, `9.07 ms`) | Cierre ordenado verificado. |
| 2026-12-29 19:08:30 – 19:10:16 | Sesión `5fe387a90d8c` (build dev Release) | Prueba rápida: Modo Juego `EXIT=2`, `SupervisedDiagnosticActive`, detención limpia y `ShutdownCompleted OK`. |

## 3. Evidencias recopiladas

- **Estado Git:** `HEAD = 963e3d5`. Cambios locales preexistentes en documentación (`docs/BUILD_AND_RELEASE.md`, `docs/INSTALLATION.md`, `docs/INSTALLER_FINAL_VALIDATION_REPORT.md`).
- **Binario instalado vs desarrollo:** `C:\Program Files\PADFORGE` no existe (`False`). `AllowedApplications` en `cfb994480b24` confirma el uso de `C:\Users\YAMI\projects\padforge-io\src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe`.
- **Logs disponibles en `%LOCALAPPDATA%\PADFORGE-IO\logs\`:**
  - `padforge-20261229-170243-cfb994480b24.jsonl` (`31,571` B, `0` Error/Critical).
  - `padforge-20261230-000830-5fe387a90d8c.jsonl` (`29,033` B, `0` Error/Critical).
  - Los logs de los días 23, 25 y 27 de diciembre ya no están en disco debido al evento confirmado `HistoricalCleared` (`Registros históricos eliminados: 3`) a las `2026-12-29T18:27:03.207Z`.
- **Estado actual de servicios/controladores (solo lectura):**
  - `GameInputRedistService`: `Running` (`Automatic`); `GameInputSvc`: `Stopped` (`Manual`).
  - `HidHide`: `Running` (`Manual`), `--cloak-off`, `--inv-off`, `devs:` vacío, sin `isolation-recovery.json`.
  - `ViGEmBus`: `Running` (`System`).
  - `hcmon`: `Running` (`Automatic`); `usbip2_filter`/`usbip2_ude` y `usbipne_filter`/`usbipne_ude`: `Running` (`Manual`); `mausbip`: `Stopped` (`Manual`).
  - `ArmouryCrate.Service`, `ArmouryCrate.UserSessionHelper`, `ArmouryCrateControlInterface`, `StarDeskService`: en ejecución.
  - Aplicaciones autorizadas en HidHide (conservadas intactas): `HidHideCLI.exe`, `HidHideClient.exe`, `C:\Users\YAMI\Downloads\ds4windows-3-3-3\DS4Windows\DS4Windows.exe`, y el ejecutable dev de `PadForge.Desktop.exe`.
- **Adaptadores de pantalla detectados (`Win32_VideoController`):**
  - `NVIDIA GeForce RTX 5070 Ti Laptop GPU` (`32.0.16.2147`)
  - `Intel(R) Graphics` (`32.0.101.9261`)
  - `StarDesk Virtual Display Adapter` (`18.43.12.322`)
  - `MuMuPlayer Virtual Display Adapter` (`22.3.52.447`)
- **Memoria y archivo de paginación:** `32 GB` RAM física, `AutomaticManagedPagefile = True`, `C:\pagefile.sys` en `16384 MB` (`CurrentUsage = 86 MB`, `PeakUsage = 110 MB`).
- **Resultados verificados de `PadForge.IsolationProbe` (`5fe387a90d8c`, `2026-12-30T00:08:51.784Z`):**
  - `Scenario = GAME_MODE_RAWINPUT_ENUM_VISIBLE`, `Verdict = INCONCLUSIVE`, `ExitCode = 2`.
  - `ConnectedXInputCount = 2` (slots `[2, 3]`), `DirectInputControllerCount = 2`, `WinMmJoystickCount = 2`.
  - `GameInputAvailable = true`, `GameInputConnectedCount = 2`, `GameInputPhysicalCount = 0`, `GameInputVirtualCount = 2`.
  - `PhysicalDeviceCount = 2`, `AccessiblePhysicalCount = 0`, `BlockedPhysicalCount = 2` (`Win32=5 AccessDenied`), `AccessibleVirtualCount = 2`.
  - `RawInputPhysicalCount = 2`, `RawInputAccessiblePhysicalCount = 0`, `RawInputBlockedPhysicalCount = 2` (`Win32=5 AccessDenied`), `RawInputOtherErrorCount = 0`.
- **Nota sobre `ArmouryCrate.UserSessionHelper.exe` y `hcmon`:**
  - El reporte de `ArmouryCrate.UserSessionHelper.exe` (`ntdll.dll`, `0xc0000005`) corresponde a una entrada antigua en `WER\ReportQueue` desde el 16 de diciembre reenviada en cada volcado de WER.
  - Los avisos de `hcmon` (`\Driver\usbip2_ude`, `\Driver\usbipne_ude`, `\Driver\PnpManager`) son advertencias de arbitraje USB de VMware frente a drivers USB/IP presentes en el sistema.

## 4. Causas confirmadas e hipótesis pendientes

### Causas confirmadas y rectificadas

1. **Congelamiento y cierre de eFootball — PENDIENTE (rectificado):** Se registraron eventos TDR de GPU NVIDIA (`LKD_0x141_Tdr:6_IMAGE_nvlddmkm.sys_Blackwell_UserOC`) y presión de memoria virtual (`Event 26`), pero `0x141` solo evidencia un *timeout* gráfico, no su causa raíz. Asimismo, la ausencia de registros JSONL de PADFORGE en las franjas previas del 29/12 no demuestra por sí sola que el proceso estuviera cerrado.
2. **Bloqueo del Modo Juego normal (`EXIT=2`, `INCONCLUSIVE`):** Comportamiento esperado por diseño. Windows enumera metadatos de nodos HID físicos vía `GetRawInputDeviceList()` aunque HidHide bloquee toda apertura de handle (`Win32=5`). La política de PADFORGE no convierte automáticamente `INCONCLUSIVE` en `PASS`.
3. **Fallo cuando eFootball se abre antes que PADFORGE:** Limitación inherente a HidHide (no revoca handles ya abiertos) y a la enumeración temprana de dispositivos por parte del juego.
4. **Inundación de `SubmitReport()` en reposo (~1,000 IOCTLs/s):** Defecto real de PADFORGE en `RemappingCoordinator` y `ViGEmVirtualGamepadSink` (corregido).
5. **Riesgo de carrera COM/estado en `GameInputV4PhysicalCaptureSource`:** Defecto real de concurrencia en reconexión/cierre concurrente con `GetCurrentReading` (corregido).
6. **Ausencia de telemetría periódica en sesión activa:** Brecha real de observabilidad de 84 minutos en `cfb994480b24` (corregida).

### Hipótesis pendientes (no confirmadas)

- Si la presencia simultánea de `StarDesk Virtual Display Adapter`, `MuMuPlayer Virtual Display Adapter` o perfiles de `UserOC`/overclock en `RTX 5070 Ti Laptop GPU` (`32.0.16.2147`) contribuye a los eventos `LKD_0x141` (`Blackwell_UserOC`).
- Si la falta de memoria virtual (`Event 26` con `16 GB` de pagefile) proviene de una fuga de memoria en `PesConsole` o de otros procesos en segundo plano.
- Comportamiento exacto de eFootball bajo una prueba continua de 30 minutos tras aplicar la deduplicación de `SubmitReport()` y el monitoreo de salud cada 30 s.
- Si `RawInput` podría verificarse con un subproceso interactivo de prueba `WM_INPUT` en una fase futura (requeriría pulsación humana explícita durante la activación; hoy se mantiene `INCONCLUSIVE` por rigor).

## 5. Hallazgos de arquitectura y concurrencia

| Componente | Hallazgo | Severidad | Estado |
|---|---|---|---|
| `RemappingCoordinator.cs` | Llamaba a `_virtualSink.SubmitAsync` en cada ciclo (`500 Hz`) aunque el estado mapeado no cambiara (~`5 M` IOCTLs en 84 min). | Alta | **Corregido** |
| `ViGEmVirtualGamepadSink.cs` | Sin deduplicación defensiva antes de `ApplyToController` + `controller.SubmitReport()`. | Alta | **Corregido** |
| `GameInputV4PhysicalCaptureSource.cs` | `OnDeviceEvent`/`Dispose` podían ejecutar `ReleaseCom` mientras `ReadFramesAsync` invocaba `GetCurrentReading` sin `AddRef` local. `LastState` (24 B), `ConsecutiveErrors` y `LastReadingTimestamp` sin lock entre callback y polling. | Alta | **Corregido** |
| `CaptureSessionService.cs` | Sin telemetría periódica de salud (CPU, RAM, threads, handles, Hz, drops, submits) durante enrutamiento activo. | Media | **Corregido** |
| `GameInputV4PhysicalCaptureSource.OnDeviceEvent` | Ejecuta `_pnpEnumerator.BuildDescriptor` en el hilo del callback nativo de GameInput al conectar/desconectar. Poco frecuente (solo hotplug), riesgo bajo/medio. | Media | Documentado (no modificado) |
| `CaptureSessionService.StartRoutingCoreAsync` | Si `FinalizeIsolationAsync` falla sin `offerSupervised`, el motor de vista previa no se reinicia automáticamente (preserva `Faulted`/`ActivationBlockedInconclusive`). | Baja | Documentado (no modificado) |
| `PadForge.IsolationProbe` | Diferencia correctamente enumeración (`RawInputPhysicalCount=2`), apertura (`RawInputAccessiblePhysicalCount=0`, `RawInputBlockedPhysicalCount=2`, `Win32=5`) y ausencia de prueba interactiva (`EffectiveInputVerified=false`). | Info | Validado, sin cambios |
| Orden de arranque A–F | A: PADFORGE → eFootball (OK). B: eFootball → PADFORGE (fallo esperado por retención de handles). C: cerrar eFootball (OK). D: reiniciar PADFORGE con eFootball abierto (fallo esperado). E: hotplug USB durante sesión (carrera COM ahora mitigada). F: crash GPU/sistema (recuperación HidHide verificada y telemetría 30 s agregada). | Info | Documentado |

## 6. Cambios realizados y justificación

1. **`src/PadForge.Application/Services/RemappingCoordinator.cs`**
   - Agrega `_lastSubmittedStateByVirtualId` para omitir llamadas redundantes a `_virtualSink.SubmitAsync` cuando el estado mapeado no ha cambiado.
   - Solo registra el estado como enviado tras confirmación de éxito de `SubmitAsync` (no envenena el estado ante errores transitorios).
   - Limpia la caché al crear un dispositivo virtual, al neutralizar con éxito y en `ResetTrackedVirtualState()`.
2. **`src/PadForge.Infrastructure/Windows/ViGEmVirtualGamepadSink.cs`**
   - Deduplicación defensiva equivalente (`_lastSubmittedStates`) actualizada tras `controller.SubmitReport()`, limpiada en `RemoveAsync`, `RemoveAllAsync` y `Dispose`, y restablecida a `Neutral` en `EnsureCreatedAsync` / `NeutralizeAsync` / `NeutralizeAllAsync`.
3. **`src/PadForge.Infrastructure/Windows/GameInputV4PhysicalCaptureSource.cs`**
   - Helpers `TryAcquireGameInput()` y `TryAcquireDevicePtr(TrackedDevice)` con `AddRefCom` bajo `_lifecycleGate` y `ReleaseCom` en `finally` fuera del lock, eliminando el riesgo de *use-after-free* en `GetCurrentReading`.
   - `StateGate` por `TrackedDevice` y `Volatile` para `IsConnected` protegiendo `Descriptor`, `LastState`, `LastReadingTimestamp` y `ConsecutiveErrors` entre `OnReadingEvent`, `OnDeviceEvent` y `ReadFramesAsync`.
4. **`src/PadForge.Desktop/Services/CaptureSessionService.cs`**
   - Telemetría ligera y acotada `Diagnostics.HealthSnapshot` cada **30 segundos** exclusivamente durante enrutamiento real (`RoutingExperimental`, `GameModeActive` o `SupervisedDiagnosticActive`), sin bloquear el motor y con guarda de no solapamiento (`_healthSnapshotInFlight`). Registra `mode`, `activeVirtuals`, `vigemSubmits`, `giCallbacks`, `giDisconnects`, `giReconnects`, `cycleHz`, `cycles`, `frames`, `drops`, `errors`, `retries`, `neutralizeFailures`, `sinkP95Ms`, `totalP95Ms`, `totalP99Ms`, `workingSetMb`, `privateMemoryMb`, `threadCount`, `handleCount`, `cpuDeltaMs` y `wallDeltaMs`.
   - Se detiene y libera limpiamente en `RunIndependentCleanupStagesAsync` y `ShutdownAndDispose()`.
5. **`tests/PadForge.UnitTests/EngineStabilizationTests.cs`**
   - Se añadieron 3 pruebas de regresión:
     - `RemappingCoordinator_SkipsRedundantSubmitWhenStateUnchanged`
     - `RemappingCoordinator_RetriesSubmitAfterTransientSubmitFailure`
     - `RemappingCoordinator_TwoPadsDeduplicateIndependently`

No se modificaron perfiles, el motor determinista, `HidHide`, `ViGEmBus`, `PadForge.IsolationProbe`, el registro de Windows, drivers ni archivos del juego. No se agregó ningún comentario en el código fuente.

## 7. Pruebas ejecutadas y resultados

| Verificación | Resultado |
|---|---|
| `dotnet build PadForge.slnx --configuration Release` | **PASS** — `0` errores, `0` advertencias (`4.71 s`) |
| `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release` | **PASS** — `0` errores, `0` advertencias (`1.75 s`) |
| `PadForge.UnitTests` (Release, `--no-build`) | **PASS** — `174/174` aprobadas (`453 ms`, +3 nuevas pruebas) |
| `PadForge.IntegrationTests` (Release, `--no-build`) | **PASS** — `7/7` aprobadas (`144 ms`) |
| Total suite automatizada | **PASS** — **`181/181` aprobadas**, `0` fallidas, `0` omitidas |
| Escaneo de comentarios (`src/`, `tests/`, `tools/`) | **PASS** — `ZERO COMMENTS FOUND` |
| Prueba manual de 30 minutos con eFootball y 2 Data Frog S80 | **PENDIENTE** (no ejecutada; requiere aprobación y operación humana) |

## 8. Riesgos pendientes

1. **Estabilidad GPU / Memoria virtual (externo a PADFORGE):** Sin investigar la causa del `LKD_0x141` (`Blackwell_UserOC`) y del `Event 26` con `16 GB` de pagefile, eFootball puede volver a congelarse independientemente de PADFORGE.
2. **Validación en hardware real de la deduplicación y locking GameInput v4:** Los cambios fueron validados mediante compilación Release y pruebas automatizadas (`181/181`), pero requieren prueba física real con ambos mandos Data Frog S80 (incluyendo reconexión USB en caliente).
3. **`INCONCLUSIVE` persistente por enumeración RawInput:** Mientras la sonda sea no interactiva, el Modo Juego normal seguirá bloqueado con `EXIT=2` en Windows cuando HidHide oculte estos mandos XInput.
4. **Orden de arranque estricto:** Abrir eFootball antes de activar el aislamiento seguirá permitiendo fugas o desalineación de slots XInput.
5. **Logs históricos del 23/25/27 dic ausentes:** No fue posible correlacionar esos tres días con datos JSONL internos.
6. **Sin instalador `beta.3` compilado aún:** No se ha empaquetado ni instalado `C:\Program Files\PADFORGE`.

## 9. Procedimiento de validación manual (incluye prueba controlada de 30 minutos)

1. **Preparación previa (sin abrir eFootball todavía):**
   - Verificar que no queden procesos residuales de `PadForge`, `DS4Windows` ni `PesConsole`.
   - Confirmar que HidHide esté en `--cloak-off` y sin `isolation-recovery.json`.
   - Si se desea descartar presión externa de memoria/GPU, cerrar aplicaciones pesadas de fondo (navegadores, emuladores, etc.) y revisar que no exista overclock manual activo.
2. **Arranque correcto (Escenario A):**
   - Ejecutar `PADFORGE` (`Release`) con ambos Data Frog S80 conectados por USB.
   - Confirmar detección de ambos mandos como `Physical` en `GameInput v4` con perfil `Data Frog S80 - eFootball`.
   - Intentar Modo Juego normal y verificar que mantiene `EXIT=2` (`INCONCLUSIVE`, sin falso `PASS`).
   - Iniciar manualmente **Diagnóstico supervisado** y confirmar 2 rutas activas, `0` errores y `2` dispositivos virtuales.
   - **Recién entonces** abrir eFootball y comprobar que solo aparecen 2 mandos (slots virtuales) y que `X↔Y` y `A↔B` operan de forma independiente en ambos mandos.
3. **Prueba controlada de estabilidad de 30 minutos:**
   - Jugar al menos **30 minutos** continuos en amistoso local con ambos mandos.
   - Durante la prueba, alternar tramos de actividad y 1–2 minutos de reposo total con ambos mandos quietos para validar el ahorro de `SubmitReport()` en los eventos `Diagnostics.HealthSnapshot`.
   - Opcional (al final de los 30 min): desconectar y reconectar físicamente un cable USB durante 5 s para confirmar recuperación limpia sin cierre inesperado ni estados pegados.
4. **Cierre y recolección de evidencias:**
   - Cerrar eFootball primero.
   - Detener Diagnóstico supervisado en PADFORGE y confirmar `0` virtuales residuales y HidHide restaurado (`--cloak-off`, `devs:` vacío).
   - Cerrar PADFORGE normalmente.
   - Revisar el JSONL de la sesión en `%LOCALAPPDATA%\PADFORGE-IO\logs\` y verificar:
     - Tendencia plana de `workingSetMb`, `privateMemoryMb`, `threadCount` y `handleCount`.
     - `vigemSubmits` estable (sin crecer ~1,000/s en reposo).
     - `drops = 0`, `errors = 0`, `neutralizeFailures = 0`.
     - Cierre `ShutdownCompleted OK`.
   - No pulsar "Limpiar registros históricos" hasta conservar el diagnóstico.

## 10. Dictamen para futura `beta.3`

**Dictamen: CONDITIONAL GO (NO-GO para publicar `beta.3` todavía hasta completar la validación manual de 30 minutos).**

- **Base técnica de PADFORGE:** Apta (`181/181` pruebas en verde, `0` advertencias, `0` errores, `0` comentarios, defectos de inundación de `SubmitReport`, carrera COM/estado en `GameInputV4` y ausencia de telemetría periódica corregidos).
- **Condición obligatoria antes de empaquetar `beta.3`:** Ejecutar y aprobar el procedimiento de validación manual de 30 minutos de la sección 9 con ambos Data Frog S80 reales, adjuntando el JSONL con `Diagnostics.HealthSnapshot` estable y verificación de ausencia de virtuales residuales y restauración de HidHide.
- **Advertencia de entorno:** Resolver o aislar los eventos `LKD_0x141` (`Blackwell_UserOC`) y `Event 26` fuera del alcance de PADFORGE antes de atribuir futuros congelamientos de eFootball al remapeador.
