# Informe de Sprint 4.2 — Hardening Final, Aislamiento Real y Preparación para eFootball

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fecha** | `2026-12-22` |
| **Compilación Release** | `PadForge.slnx` y `PadForge.IsolationProbe`: **`0` errores, `0` advertencias** |
| **Pruebas automatizadas** | **`113/113` aprobadas** (`106` unitarias + `7` integración) |
| **Comentarios en código (`src/`, `tests/`, `tools/`)** | **`ZERO COMMENTS FOUND`** |
| **Veredicto hardening y preparación** | **`PASS`** |
| **Veredicto aislamiento real en vivo y compatibilidad eFootball** | **`INCONCLUSIVE`** (pendiente activación manual y prueba humana dentro del juego) |

## 1. Hallazgos auditados y correcciones aplicadas (Fase 1)

1. **`DeviceIsolationService.cs` — resolución individual estricta:**
   - Reemplazada la recolección plana de `ResolveExactTargets` por `ResolveTargetsPerIdentity`.
   - Ahora **cada** mando físico seleccionado debe resolver de forma inequívoca al menos una instancia elegible de HidHide (`present && gamingDevice`).
   - Rechaza identidades duplicadas, resoluciones parciales (por ejemplo, 2 seleccionados y solo 1 resuelto), instancias compartidas entre dos mandos, teclados, ratones, hubs USB, dispositivos ambiguos y virtuales propios.
2. **`CaptureSessionService.cs` — limpieza independiente por etapas y exclusión de carreras:**
   - Serialización global de `SwitchPreviewModeAsync`, `StartRoutingCoreAsync`, `StopRealRoutingAsync`, `EmergencyStopAsync` y `RecoverPendingIsolationAsync` mediante `_sessionGate`.
   - Bandera atómica `_emergencyRequested` verificada antes de cada etapa irreversible durante la activación.
   - `RunIndependentCleanupStagesAsync` ejecuta 4 etapas independientes con `try/catch` y timeouts acotados (`3 s` motor, `2 s` neutralización, `3 s` eliminación de virtuales, `8 s` restauración HidHide). Una cancelación del usuario **no** impide intentar la restauración de HidHide.
   - Tras aplicar HidHide, el estado pasa primero a `IsolationApplied`; solo se promueve a `GameModeActive` si **`PadForge.IsolationProbe.exe --mode game --expected-routes <N>`** devuelve `EXIT=0` (`PASS`).
3. **`IsolationRecoveryService.cs` — verificación completa de restauración:**
   - Además de dispositivos ocultos y estado global de cloaking, ahora verifica explícitamente que cada aplicación añadida por PADFORGE haya sido desregistrada (`AddedApplications`).
   - Preserva siempre configuraciones preexistentes y cambios externos; solo elimina `isolation-recovery.json` cuando las 3 verificaciones pasan (si no, `RequiresRecovery = true`).
4. **`tools/PadForge.IsolationProbe/Program.cs` — taxonomía real y códigos de salida:**
   - Nuevos argumentos `--expected-routes <N>`, `--mode <base|restored|experimental|game>` y `--json`.
   - Distingue `Opened`, `AccessDenied`, `NotFound`, `InvalidPath`, `SharingViolation` y `OtherError` con `Win32Error` explícito. Nunca trata una excepción arbitraria como prueba de aislamiento.
   - Códigos de salida: **`0 = PASS`**, **`1 = FAIL`**, **`2 = INCONCLUSIVE`**.
5. **Estado operacional y sincronización de perfiles/mensajes:**
   - Nuevo estado `OperationalMode.IsolationApplied` (`AISLAMIENTO CONFIGURADO`, tono ámbar) separado de `GameModeActive` (`MODO JUEGO ACTIVO`, tono verde).
   - Eliminados mensajes fijos residuales de `"vista previa"` en `EditorVirtualTargetLabel`, `MainViewModel`, `ProfileItemViewModel`, `TrayIconService` y `MappingEditorView.xaml` (ahora enlazado a `OperationalDescription`).
   - `MainViewModel` sincroniza `RealRouteProfile1`/`RealRouteProfile2` automáticamente con el perfil asignado en `Mis mandos` y selecciona `2` rutas por defecto al detectar ambos mandos configurados (sin activar nunca automáticamente).

## 2. Inspección posterior al reinicio (Fase 3 — solo lectura)

| Componente | Estado verificado |
| --- | --- |
| `HidHideCLI.exe` | **`1.5.230.0`** — Firma **`Valid`** (`Nefarius Software Solutions e.U.`) |
| `HidHide.sys` | **`1.4.181.0`** — Firma **`Valid`** (Microsoft WHCP) |
| Servicio `HidHide` | `Running` (`Manual`) — PnP `ROOT\SYSTEM\0005` |
| Servicio `ViGEmBus` | `Running` (`System`) — PnP `ROOT\SYSTEM\0002` |
| Configuración HidHide | `--cloak-off`, `--inv-off`, `app-list` solo `HidHideCLI.exe`, `dev-list` vacío |
| Recuperación pendiente | `RECOVERY_PENDING=False` |
| Mandos USB físicos | `USB\VID_045E&PID_028E\000000000001` (`IG_00`) y `5&230B0289&0&7` (`IG_01`) |
| `PadForge.IsolationProbe --mode base --expected-routes 2` | **`VERDICT=PASS (EXIT=0)`**, `XINPUT=2/4 SLOTS=[0,1]`, `HID_PHYSICAL=OPEN:2 BLOCKED:0 OTHER_ERR:0 / TOTAL:2`, `HID_VIRTUAL=OPEN:0 / TOTAL:0`, `GAMEINPUT_AVAILABLE=True CONNECTED=2` |
| `PadForge.IsolationProbe --mode game --expected-routes 2` (control negativo) | **`VERDICT=FAIL (EXIT=1)`** |

## 3. Preferencias verificadas para prueba real (Fase 4)

En `profiles/state/device-preferences.json`:
- **Mando 1** (`loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)`): **`efootball-personalizado`** (`X → Y`, `Y → X`, resto `1:1`).
- **Mando 2** (`loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)`): **`predeterminado`** (`1:1`).
- Atajos preservados: **`Ctrl+Alt+Shift+F10`** (global), **`Ctrl+Shift+F12`** (en aplicación) y botón **`PARADA DE EMERGENCIA`**.

## 4. Pruebas automatizadas añadidas (`HardeningSprint42Tests.cs`)

- 2 mandos seleccionados y solo 1 resuelto → rechazado sin mutaciones.
- Identidades duplicadas/ambigüedad → rechazadas sin crear archivo de recuperación.
- Instancia HID compartida entre dos identidades → rechazada.
- Cancelación durante activación → rollback limpio completo.
- Fallo desregistrando aplicación durante recuperación → `RequiresRecovery = true`, JSON conservado y app preexistente intacta.
- Distinción `IsolationApplied` vs `GameModeActive`.
- Fallo al crear el segundo mando virtual → propagado correctamente.
- Dos llamadas consecutivas a `EndSessionAsync` → idempotentes.

## 5. Procedimiento breve de validación humana (Fase 5)

1. En **PADFORGE** (abierto en Release), ve a **Inicio** o **Mis mandos**, verifica `Mando 1 → eFootball personalizado`, `Mando 2 → Predeterminado` y pulsa **ACTIVAR MODO JUEGO** (con HidHide marcado).
2. Comprueba que el estado pasa a **MODO JUEGO ACTIVO** (o revisa el aviso si queda en **AISLAMIENTO CONFIGURADO**).
3. Ejecuta en otra terminal:
   `tools\PadForge.IsolationProbe\bin\Release\net10.0-windows\PadForge.IsolationProbe.exe --mode game --expected-routes 2`
   (esperado: `SCENARIO=GAME_MODE`, `VERDICT=PASS`, `EXIT=0`).
4. Abre `joy.cpl` y confirma que solo se ven los **2 mandos Xbox 360 virtuales**.
5. Verifica **`X ↔ Y`** independiente en `Mando 1` y `1:1` en `Mando 2`.
6. Prueba **`LT` y `RT` simultáneos**, sticks, cruceta y demás botones en ambos mandos.
7. Minimiza PADFORGE y pulsa **`Ctrl+Alt+Shift+F10`** para comprobar la parada de emergencia global.
8. Ejecuta `PadForge.IsolationProbe.exe --mode restored --expected-routes 2` y confirma `BASE_OR_RESTORED` (`EXIT=0`).
9. Realiza la primera prueba manual dentro de **eFootball** (Xbox para Windows).

**Recuperación manual ante cierre inesperado:** sigue [`docs/RECOVERY_GUIDE.md`](RECOVERY_GUIDE.md) (`HidHideCLI.exe --cloak-off`, revisar `isolation-recovery.json`, desocultar solo las instancias añadidas por PADFORGE).

## 6. Archivos modificados y creados

- Modificados: `OperationalMode.cs`, `DeviceIsolationService.cs`, `IsolationRecoveryService.cs`, `CaptureSessionService.cs`, `MainViewModel.cs`, `ProfileItemViewModel.cs`, `TrayIconService.cs`, `MappingEditorView.xaml`, `tools/PadForge.IsolationProbe/Program.cs`, `README.md`.
- Creados: `tests/PadForge.UnitTests/HardeningSprint42Tests.cs`, `docs/SPRINT_04_2_REPORT.md`.
- **Sin** cambios de drivers, registro, reWASD, commits ni push.
