# Informe Sprint 4.3 — Estabilización final y preparación para distribución

**Fecha:** 23 de diciembre de 2026  
**Workspace:** `C:\Users\YAMI\projects\padforge-io`  
**Baseline previo:** Sprint 4.2 + Hotfixes 4.2.1–4.2.3 + Logging JSONL (`145/145` pruebas)  
**Resultado automatizado Sprint 4.3:** **`153/153` pruebas aprobadas (`146` unitarias + `7` de integración)**, **`0` errores**, **`0` advertencias**, **`0` comentarios en código**.

---

## 1. Resumen de cambios implementados

| Objetivo | Implementación | Estado |
| --- | --- | --- |
| **1. Cierre seguro y `SessionEnding`** | [App.xaml.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/App.xaml.cs) y [MainWindow.xaml.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/MainWindow.xaml.cs): guardia atómica `Interlocked.Exchange` (`PerformOrderlyShutdown`) compartida entre cierre normal (`UserExit`), bandeja (`TrayExit`), apagado/cierre de sesión de Windows (`SessionEnding`, omite el cuadro de cambios sin guardar) y `OnExit`. Captura de `DispatcherUnhandledException` y `UnobservedTaskException`. | **PASS** (automatizado / compilación) |
| **2. Instancia única** | [SingleInstanceLease.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/SingleInstanceLease.cs): `Mutex` (`Local\PADFORGE-IO-SingleInstance`) con manejo de `AbandonedMutexException` y señal de activación (`Local\PADFORGE-IO-ActivateSignal`) para restaurar la ventana existente si se intenta abrir una segunda instancia. | **PASS** (automatizado) |
| **3. Recuperación transaccional e idempotente** | [IsolationRecoveryService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/IsolationRecoveryService.cs): no elimina `isolation-recovery.json` ante errores, cancelación o verificación incompleta; preserva configuraciones preexistentes; omite mutaciones cuando el estado ya coincide. | **PASS** (automatizado) |
| **4. Diagnóstico y recuperación de estados huérfanos** | [DeviceIsolationService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/DeviceIsolationService.cs), [IsolationModels.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/IsolationModels.cs), [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs) y [DiagnosticsView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/DiagnosticsView.xaml): `DiagnoseOrphanStateAsync` (solo lectura en arranque y bajo botón) y `ExplicitRestoreBaselineAsync` (solo tras confirmación explícita del usuario en `MessageBox`, preservando aplicaciones autorizadas externas). | **PASS** (automatizado) |
| **5. Eventos estructurados y flush acotado** | [HidHideCliAdapter.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Windows/HidHideCliAdapter.cs), [IsolationRecoveryService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/IsolationRecoveryService.cs) y [App.xaml.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/App.xaml.cs): registra `CliCommandStarted`, `CliCommandCompleted`, `CliCommandAborted`, `RecoveryPending`, `ShutdownRequested` y `ShutdownCompleted`, con flush acotado (`2 s`). | **PASS** (automatizado) |
| **6. Reducción de llamadas a `HidHideCLI`** | `IsolationRecoveryService.RestoreRecordAsync` ahora ejecuta **1 solo `GetStateAsync`** (`4` CLI en vez de `8`) cuando no hubo mutaciones propias o cuando el estado ya quedó restaurado (idempotencia), manteniendo la doble verificación completa cuando sí se ejecutaron mutaciones. | **PASS** (automatizado) |
| **7. Exportación diagnóstica con metadatos y anonimización** | [DiagnosticExportContext.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/DiagnosticExportContext.cs) y [JsonlFileLogger.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Logging/JsonlFileLogger.cs): `summary.json` incluye `appVersion`, `dotNetVersion`, `osVersion`, `operationalMode`, `hidHideSummary`, `activeProfiles`, `engineMetricsSummary` y `anonymizedIdentities`. Opción UI para hashear identidades físicas/virtuales (`anon-xxxxxxxxxx`, `virtual:anon-xxxxxxxxxx`) preservando nombres de evento, perfil y tiempos. | **PASS** (automatizado) |
| **8. Invariantes preservados** | Perfil `Data Frog S80 - eFootball` (`X↔Y`, `A↔B`), motor determinista, diseño visual Sprint 3.1 y clasificación estricta de aislamiento (`GAME_MODE_RAWINPUT_ENUM_VISIBLE` sigue siendo `INCONCLUSIVE`, nunca convertido a `PASS`). | **PASS** |
| **9. Auditoría de dependencias y propuesta de instalador** | [PACKAGING_PROPOSAL.md](file:///c:/Users/YAMI/projects/padforge-io/docs/PACKAGING_PROPOSAL.md): únicamente `Nefarius.ViGEm.Client 1.21.256` (MIT) en producción; `Domain` y `Application` sin paquetes externos. Propuesta `self-contained win-x64` con Inno Setup 6, rutas separadas (`Program Files` vs `%LOCALAPPDATA%`), permisos `asInvoker` y checklist de desinstalación. **No se construyó instalador.** | **PASS** (documental) |
| **10. Pruebas de regresión Sprint 4.3** | [Sprint43StabilizationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/Sprint43StabilizationTests.cs) (`8` nuevas pruebas): instancia única concurrente, `0` mutaciones (`GetStateCalls == 1`), idempotencia (`GetStateCalls == 1`), fallo CLI y cancelación reteniendo registro, evento `RecoveryPending`, diagnóstico y restauración huérfana preservando apps externas, exportación anonimizada y serialización de `BeginSessionAsync` concurrente. | **PASS** (`153/153`) |

---

## 2. Evidencia de compilación y pruebas

- `dotnet build PadForge.slnx --configuration Release --no-restore` → `0` advertencias, `0` errores.
- `dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release --no-restore` → `0` advertencias, `0` errores.
- `PadForge.IntegrationTests`: `7/7` aprobadas (`0` fallos).
- `PadForge.UnitTests`: `146/146` aprobadas (`0` fallos).
- Escaneo de comentarios (`src/`, `tests/`, `tools/`): `ZERO COMMENTS FOUND`.

*(Hallazgo corregido durante Sprint 4.3: la prueba de `SingleInstanceLease` detectó que `Mutex.WaitOne(0)` es reentrante en el mismo hilo; la prueba se actualizó para ejecutarse en otro hilo simulando un segundo proceso real.)*

---

## 3. Hallazgos de la sesión del 22 de diciembre incorporados

- El cierre inesperado de eFootball del `22/12/2026 21:07:52` coincidió con `Event 26` (memoria virtual baja) y `LiveKernelEvent 141` (`LKD_0x141_Tdr:6_IMAGE_nvlddmkm.sys_Blackwell_UserOC`), patrón idéntico al `21/12/2026 21:02:55`, **sin evidencia de fallo en PADFORGE**.
- La truncación del log a las `22:08:40.184` coincidió con el apagado de Windows iniciado a las `22:08:42.480` durante la segunda lectura `GetStateAsync()` redundante. Con Sprint 4.3, esa verificación redundante se elimina cuando no hubo mutaciones y cada comando CLI ahora registra `CliCommandStarted` antes de lanzarse.

---

## 4. Validaciones manuales / reales pendientes (no declaradas PASS aún)

- Abrir una **segunda instancia** real de `PadForge.Desktop.exe` y confirmar el cuadro de aviso + restauración de la primera ventana desde bandeja.
- Probar **Diagnóstico → Diagnosticar estado huérfano** y **Restaurar estado base (confirmar)** sobre el estado actual residual de HidHide (`--cloak-on` + `isolation-recovery.json` de la sesión `91e59f70e2014a1d8be6be1d7238e3d0`).
- Validar **cierre desde bandeja** (`Salir y restaurar dispositivos`) y **apagado/cierre de sesión de Windows** con una sesión de diagnóstico supervisada activa.
- Validar **exportación anonimizada** real y revisar el `.zip` generado antes de compartirlo.
- Compatibilidad en Windows 10 x64 22H2+ y firma digital Authenticode (pendientes para fase de empaquetado).

---

## 5. Restricciones cumplidas

- Sin comentarios en código fuente.
- Sin modificaciones a drivers, GPU, archivo de paginación, registro de Windows, reWASD ni archivos de eFootball.
- Sin activación automática de HidHide ni de Modo Juego.
- Sin construcción del instalador.
- Sin commits ni `git push`.
