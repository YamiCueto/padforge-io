# Guía de instalación — PADFORGE v1.0.0-beta.1

## Requisitos del sistema

- **Sistema operativo:** Windows 11 x64 *(probado en build 26300; Windows 10 x64 22H2+ pendiente de validación manual)*.
- **Mandos:** mandos XInput compatibles conectados por USB (p. ej. DATA FROG S80).

## Requisitos externos (no incluidos en el instalador)

PADFORGE **no instala ni desinstala controladores del sistema**. Antes de usar enrutamiento real:

| Componente | Obligatoriedad | Fuente oficial |
| --- | --- | --- |
| **ViGEmBus** | Obligatorio para salida Xbox 360 virtual | https://github.com/nefarius/ViGEmBus/releases |
| **Microsoft GameInput Redist** | Recomendado / necesario para captura GameInput v4 (LT/RT independientes) | https://learn.microsoft.com/en-us/gaming/gdk/ |
| **HidHide** | Opcional (evita entradas duplicadas ocultando el mando físico a otros procesos) | https://github.com/nefarius/HidHide/releases |

## Advertencia de firma digital (SmartScreen)

La versión `1.0.0-beta.1` **no está firmada con certificado Authenticode**. Windows SmartScreen puede mostrar *"Windows protegió su PC"*. Comprueba siempre el hash `SHA-256` en `SHA256SUMS.txt` antes de ejecutar el instalador. **No** desactives SmartScreen ni Windows Defender.

## Rutas utilizadas

- **Binarios instalados:** `C:\Program Files\PADFORGE\` (solo lectura).
- **Sonda externa de aislamiento:** `C:\Program Files\PADFORGE\tools\PadForge.IsolationProbe\PadForge.IsolationProbe.exe`.
- **Perfiles editables del usuario:** `%LOCALAPPDATA%\PADFORGE-IO\profiles\` *(en el primer inicio se copian perfiles de fábrica sin sobrescribir cambios personales)*.
- **Registros JSONL:** `%LOCALAPPDATA%\PADFORGE-IO\logs\`.
- **Registro de recuperación de aislamiento:** `%LOCALAPPDATA%\PADFORGE-IO\isolation-recovery.json`.

PADFORGE se ejecuta como **usuario estándar (`asInvoker`)**, nunca con elevación permanente.

## Actualización y desinstalación

- Cierra PADFORGE normalmente antes de actualizar o desinstalar (no termines el proceso a la fuerza).
- Al actualizar, tus perfiles, preferencias y registros en `%LOCALAPPDATA%\PADFORGE-IO\` se conservan intactos.
- La desinstalación se bloquea automáticamente si existe `isolation-recovery.json` o si HidHide está en `--cloak-on` a nivel de equipo.
- Desinstalar PADFORGE **no** elimina `ViGEmBus`, `HidHide` ni configuraciones de terceros.
