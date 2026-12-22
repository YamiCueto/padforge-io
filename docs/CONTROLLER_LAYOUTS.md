# Catálogo de Plantillas Visuales (`ControllerLayoutCatalog`)

Ubicación: `src/PadForge.Domain/ControllerLayoutCatalog.cs` y `src/PadForge.Desktop/Controls/ControllerCanvasControl.xaml`.

> Una plantilla visual **solo** controla la representación vectorial y las etiquetas mostradas en la UI. **No** implica compatibilidad física verificada con ese modelo ni modifica jamás las reglas de `MappingProfile`.

## 1. Plantillas registradas

| `ControllerLayoutId` | Nombre | Familia | Implementación completa | Plantilla de render |
| --- | --- | --- | --- | --- |
| `Xbox360` | Xbox 360 | Xbox | ✅ Sí | `Xbox360` |
| `DualShock4` | PlayStation DualShock 4 | PlayStation | ✅ Sí | `DualShock4` |
| `Generic` | Gamepad genérico | Generic | ✅ Sí | `Generic` |
| `XboxOne` | Xbox One | Xbox | Parcial (catálogo) | `Xbox360` |
| `XboxSeries` | Xbox Series X/S | Xbox | Parcial (catálogo) | `Xbox360` |
| `DualSense` | PlayStation DualSense | PlayStation | Parcial (catálogo) | `DualShock4` |
| `SwitchPro` | Nintendo Switch Pro | Nintendo | Parcial (catálogo) | `Generic` |

## 2. Equivalencias visuales de etiquetas

| `LogicalInput` | Xbox | PlayStation | Switch Pro | Genérico |
| --- | --- | --- | --- | --- |
| `A` | `A` | `Cruz` (`×`) | `B` | `B1` |
| `B` | `B` | `Círculo` (`○`) | `A` | `B2` |
| `X` | `X` | `Cuadrado` (`□`) | `Y` | `B3` |
| `Y` | `Y` | `Triángulo` (`△`) | `X` | `B4` |
| `LeftShoulder` | `LB` | `L1` | `L` | `LB` |
| `RightShoulder` | `RB` | `R1` | `R` | `RB` |
| `LeftTrigger` | `LT` | `L2` | `ZL` | `LT` |
| `RightTrigger` | `RT` | `R2` | `ZR` | `RT` |
| `LeftThumb` | `LS` | `L3` | `L3` | `LS` |
| `RightThumb` | `RS` | `R3` | `R3` | `RS` |
| `Back` | `Back` | `Share` | `−` | `Select` |
| `Start` | `Start` | `Options` | `+` | `Start` |

## 3. Interacción y zonas vectoriales

- `ControllerCanvasControl` renderiza todas las geometrías dentro de un `Viewbox` (`640×390`) escalable sin pérdida desde `1366×768` hasta 4K y DPI `100%–200%`.
- Las 16 zonas (`A`, `B`, `X`, `Y`, `LB`, `RB`, `LT`, `RT`, `LS`, `RS`, `Back`, `Start`, `DPadUp`, `DPadDown`, `DPadLeft`, `DPadRight`) son interactivas de forma independiente.
- Los gatillos (`LT`/`RT` o `L2`/`R2`) rellenan progresivamente su barra horizontal (`0–255`).
- Los joysticks (`LS`/`RS` o `L3`/`R3`) se desplazan en vivo mediante `TranslateTransform` sin reconstruir el árbol visual.
