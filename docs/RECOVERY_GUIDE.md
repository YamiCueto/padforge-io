# Guía de Recuperación Manual de HidHide — PADFORGE

Esta guía permite restaurar tus mandos físicos **de forma totalmente independiente de PADFORGE** si la aplicación se cerró abruptamente o Windows perdió electricidad durante una sesión de Modo Juego.

## 1. Recuperación automática dentro de PADFORGE

Al reiniciar **PADFORGE**, si existe un archivo pendiente en:

```text
%LOCALAPPDATA%\PADFORGE-IO\isolation-recovery.json
```

la sección **Diagnóstico → Aislamiento HidHide y atajo global** mostrará el aviso de sesión interrumpida y el botón **Recuperar sesión interrumpida**. Al pulsarlo se revertirán únicamente los cambios propios registrados antes de la sesión.

## 2. Recuperación manual mediante `HidHideCLI.exe` (sin PADFORGE)

Abre una terminal PowerShell como administrador y ejecuta:

```powershell
$cli = 'C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe'

# 1. Desactivar inmediatamente el ocultamiento global
& $cli --cloak-off

# 2. Inspeccionar dispositivos ocultos y apps registradas
& $cli --dev-list
& $cli --app-list

# 3. Revisar qué cambios hizo PADFORGE (si existe el registro local)
Get-Content "$env:LOCALAPPDATA\PADFORGE-IO\isolation-recovery.json"
```

Para quitar una instancia específica añadida por PADFORGE (sustituye `<INSTANCE_ID>` por la ruta exacta mostrada en `addedHiddenDevices`):

```powershell
& $cli --dev-unhide "<INSTANCE_ID>"
& $cli --app-unreg "<RUTA_DE_PADFORGE_DESKTOP_EXE>"
```

Si `originalState.isCloakingEnabled` era `false`, deja `--cloak-off`. Si usabas otras aplicaciones (por ejemplo, DS4Windows), **no** elimines sus rutas ni sus dispositivos.

## 3. Verificación posterior

Ejecuta la sonda externa o abre `joy.cpl`:

```powershell
tools\PadForge.IsolationProbe\bin\Release\net10.0-windows\PadForge.IsolationProbe.exe
```

Debes ver nuevamente `SCENARIO=BASE_OR_RESTORED`, `XINPUT=2/4` y `HID_PHYSICAL=2/2 ACCESSIBLE`.
