# ADR-007 — Aislamiento selectivo de dispositivos con HidHide y Modo Juego

- **Estado:** Aceptado (Sprint 4.1 — sin activación automática)
- **Fecha:** 2026-12-22

## Contexto

Con dos mandos físicos USB (`VID_045E&PID_028E`) y dos Xbox 360 virtuales creados por `ViGEmBus`, las aplicaciones externas y juegos ven hasta cuatro entradas simultáneas (`XInput 4/4` y `joy.cpl`), provocando entradas duplicadas.

## Decisión

1. **Fuente única de verdad operacional:** introducir `OperationalMode` y `OperationalStatusInfo` (`Stopped`, `Preview`, `Starting`, `RoutingExperimental`, `IsolationPending`, `GameModeActive`, `Stopping`, `EmergencyStopped`, `RecoveryRequired`, `Faulted`) sincronizados en barra lateral, cabecera, `Inicio`, `Mis mandos`, `Diagnóstico` y bandeja del sistema.
2. **Aislamiento transaccional vía CLI oficial:** implementar `HidHideInstallationDetector` y `HidHideCliAdapter` en `PadForge.Infrastructure`, invocando `HidHideCLI.exe` exclusivamente mediante `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`, `stdin` cerrado de inmediato para evitar bloqueos, timeout `5 s`, captura de stdout/stderr y validación de exit code). Ninguna escritura directa al registro de Windows.
3. **Identificación selectiva estricta:** resolver instancias físicas exactas mediante `present == true && gamingDevice == true` en `--dev-gaming` cruzadas con `DeviceIdentity` (`InstanceId` / cadena PnP). Prohibido usar solo `VID:PID`, ocultar teclados/ratones/hubs, nodos ausentes, dispositivos ambiguos o virtuales propios.
4. **Reversibilidad y recuperación ante cierres abruptos:** persistir atómicamente `isolation-recovery.json` (`JsonIsolationRecoveryStore`) **antes** de aplicar cualquier cambio en HidHide. Al detener o recuperar, revertir únicamente los elementos añadidos por PADFORGE y preservar cualquier cambio externo realizado por otras aplicaciones.
5. **Atajo global sin hooks:** usar `RegisterHotKey`/`WM_HOTKEY` con `Ctrl+Alt+Shift+F10` por defecto (evitando `F12`, reservado por Windows para depuración), conservando `Ctrl+Shift+F12` dentro de la ventana y el botón físico **`PARADA DE EMERGENCIA`**.
6. **Verificación externa:** crear `tools/PadForge.IsolationProbe/` como proceso independiente no autorizado en HidHide para validar visibilidad efectiva (`XInput`, apertura de handles HID y `GameInput`).

## Consecuencias

- `GameModeActive` solo se alcanza cuando HidHide confirma el estado esperado (`--cloak-on`, `--inv-off`, ejecutable autorizado y dispositivos exactos ocultos).
- Si HidHide no está disponible o falla la verificación, PADFORGE permanece honestamente en `Preview`, `RoutingExperimental` o `RecoveryRequired`.
- La prueba en vivo de ocultar dispositivos reales y la compatibilidad con eFootball requieren activación explícita del propietario.
