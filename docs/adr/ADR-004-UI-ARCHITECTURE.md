# ADR-004: Arquitectura de UI, sistema de diseño y plantillas vectoriales en WPF

- **Estado:** Aceptada (Sprint 3)
- **Fecha:** `2026-12-22`
- **Relacionado con:** [`ADR-001`](ADR-001-ARCHITECTURE.md), [`ADR-002`](ADR-002-INPUT-CAPTURE.md), [`ADR-003`](ADR-003-VIRTUAL-OUTPUT.md), [`UI_DESIGN_SYSTEM.md`](../UI_DESIGN_SYSTEM.md), [`CONTROLLER_LAYOUTS.md`](../CONTROLLER_LAYOUTS.md)

## Contexto

Con la captura real (`GameInput v4` / `Direct HID`) y la emulación experimental aislada (`ViGEmBus`) validadas en Sprints 1–2, se requiere una interfaz de escritorio moderna, accesible y comprensible para el usuario final sin:

- Introducir dependencias comerciales o librerías de UI de terceros.
- Acoplar las plantillas visuales a la identidad física del dispositivo o a las reglas de remapeo.
- Exponer identificadores PnP técnicos ni controles experimentales de `ViGEmBus` dentro del editor principal.
- Habilitar todavía enrutamiento de entrada física hacia salida virtual real.

## Decisión

1. **Sistema de diseño modular con `ResourceDictionary` puros en WPF** (`src/PadForge.Desktop/Theme/`): `Colors.xaml`, `Typography.xaml`, `Spacing.xaml`, `Icons.xaml`, `Controls.xaml`.
2. **Navegación modular en 6 secciones:** `Inicio`, `Mis mandos`, `Editor de mapeo`, `Perfiles`, `Diagnóstico` y `Configuración`. Toda la funcionalidad técnica de Sprint 1–2 (incluidos controles experimentales `ViGEmBus`) reside exclusivamente en `Diagnóstico`.
3. **Separación estricta de modelos:**
   - Identidad física: `DeviceIdentity` (reutilizado de Sprint 0).
   - Plantilla visual: `ControllerLayoutId` + `ControllerVisualLayout` + `ControllerLayoutCatalog`.
   - Entrada lógica: `LogicalInput`.
   - Reglas de remapeo: `MappingProfile`.
   - Salida lógica en vista previa: `VirtualOutputTarget` (`IsPreviewOnly = true`).
4. **Ilustraciones vectoriales originales (`ControllerCanvasControl`):** construidas con `Path`, `Ellipse`, `Rectangle` y `Border` dentro de `Viewbox` (escalado limpio de `1366×768` a 4K y DPI `100%–200%`). Actualización directa de propiedades y `TranslateTransform` sin reconstruir el árbol visual por evento.
5. **Desacoplamiento de frecuencia:** la captura física (`GameInput v4` / `Direct HID`) opera independiente del `DispatcherTimer` visual (predeterminado `33 ms`, configurable `16–100 ms`).
6. **Historial de edición y validación:** `MappingEditHistory` (Undo/Redo hasta 50 pasos) y `ProfileValidator` (detección de conflictos y campos obligatorios) en `PadForge.Application`.

## Consecuencias

- **Positivas:** cero dependencias nuevas; experiencia clara en español; cambio de plantilla visual sin efectos secundarios sobre las reglas; persistencia real JSON de perfiles y preferencias independientes por mando.
- **Limitaciones conocidas:** no se recibió imagen de referencia visual en el mensaje del Sprint 3 (la comparación contra referencia externa queda marcada `INCONCLUSIVE`); el enrutamiento físico → virtual real permanece deshabilitado.
