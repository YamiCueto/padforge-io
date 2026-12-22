# ADR-003: Adaptador experimental de salida virtual Xbox 360 (`ViGEmVirtualGamepadSink`)

- **Estado:** Experimental (NO selección definitiva de backend)
- **Fecha:** `2026-12-22`
- **Relacionado con:** [`ADR-001`](ADR-001-ARCHITECTURE.md), [`ADR-002`](ADR-002-INPUT-CAPTURE.md), [`GATE_B_VIRTUAL_EMULATION.md`](../reviews/GATE_B_VIRTUAL_EMULATION.md), [`SPRINT_02_REPORT.md`](../SPRINT_02_REPORT.md)

## Contexto

En Sprint 2 se requiere validar experimentalmente la creación, emisión controlada, exclusión en captura física, neutralización y eliminación de hasta **dos mandos Xbox 360 virtuales**, manteniendo:

- `PadForge.Domain` y `PadForge.Application` completamente desacoplados de cualquier driver o SDK de emulación.
- `SimulatedVirtualGamepadSink` disponible como alternativa por defecto.
- Ninguna instalación/desinstalación de drivers, cambios de registro ni modificaciones a reWASD.
- Sin vincular todavía entradas físicas a salidas virtuales reales hasta confirmar la exclusión *fail-closed* de los nodos virtuales.

## Auditoría previa del host (`2026-12-22`, solo lectura)

- Driver instalado: `C:\Windows\System32\drivers\ViGEmBus.sys` **`1.21.442.0`** (`Running / System`), firma Authenticode **`Valid`** (`Microsoft Windows Hardware Compatibility Publisher`, `NotAfter: 2023-01-06`, con marca de tiempo válida).
- Dispositivo PnP: `ROOT\SYSTEM\0002` (`OK`), interfaz `\\?\ROOT#SYSTEM#0002#{96e42b22-f5e9-42f8-b043-ed0f932f014f}`.
- **Auditoría del updater heredado:** no se encontraron carpetas `Nefarius Software Solutions` (`Program Files`, `Program Files (x86)`, `ProgramData`, `AppData`), servicios updater de ViGEm/Nefarius, tareas programadas ni entradas de registro de desinstalación/ejecución automática de ViGEm/Nefarius. No se observó riesgo activo de actualización insegura en este host (sin modificar nada).
- **Cliente oficial .NET:** `Nefarius.ViGEm.Client` **`1.21.256`** (NuGet, autor `Benjamin Höglinger-Stelzer`, publicado `2023-02-05`, licencia **`MIT`**, `.NETStandard2.0`, **0 dependencias transitivas**, alineado con serie `1.21.x`).

## Decisión

1. Referenciar `Nefarius.ViGEm.Client` `1.21.256` **únicamente** en `PadForge.Infrastructure.csproj`.
2. Implementar `ViGEmVirtualGamepadSink : IVirtualGamepadSink, IDisposable` y `ViGEmReportMapper` dentro de `PadForge.Infrastructure/Windows/`, registrando eventos de ciclo de vida (`Created`, `Updated`, `Neutralized`, `Removed`, `Disposed`, `Error`).
3. Mantener `AutoSubmitReport = false`, neutralizar **antes** de desconectar (`SafeDisconnect`), y exponer los controles en WPF exclusivamente como laboratorio experimental aislado (**sin vinculación** a la entrada física y **sin inicio automático**).
4. **No** seleccionar ViGEmBus como backend definitivo debido a su estado EOL (`2023-11-02`, versión local `1.21.442.0` anterior a `v1.22.0`).

## Alternativas abiertas (para evaluación posterior)

- **VIIPER + `usbip-win2`:** sigue pendiente de resolver la coexistencia local de `usbip2_ude` (`12.1.30.403`) y `usbipne_ude` (`16.16.1.137`) en `USBHUB3`, la incompatibilidad CLI observada en DS4Windows Nexus y la revisión legal `GPL-3.0` del servidor VIIPER.
- **No cambiar controladores** ni desinstalar ViGEmBus en este sprint.

## Consecuencias

- **Positivas:** emulación real de 1 y 2 mandos Xbox 360 verificada en XInput, PnP y GameInput v4; exclusión *fail-closed* comprobada experimentalmente; cero dispositivos residuales tras limpieza.
- **Negativas / riesgos abiertos:** dependencia EOL en laboratorio experimental; falta de HidHide en el host impide aún enrutar entrada física → salida virtual sin entradas duplicadas en juegos; latencia E2E y estabilidad de 30 min siguen pendientes.
