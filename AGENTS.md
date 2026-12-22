# AGENTS.md

Guía operativa para agentes y contribuidores en `PADFORGE-IO`.

## Reglas arquitectónicas

1. Respetar estrictamente la regla de dependencia hexagonal:
   - `PadForge.Domain` no referencia ningún proyecto ni paquete externo.
   - `PadForge.Application` referencia únicamente `PadForge.Domain`.
   - `PadForge.Infrastructure` referencia `PadForge.Application` y `PadForge.Domain`.
   - `PadForge.Desktop` actúa como raíz de composición y UI MVVM.
2. Nunca procesar dispositivos con origen `Unknown`, `Ambiguous`, `VirtualKnown` o `VirtualUnknown`.
3. Nunca utilizar `VID:PID` ni el índice XInput (`0..3`) como identidad persistente única.
4. Mantener la separación conceptual entre entradas físicas y salidas virtuales (`virtual:{PersistentKey}`).
5. Neutralizar las salidas virtuales ante cualquier desconexión o desaparición del dispositivo.
6. No seleccionar definitivamente ViGEmBus ni VIIPER sin aprobación explícita tras los Gates A–E.

## Convenciones de código

- C# / .NET 10 (`10.0.404`), `Nullable` y `TreatWarningsAsErrors` habilitados.
- No incluir comentarios en el código fuente.
- Aplicar SOLID, KISS, YAGNI y Clean Code.
- No agregar dependencias comerciales.

## Restricciones de entorno

- No instalar ni desinstalar drivers.
- No modificar el registro de Windows.
- No modificar reWASD.
- No modificar `scripts/Detect-Gamepads.ps1` ni `scripts/Test-XInput.ps1`.
- No ejecutar `git push`.
- No declarar cerrados los Gates A–E mediante simulaciones.
