# Informe de empaquetado e instalación final — PADFORGE v1.0.0-beta.2

**Fecha:** 27 de diciembre de 2026  
**Commit base:** `963e3d5` (`HOTFIX — Activación del Modo Juego, aislamiento y recuperación del motor`)  
**Versión:** `1.0.0-beta.2` (`FileVersion`: `1.0.0.0`, `ProductVersion`: `1.0.0-beta.2+963e3d5c520715d174a8a3bc881087803aadcf2a`)  
**Firma digital:** `NotSigned` (sin certificado Authenticode)

---

## 1. Resumen ejecutivo por fase

| Fase | Descripción | Resultado | Notas |
| --- | --- | --- | --- |
| **Fase 1** | Auditoría (solo lectura) de git, procesos, servicios, HidHide, instalación previa y `%LOCALAPPDATA%\PADFORGE-IO\` | **PASS** | Sin instalación previa en `C:\Program Files\PADFORGE`. Inno Setup `6.7.3` presente. Detectado **bloqueo activo de seguridad** (ver Sección 4). |
| **Fase 2** | Compilación `Release` (`PadForge.slnx` + `PadForge.IsolationProbe`), pruebas y escaneo de comentarios | **PASS** | `0` errores, `0` advertencias, **`178/178` pruebas aprobadas** (`171` unitarias + `7` integración), **`ZERO COMMENTS FOUND`**. |
| **Fase 3** | Publicación `self-contained win-x64`, paquete portable, instalador `PADFORGE-Setup-1.0.0-beta.2-x64.exe`, `SHA256SUMS.txt` y `release-manifest.json` | **PASS** | Todos los hashes SHA-256 verificados independientemente (`True`). Escaneo de privacidad limpio (`NO_PRIVATE_PATHS_OR_IDS`). |
| **Fase 4** | Instalación en `C:\Program Files\PADFORGE` | **BLOQUEADO** (por seguridad) | Detenida deliberadamente según restricción: existen **`isolation-recovery.json` pendiente** y **`HidHide` en `--cloak-on`**. No se alteraron mecanismos de seguridad ni terceros. |
| **Fase 5** | Validación de la aplicación instalada y eFootball | **PENDIENTE** | Requiere intervención previa del propietario para resolver el estado de HidHide, instalar `beta.2` y ejecutar las comprobaciones manuales. |

---

## 2. Artefactos verificados (`%TEMP%\padforge-release-1.0.0-beta.2\artifacts\`)

| Artefacto | Tamaño | SHA-256 | Firma |
| --- | ---: | --- | --- |
| `PADFORGE-Setup-1.0.0-beta.2-x64.exe` | `93,257,930` B (`88.94 MB`) | `b51750ae4852df39ddc8cdbcc9778e283b6b09c2ba23991498cea2a2116a388d` | `NotSigned` |
| `PADFORGE-Portable-1.0.0-beta.2-x64.zip` | `123,984,813` B (`118.24 MB`) | `ade4be56a0d0db5ac9241f9b0e52bab17c67a9786f678a3616a710da6185a636` | `NotSigned` |
| `publish/win-x64/PadForge.Desktop.exe` | `171,008` B | `97ba4161bb7076e1960763ac7f1e9c1b4952533ffe87a82dcedbf95e9c963030` | `NotSigned` |
| `publish/win-x64/tools/PadForge.IsolationProbe/PadForge.IsolationProbe.exe` | `162,816` B | `c363ec83ead51d35d2dfe336f1589d6983d45fe67402f42e13cabc86a50317f4` | `NotSigned` |
| `SHA256SUMS.txt` | `454` B | Verificado (`True` en 4/4 líneas) | — |
| `release-manifest.json` | `2,108` B | — | — |

Perfiles incluidos en `seed-profiles\`: `data-frog-s80-efootball.json`, `efootball-personalizado.json`, `playstation-clasico.json`, `predeterminado.json`, `xbox-estandar.json`. **Excluidos:** `simulated-default.json`, `device-preferences.json`, logs y registros de recuperación.

---

## 3. Documentación actualizada a `1.0.0-beta.2`

- [BUILD_AND_RELEASE.md](file:///c:/Users/YAMI/projects/padforge-io/docs/BUILD_AND_RELEASE.md)
- [INSTALLATION.md](file:///c:/Users/YAMI/projects/padforge-io/docs/INSTALLATION.md)
- `installer/PadForge.iss` (ya referenciaba `1.0.0-beta.2` y `THIRD-PARTY-NOTICES.txt` en texto plano sin Markdown crudo).

---

## 4. Motivo exacto del bloqueo en Fase 4 (solo lectura)

Antes de ejecutar el instalador se verificaron las siguientes condiciones activas:

1. **Registro de recuperación pendiente:** `C:\Users\YAMI\AppData\Local\PADFORGE-IO\isolation-recovery.json` (`1,116` B, `25/12/2026 15:36:43`).
   - `sessionId`: `193631fdfccf45d2a4c78cf43c7d51ee` (`processId: 47328`).
   - `originalState.isCloakingEnabled`: `false` (`changedCloakState: true`).
   - `addedHiddenDevices`:
     - `HID\VID_045E&PID_028E&IG_00\7&350bb584&0&0000`
     - `USB\VID_045E&PID_028E\000000000001`
     - `HID\VID_045E&PID_028E&IG_01\7&6622913&0&0000`
     - `USB\VID_045E&PID_028E\5&230B0289&0&2`
2. **Estado vivo de HidHide:** `--cloak-on`, `--inv-off`, con los mismos 4 dispositivos ocultos.
3. **Aplicación de terceros detectada en `--app-list`:** `C:\Users\YAMI\Downloads\ds4windows-3-3-3\DS4Windows\DS4Windows.exe` (además de `HidHideCLI.exe`, `HidHideClient.exe` y el `PadForge.Desktop.exe` de desarrollo). **No fue modificada ni eliminada.**
4. **Instalación previa en `C:\Program Files\PADFORGE`:** no existe.
5. **Servicios:** `GameInputRedistService` (`Running`), `HidHide` (`Running`), `ViGEmBus` (`Running`), `GameInputSvc` (`Stopped`).

Por las protecciones fail-closed de `PadForge.iss` (`CheckIsolationSafetyBlock`) y las restricciones de seguridad de esta tarea, **la instalación no se ejecutó**.

### Pasos recomendados para el propietario antes de instalar

1. Abre la versión de desarrollo (`C:\Users\YAMI\projects\padforge-io\src\PadForge.Desktop\bin\Release\net10.0-windows\PadForge.Desktop.exe`) → **Diagnóstico** → **`Recuperar sesión interrumpida`**.
   - Esto restaurará únicamente las mutaciones propias (`changedCloakState: true` → `--cloak-off` y `--dev-unhide` de las 4 instancias), **preservando `DS4Windows.exe`**, y verificará antes de eliminar `isolation-recovery.json`.
2. Cierra PADFORGE normalmente.
3. Confirma que HidHide está en `--cloak-off` y que no existe `isolation-recovery.json`.
4. Ejecuta:
   `C:\Users\YAMI\AppData\Local\Temp\padforge-release-1.0.0-beta.2\artifacts\PADFORGE-Setup-1.0.0-beta.2-x64.exe`
   (marca la casilla *Crear acceso directo en el escritorio*).
   *Si Windows SmartScreen muestra aviso, recuerda que `1.0.0-beta.2` no tiene firma Authenticode; no desactives Defender ni SmartScreen.*

---

## 5. Matriz de validación pendiente de la app instalada (Fase 5)

| # | Criterio | Estado |
| --- | --- | --- |
| 1 | Inicio mediante acceso directo (menú Inicio y escritorio) | Pendiente |
| 2 | Ausencia de consola visible | Pendiente |
| 3 | Inicio en modo seguro | Pendiente |
| 4 | Detección de ambos Data Frog S80 | Pendiente |
| 5 | Conservación de perfiles y preferencias en `%LOCALAPPDATA%\PADFORGE-IO\` | Pendiente |
| 6 | Resolución de `IsolationProbe` desde `C:\Program Files\PADFORGE\tools\PadForge.IsolationProbe\` | Pendiente |
| 7 | Autorización de `C:\Program Files\PADFORGE\PadForge.Desktop.exe` en HidHide | Pendiente |
| 8 | Diagnóstico supervisado funcional (sin convertir `INCONCLUSIVE` en `PASS`) | Pendiente |
| 9 | Detención segura y restauración de HidHide | Pendiente |
| 10 | Cierre y reapertura de la aplicación instalada | Pendiente |
| 11 | Ausencia de procesos/dispositivos virtuales residuales y prueba real de eFootball | Pendiente |

---

## 6. Restricciones verificadas

- Sin cambios de código fuente, motor de remapeo ni interfaz.
- Sin instalación ni desinstalación de drivers.
- Sin cambios manuales al registro de Windows, HidHide, DS4Windows, Defender ni SmartScreen.
- Sin `git push`.
- Sin pruebas manuales declaradas como `PASS`.
