# Guía de HidHide — PADFORGE

## 1. Fuentes oficiales verificadas (`2026-12-22`)

- Documentación oficial: https://docs.nefarius.at/projects/HidHide/
- Uso de CLI: https://docs.nefarius.at/projects/HidHide/CLI-Usage/
- Repositorio y licencia (`MIT`): https://github.com/nefarius/HidHide (última release pública consultada: `v1.5.230.0`)

## 2. Estado detectado en este equipo (solo lectura)

| Elemento | Valor observado |
| --- | --- |
| `HidHideCLI.exe` | Presente en `C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe` — **`1.5.230.0`** |
| Firma de `HidHideCLI.exe` | **`Valid`** (`Nefarius Software Solutions e.U.`) |
| `HidHide.sys` | Presente en `C:\Windows\System32\drivers\HidHide.sys` — **`1.4.181.0`** |
| Firma de `HidHide.sys` | **`Valid`** (`Microsoft Windows Hardware Compatibility Publisher`) |
| Servicio `HidHide` | `Running` (`StartType = Manual`) |
| Nodo PnP | `OK` — `Nefarius HidHide Device` (`ROOT\SYSTEM\0005`) |
| `--cloak-state` | `--cloak-off` |
| `--inv-state` | `--inv-off` |
| `--app-list` | `--app-reg "C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe"` |
| `--dev-list` | *(vacío — 0 dispositivos ocultos)* |

> **Nota:** en un entorno nuevo sin HidHide instalado, descárgalo manualmente desde las releases oficiales de GitHub (`https://github.com/nefarius/HidHide/releases`), verifica su firma digital, reinicia si el instalador lo solicita y comprueba los comandos de abajo. **PADFORGE nunca instala HidHide automáticamente.**

## 3. Comandos CLI empleados por PADFORGE

PADFORGE invoca `HidHideCLI.exe` únicamente con `ProcessStartInfo.ArgumentList` (sin shell y cerrando `stdin` inmediatamente):

- Lectura: `--cloak-state`, `--inv-state`, `--app-list`, `--dev-list`, `--dev-gaming`
- Escritura (solo tras activación explícita de Modo Juego y guardado previo de `isolation-recovery.json`):
  - `--app-reg "<ruta\PadForge.Desktop.exe>"` / `--app-unreg "<ruta\PadForge.Desktop.exe>"`
  - `--dev-hide "<InstancePathExacto>"` / `--dev-unhide "<InstancePathExacto>"`
  - `--cloak-on` / `--cloak-off`

## 4. Verificación externa independiente

Ejecuta la sonda externa (**no** autorizada en HidHide):

```powershell
tools\PadForge.IsolationProbe\bin\Release\net10.0-windows\PadForge.IsolationProbe.exe
```

Escenarios esperados:
- **BASE / RESTAURADO:** `XINPUT=2/4`, `HID_PHYSICAL=2/2 ACCESSIBLE`, `HID_VIRTUAL=0/0`.
- **EXPERIMENTAL:** `XINPUT=4/4`, `HID_PHYSICAL=2/2 ACCESSIBLE`, `HID_VIRTUAL=2/2 ACCESSIBLE`.
- **MODO JUEGO:** `XINPUT=2/4` (solo virtuales), `HID_PHYSICAL=0/2 ACCESSIBLE`, `HID_VIRTUAL=2/2 ACCESSIBLE`, mientras PADFORGE sigue capturando ambos físicos.
