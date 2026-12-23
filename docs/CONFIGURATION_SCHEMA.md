# Esquema JSON de configuración portable — PADFORGE (`schemaVersion: 1`)

El archivo de copia de seguridad y restauración de PADFORGE transporta preferencias, perfiles y asignaciones **sin** exponer estado operacional ni secretos.

## Estructura raíz

```json
{
  "schemaVersion": 1,
  "exportedUtc": "2026-12-23T17:30:00Z",
  "appVersion": "1.0.0.0",
  "profiles": [
    {
      "profileId": "data-frog-s80-efootball",
      "name": "Data Frog S80 - eFootball",
      "targetDeviceKey": "",
      "buttonRules": [
        { "source": "X", "target": "Y" },
        { "source": "Y", "target": "X" },
        { "source": "A", "target": "B" },
        { "source": "B", "target": "A" }
      ],
      "triggerRules": []
    }
  ],
  "deviceAssignments": [
    {
      "aliasName": "Mando 1",
      "visualLayout": "SwitchPro",
      "assignedProfileId": "data-frog-s80-efootball",
      "optionalPhysicalKey": null
    }
  ],
  "preferences": {
    "defaultLayout": "Xbox360",
    "uiRefreshIntervalMs": 33,
    "minimizeToTray": false,
    "emergencyHotkey": "Ctrl+Shift+F12",
    "globalEmergencyHotkey": "Ctrl+Alt+Shift+F10",
    "preferredCaptureMode": "Simulated"
  }
}
```

## Validaciones aplicadas al importar

- Tamaño máximo: `2 MB` para copias completas (`256 KB` para perfiles individuales).
- `schemaVersion` obligatorio y exacto (`1`); versiones futuras no soportadas se rechazan explícitamente.
- Cada perfil se valida con `ProfileImportService.ValidateJson` (enumeraciones válidas, sin reglas `None`, sin duplicados por entrada, sin caracteres de traversal en `profileId`).
- Si `optionalPhysicalKey` contiene rutas absolutas (`C:\...`, `\\...`, `/Users/...`), se descarta automáticamente (`SkippedPrivatePathCount`).
- `uiRefreshIntervalMs` se acota al rango `[16, 100]`.
- Se crea respaldo `.bak` de cada perfil antes de reemplazarlo y se revierte ante error de escritura.
- **Excluidos expresamente:** estado activo de HidHide, `isolation-recovery.json`, dispositivos virtuales activos, sesiones de enrutamiento, logs históricos, rutas absolutas de usuario y credenciales/secretos.
- Importar nunca activa Modo Juego, nunca modifica HidHide y nunca crea mandos virtuales.
