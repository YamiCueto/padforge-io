# ADR-008 — Experiencia de Modo Juego de 1 Clic y Limitación de Enumeración RawInput

- **Estado:** Propuesto (requiere aprobación explícita antes de implementar en P1)
- **Fecha:** 2026-12-29
- **Contexto relacionado:** `ADR-003-VIRTUAL-OUTPUT.md`, `ADR-007-DEVICE-ISOLATION.md`, `P0_RUNTIME_STABILIZATION_REPORT.md`

## Contexto y problema

Durante las pruebas reales con dos mandos **Data Frog S80** y **HidHide** activo:

- Las capas de acceso efectivo (`XInput`, `DirectInput8`, `WinMM`, `GameInput`, `HID` y la apertura de rutas RawInput) devuelven `AccessDenied` (`Win32=5`) para todas las interfaces físicas verificadas.
- Sin embargo, `GetRawInputDeviceList()` continúa enumerando las rutas nominales de los nodos HID físicos aunque estén bloqueados por HidHide.
- Por rigor de seguridad, `PadForge.IsolationProbe` emite `EXIT=2` (`INCONCLUSIVE`, escenario `GAME_MODE_RAWINPUT_ENUM_VISIBLE`), impidiendo activar el **Modo Juego normal** y obligando al usuario a usar **Diagnóstico supervisado**.
- Adicionalmente, si **eFootball** se abre antes que PADFORGE, retiene handles físicos abiertos que HidHide no revoca retroactivamente.

El objetivo de producto para P1 es permitir **Modo Juego en un clic**, sin depender permanentemente de un modo experimental ni relajar los criterios de aislamiento.

## Alternativas evaluadas

| Opción | Descripción | Ventajas | Riesgos / Limitaciones | Dictamen |
|---|---|---|---|---|
| **A. Sonda interactiva `WM_INPUT` en subproceso externo (`RIDEV_INPUTSINK`)** | Al activar Modo Juego, un proceso externo **no autorizado** en HidHide se suscribe a `WM_INPUT` (`HID` gamepads) durante una breve ventana guiada mientras el usuario pulsa un botón en cada mando físico, verificando empíricamente que recibe eventos únicamente de los mandos virtuales y `0` eventos de rutas físicas. | Demuestra **recepción efectiva real** (no solo enumeración nominal) y respeta fail-closed al 100 %. | Requiere interacción humana breve si se ejecuta en cada sesión. No reemplaza la detección de handles ya abiertos por juegos iniciados previamente. | **Viable como base técnica** |
| **B. Certificación `WM_INPUT` ligada a topología + detección previa de procesos del juego** | Combina la Opción A (realizada una vez por combinación exacta de `PersistentKey` + versión de `HidHide`/`ViGEmBus`/`GameInput`/build de Windows) con verificación automática sin UI en cada clic (capas `XInput`/`DirectInput8`/`WinMM`/`GameInput`/`HID` + chequeo de solo lectura de handles abiertos o proceso del juego activo antes de activar HidHide). Si cambia el driver, el puerto USB, la build o falla cualquier capa, invalida la certificación y exige re-certificación. | Permite **1 clic real** en partidos posteriores manteniendo trazabilidad criptográfica/estructural de la prueba `WM_INPUT` previa. Permite avisar al usuario si eFootball ya está abierto antes de aislar. | Exige invalidación estricta ante cualquier cambio de hardware/driver y no debe confundirse con una garantía absoluta si otro proceso elevado interfiere. | **Recomendada para diseño P1** |
| **C. Bus virtual alternativo (`VIIPER` / `usbip-win2`)** | Sustituir ViGEmBus por emulación USB/IP a nivel de bus. | Potencial independencia de ViGEmBus (mantenimiento heredado). | No elimina la necesidad de ocultar mandos físicos (o requiere filtros adicionales). Además, el estado de los Gates A–E no permite seleccionar definitivamente ViGEmBus ni VIIPER todavía. | **Diferir (evaluar en Gates)** |
| **D. Relajar `INCONCLUSIVE` a `PASS`** | Tratar `GAME_MODE_RAWINPUT_ENUM_VISIBLE` como `PASS` automáticamente sin prueba `WM_INPUT`. | Elimina el banner ámbar de inmediato. | **Rechazada.** Viola las reglas del proyecto y oculta posibles fugas reales de `WM_INPUT`. | **Rechazada** |

## Requisitos de UX propuestos para P1

1. **Activación de 1 clic** utilizando la configuración persistida de mandos, perfiles (`Data Frog S80 - eFootball`) y preferencias de captura (`GameInput v4`).
2. **Identificación independiente** de dos Data Frog S80 por `PersistentKey` (`loc:PCIROOT(...)`), nunca por `VID:PID` ni índice XInput.
3. **Detección preventiva de orden de arranque:** advertir explícitamente si un juego conocido o proceso objetivo está en ejecución antes de activar el aislamiento (sin inyección ni cierre forzado del juego).
4. **Recuperación segura y automática** de registros huérfanos **solo** cuando el registro pertenece inequívocamente a una sesión previa de PADFORGE sin cambios externos ni salidas virtuales residuales.
5. **Preservación de criterios de seguridad:** la certificación `WM_INPUT` propuesta (Opción B) nunca oculta un `FAIL`, `NotFound`, `AccessDenied` faltante o cambio de topología.

## Decisión

**Pendiente de aprobación del propietario antes de implementar en P1.**

No se implementa el asistente `WM_INPUT` ni la certificación automática dentro de P0.1. Se recomienda aprobar la **Opción B** (con base en Opción A) como diseño para P1 una vez validado P0.1 mediante auditoría independiente y pruebas manuales de 30 minutos.
