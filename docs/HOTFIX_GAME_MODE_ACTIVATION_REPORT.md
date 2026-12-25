# Informe HOTFIX — Activación del Modo Juego, aislamiento y recuperación del motor

**Fecha:** 25 de diciembre de 2026  
**Referencia base:** commit `a524615` (`main`)  
**Build Release (`PadForge.slnx` + `PadForge.IsolationProbe`):** **`0` advertencias, `0` errores**  
**Pruebas automatizadas:** **`178/178` aprobadas (`171` unitarias + `7` de integración)**  
**Comentarios en código (`src/`, `tests/`, `tools/`):** **`ZERO COMMENTS FOUND`**

---

## 1. Diagnóstico de causa raíz (basado en evidencia real)

El análisis de los registros JSONL del 25 de diciembre (`padforge-20261225-203134-13eaf39628b1.jsonl` y `padforge-20261225-203019-228da9a7a260.jsonl`) y el estado real del sistema confirmó que **no se trata de un fallo de GameInput, ViGEmBus ni HidHide**:

1. **`GAME_MODE_RAWINPUT_ENUM_VISIBLE` (`EXIT=2`, `INCONCLUSIVE`)**
   - Evidencia real de la sonda a las `2026-12-25T20:32:12.793Z`:
     - `XInput=2` (`SLOTS=[2, 3]` — únicamente los 2 virtuales).
     - `DirectInput8=2`, `WinMM=2`, `GameInputPhysical=0`, `GameInputConnected=2`, `GameInputVirtual=2`.
     - `HidOpenPhysical=0`, `BlockedPhysicalCount=2` (`Win32 Error 5 = AccessDenied` en ambos mandos físicos).
     - `HidOpenVirtual=2` (`Opened` en ambos virtuales).
     - **Única causa del `EXIT=2`:** `GetRawInputDeviceList` enumera las rutas de interfaz físicas incluso con HidHide activo (limitación documentada de HidHide).
   - **Por qué funcionó el 23 de diciembre:** ese día se había marcado en memoria la casilla **Permitir sesión de diagnóstico supervisada (experimental)** dentro de Diagnóstico; al reiniciar la app el 25 de diciembre volvió a `false`, y la interfaz no ofrecía ninguna acción directa fuera de Diagnóstico para reintentar en modo supervisado.
2. **Error en modo `Simulado` con `loc:PCIROOT(...)`**
   - [SimulatedInputCaptureSource.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Simulation/SimulatedInputCaptureSource.cs) reutilizaba exactamente las rutas físicas reales del equipo (`USB\VID_045E&PID_028E\000000000001`, `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` y `USB(7)`), colisionando con `device-preferences.json` y los mandos reales.
   - Además, `StartRoutingCoreAsync` no bloqueaba inmediatamente `CaptureMode.Simulated`, lo que producía el rebote `Preview -> Starting -> Preview` visto a las `20:31:44.811`.
3. **Sonda RawInput sin comprobación funcional de acceso**
   - `PadForge.IsolationProbe` solo comprobaba enumeración (`GetRawInputDeviceList`), sin verificar si las rutas exactas devueltas por RawInput podían abrirse o si devolvían `Win32 Error 5 = AccessDenied`.

---

## 2. Soluciones implementadas

| Componente | Cambio | Efecto |
| --- | --- | --- |
| [Program.cs](file:///c:/Users/YAMI/projects/padforge-io/tools/PadForge.IsolationProbe/Program.cs) | Añadido `ProbeReadHandle` sobre **cada ruta RawInput enumerada**, reportando `RawInputAccessiblePhysicalCount`, `RawInputBlockedPhysicalCount`, `RawInputOtherErrorCount` y `RawInputDetails`. | Si RawInput permite abrir un físico → **`GAME_MODE_RAWINPUT_ACCESS_LEAK` (`FAIL`, `EXIT=1`)**. Si enumera pero todos devuelven `AccessDenied` y el resto de APIs están aisladas → **`GAME_MODE_RAWINPUT_ENUM_VISIBLE` (`INCONCLUSIVE`, `EXIT=2`)**. |
| [OperationalMode.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/OperationalMode.cs) | Nuevo estado **`ActivationBlockedInconclusive`** (`OperationalTone.Warning`). | Diferencia claramente bloqueo recuperable (`INCONCLUSIVE`) de error crítico (`Faulted` / `RecoveryRequired`). |
| [GameModeResults.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/GameModeResults.cs) y [GameModeOrchestrator.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/GameModeOrchestrator.cs) | Campos `RawInputAccessBlocked` y `RawInputAccessLeakDetected`. | **Nunca** convierte `EXIT=2` en `PASS`; si hay fuga real (`RawInputAccessLeakDetected`) bloquea incluso con opt-in supervisado; si solo hay enumeración bloqueada ofrece Diagnóstico supervisado. |
| [SimulatedInputCaptureSource.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Simulation/SimulatedInputCaptureSource.cs) | Identidades sintéticas aisladas (`SIM_PAD_0001`, `SIM_PAD_0002`, `SIMROOT(0)#SIM(1/2)`, seriales `SIM0001`/`SIM0002`). | Cero colisión con identidades físicas `loc:PCIROOT(...)` ni con `device-preferences.json`. |
| [CaptureSessionService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/CaptureSessionService.cs) | Guard inmediato contra `CaptureMode.Simulated`, espera breve de estabilización (`150 ms`) tras crear virtuales antes de la sonda, lectura completa de métricas de acceso RawInput, nuevo `StartSupervisedDiagnosticAsync` y reinicio de `_previewCoordinator` al cambiar de modo. | Sin transiciones silenciosas a Simulado; `GameInputV4` permanece seleccionado tras fallo para reintento inmediato sin reiniciar. |
| [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs), [HomeView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/HomeView.xaml) y [ControllersView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/ControllersView.xaml) | Banner ámbar inline **`CanOfferSupervisedRetry`** con botón **`Iniciar diagnóstico supervisado`**. | Si la sonda devuelve `INCONCLUSIVE` por enumeración RawInput bloqueada, el usuario puede iniciar el modo supervisado en 1 clic desde **Inicio** o **Mis mandos**, sin buscarlo en Ajustes/Diagnóstico. |

---

## 3. Comparativa antes vs después

| Aspecto | Antes | Después |
| --- | --- | --- |
| RawInput enumerado en modo juego | Bloqueaba en `Faulted` (rojo) sin distinguir fuga de acceso vs enumeración | Distingue `ACCESS_LEAK` (`FAIL`) de `ENUM_VISIBLE` con acceso bloqueado (`Win32=5`, `ActivationBlockedInconclusive` ámbar) y ofrece **`Iniciar diagnóstico supervisado`** en 1 clic |
| Modo Simulado | Compartía `PCIROOT(80)` y `000000000001` con hardware real y podía intentar iniciar Modo Juego | Identidades sintéticas `SIMROOT`/`SIM0001..2` + bloqueo explícito de Modo Juego e HidHide en modo Simulado |
| Reintento tras fallo | Dejaba la app en `Faulted` sin restaurar preview ni ofrecer botón contextual | Restaura HidHide y virtuales, conserva `GameInputV4`, vuelve a vista previa del mismo origen y habilita reintento inmediato |

---

## 4. Validaciones ejecutadas y pendientes

- **Build `Release`:** `0` advertencias, `0` errores (`PadForge.slnx` + `PadForge.IsolationProbe`).
- **Pruebas automatizadas:** **`178/178` aprobadas** (`171` unitarias + `7` integración; incluye 5 pruebas nuevas en [HotfixGameModeActivationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/HotfixGameModeActivationTests.cs)).
- **Hardware en reposo (solo lectura):** ambos Data Frog S80 detectados (`VID_045E&PID_028E`, `IG_00` y `IG_01`), `HidHide` en `--cloak-off`, `ViGEmBus` y `GameInputRedistService` activos.
- **Validaciones manuales pendientes (NO declaradas PASS aún):**
  1. Cambiar a **GameInput v4** con ambos Data Frog S80 conectados.
  2. Pulsar **ACTIVAR MODO JUEGO**: si aparece el banner ámbar (`INCONCLUSIVE` por enumeración RawInput con acceso bloqueado `Win32=5`), comprobar el nuevo botón **`Iniciar diagnóstico supervisado`**.
  3. Validar ambos mandos en **eFootball** (`X↔Y`, `A↔B`) y verificar `RemapTrace`.
  4. Pulsar **Detener diagnóstico supervisado** (o `Ctrl+Alt+Shift+F10`) y confirmar que HidHide regresa a `--cloak-off` y XInput a `2/4`.
  5. Cambiar a **Simulado** y confirmar que muestra `2 mandos simulados` con claves `SIM` sin tocar los mandos físicos ni intentar activar Modo Juego.
