# Informe de Sprint 4.1 — Device Isolation & Game Mode

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fecha** | `2026-12-22` |
| **Compilación Release** | `PadForge.slnx` y `PadForge.IsolationProbe`: **`0` errores, `0` advertencias** |
| **Pruebas automatizadas** | **`105/105` aprobadas** (`98` unitarias + `7` integración) |
| **Estado real de HidHide en host** | **Instalado y operativo** (`CLI 1.5.230.0`, `HidHide.sys 1.4.181.0`, ambas firmas `Valid`, servicio `Running`, `--cloak-off`, `--inv-off`, `0` ocultos) |
| **Veredicto implementación y pruebas** | **`PASS`** |
| **Veredicto Modo Juego real / eFootball** | **`INCONCLUSIVE`** (sin activar ocultamiento real sin aprobación explícita del propietario; falta prueba interactiva con eFootball) |

## 1. Cambios implementados

### Correcciones obligatorias (Fase 1)
- **Fuente única de verdad operacional:** `OperationalMode` y `OperationalStatusInfo` (`Stopped`, `Preview`, `Starting`, `RoutingExperimental`, `IsolationPending`, `GameModeActive`, `Stopping`, `EmergencyStopped`, `RecoveryRequired`, `Faulted`) sincronizados en barra lateral, `Inicio`, `Mis mandos`, `Diagnóstico` y bandeja del sistema. Corrige la inconsistencia detectada por el propietario en Sprint 4.0.
- **Pluralización natural:** `SpanishText` movido a `PadForge.Application.Services` e incorporado para rutas, dispositivos, slots libres y mandos virtuales. Cero expresiones `(s)`/`(es)` restantes en `src/PadForge.Desktop`.
- **Atajo global de emergencia:** `GlobalHotkeyService` basado en `RegisterHotKey` / `WM_HOTKEY` (sin hooks de teclado), configurado por defecto en **`Ctrl+Alt+Shift+F10`** (evitando `F12` reservado por Microsoft). Conserva `Ctrl+Shift+F12` dentro de la app, detecta conflictos Win32 (`1409`) y se libera al cerrar.

### Integración HidHide y verificación (Fase 2)
- `HidHideInstallationDetector` y `HidHideCliAdapter` en `PadForge.Infrastructure` (`ProcessStartInfo.ArgumentList`, sin shell, cierre inmediato de `stdin` para evitar el bloqueo detectado en pruebas reales, timeout `5 s`, captura de stdout/stderr y validación de exit code).
- `JsonIsolationRecoveryStore` (escritura atómica con archivo temporal + `File.Move`) y `IsolationRecoveryService` para recuperar sesiones interrumpidas preservando cambios externos.
- `DeviceIsolationService` (`IDeviceIsolation`): identifica instancias físicas exactas mediante `present && gamingDevice` en `--dev-gaming`, bloquea virtuales propios, teclados, ratones, concentradores, nodos ambiguos y modo inverso (`--inv-on`).
- Herramienta externa independiente: **`tools/PadForge.IsolationProbe/`** (`XInput`, apertura efectiva de handles HID y `GameInput`).

### Experiencia de usuario (Fase 3)
- Tarjeta **`MODO JUEGO`** en `HomeView` y botón **`ACTIVAR MODO JUEGO` / `Desactivar modo juego`** en `ControllersView`, con resumen previo de rutas, selector de aislamiento HidHide y estado verde solo tras verificación real.
- Bloque de estado **HidHide**, botón de recuperación y registro de atajo global dentro de `DiagnosticsView`.
- Opción **Minimizar a la bandeja del sistema** (`TrayIconService` en `SettingsView`), sin inicio automático con Windows y con restauración al salir.

## 2. Evidencia experimental en vivo (solo lectura)

- **`HidHideCLI.exe`:** se descubrió que sin cerrar `stdin` la CLI podía quedarse esperando tras imprimir su salida; `HidHideCliAdapter` cierra `stdin` inmediatamente y aplica timeout.
- **`PadForge.IsolationProbe.exe` (escenario BASE real):**
  - `SCENARIO=BASE_OR_RESTORED`
  - `XINPUT=2/4 SLOTS=[0,1]`
  - `HID_PHYSICAL=2/2 ACCESSIBLE`
  - `HID_VIRTUAL=0/0 ACCESSIBLE`
  - `GAMEINPUT_AVAILABLE=True CONNECTED=2`
- **No se ejecutaron cambios reales sobre HidHide** (`--cloak-off`, `--inv-off`, `0` dispositivos ocultos conservados).

## 3. Matriz de criterios (`PASS` / `FAIL` / `INCONCLUSIVE`)

| Criterio | Veredicto | Evidencia |
| --- | :---: | --- |
| Estado operacional único sincronizado | `PASS` | `OperationalMode` + `OperationalStatusInfo` en todas las vistas |
| Pluralización natural sin `(s)` | `PASS` | `SpanishText` + verificación sin coincidencias en `src/PadForge.Desktop` |
| Atajo global `RegisterHotKey` (`Ctrl+Alt+Shift+F10`) | `PASS` | Implementado con detección de conflictos y limpieza; sin hooks |
| Detección real de HidHide (solo lectura) | `PASS` | `CLI 1.5.230.0`, `Driver 1.4.181.0`, firmas `Valid`, `Running` |
| Aislamiento selectivo, rollback y recuperación (tests) | `PASS` | `7` nuevas pruebas en `DeviceIsolationAndStateTests.cs` (`105/105`) |
| `PadForge.IsolationProbe` compilado y probado en BASE | `PASS` | `BASE_OR_RESTORED`, `XINPUT=2/4`, `HID_PHYSICAL=2/2` |
| Aislamiento real activo con `GameInput` recibiendo eventos | `INCONCLUSIVE` | Pendiente activación explícita por el propietario |
| Compatibilidad real con eFootball (Xbox para Windows) | `INCONCLUSIVE` | No ejecutado por restricción del sprint |

## 4. Prueba interactiva pendiente para el propietario

1. Abrir **PADFORGE** y comprobar que **HidHide** aparece disponible en **Diagnóstico** (`CLI 1.5.230.0`, `Running`, `Sin sesiones de aislamiento interrumpidas`).
2. Configurar `Rutas = 2` (`Mando 1 → eFootball personalizado`, `Mando 2 → Predeterminado`) y pulsar **ACTIVAR MODO JUEGO** (con la casilla de HidHide marcada).
3. Sin cerrar PADFORGE, ejecutar en otra consola:
   `tools\PadForge.IsolationProbe\bin\Release\net10.0-windows\PadForge.IsolationProbe.exe`
   Confirmar `SCENARIO=GAME_MODE`, `HID_PHYSICAL=0/2 ACCESSIBLE`, `HID_VIRTUAL=2/2 ACCESSIBLE` y `XINPUT=2/4`.
4. Verificar en PADFORGE que `GameInput v4` sigue recibiendo eventos físicos (`n_cb` incrementa) y que `Mando 1` invierte `X ↔ Y` mientras `Mando 2` queda `1:1`.
5. Probar **`Ctrl+Alt+Shift+F10`** con otra ventana en primer plano y verificar que PADFORGE restaura `BASE_OR_RESTORED` (`XINPUT=2/4`, `HID_PHYSICAL=2/2`).
