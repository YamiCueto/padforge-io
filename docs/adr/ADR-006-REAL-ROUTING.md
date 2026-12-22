# ADR-006 — Enrutamiento real experimental físico → virtual

- **Estado:** Experimental (Sprint 4.0 — desactivado al iniciar)
- **Fecha:** 2026-12-22

## Contexto

Con el motor desacoplado (Sprint 3.2), `GameInput v4` validado (Sprint 1.1) y `ViGEmBus` validado experimentalmente (Sprint 2), se requiere habilitar de forma controlada el flujo completo:

`GameInput v4 → Identidad PnP → Exclusión de virtuales → Motor determinista → Perfil independiente → ViGEmVirtualGamepadSink → Xbox 360 virtual`.

## Decisión

1. Gestionar el enrutamiento real mediante `CaptureSessionService` dentro de `PadForge.Desktop/Services`, **sin activar nunca automáticamente al iniciar**.
2. Garantizar un único consumidor activo de la cola de eventos de `GameInputV4PhysicalCaptureSource`: al iniciar el enrutamiento real se detiene el motor de vista previa y se reanuda al detener/emergencia.
3. Antes de crear cualquier mando virtual, validar:
   - Origen estrictamente `DeviceOrigin.Physical` y elegibilidad PnP.
   - Sin mandos duplicados entre rutas y máximo 2 rutas simultáneas.
   - Disponibilidad de slots XInput suficientes (`freeSlots >= routes.Count`).
   - Registro explícito de cada dispositivo virtual creado en la lista de exclusión propia (`RegisterOwnedVirtualDevice`) además de la clasificación `VirtualKnown`.
4. Exponer controles explícitos dentro de `Diagnóstico` (`ENRUTAMIENTO REAL EXPERIMENTAL`), botón `PARADA DE EMERGENCIA`, atajo configurable (`Ctrl+Shift+F12` por defecto) y advertencia visible por ausencia de `HidHide`.
5. Mantener `Nefarius.ViGEm.Client` confinado exclusivamente a `PadForge.Infrastructure` y **no** seleccionar definitivamente `ViGEmBus` ni `VIIPER`.

## Consecuencias

- En laboratorio real con 2 mandos USB conectados se verificó creación/exclusión sin bucles (`4/4` slots XInput, ambos virtuales como `IgnoredVirtual`) y limpieza completa (`2/4` tras parada de emergencia).
- Sin aislamiento de mandos físicos (`HidHide`), **no** se declara compatibilidad con juegos (como eFootball) ni se habilita un modo juego automático.
