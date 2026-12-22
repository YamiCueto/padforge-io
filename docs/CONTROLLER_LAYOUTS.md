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

## 3. Interacción y renderizado híbrido (actualizado Sprint 3.1 / 3.2)

- `ControllerArtworkControl` combina las 6 ilustraciones PNG transparentes (`1536×1024`) y `anchors.json` dentro de un `Viewbox` compartido (`Image` + `Canvas`), conservando las 7 entradas lógicas en `ControllerLayoutCatalog`.
- `ControllerLayoutCatalog.GetShortSymbol` provee símbolos cortos consistentes (`×`, `○`, `□`, `△`, `A`, `B`, `X`, `Y`, `B1`–`B4`, `ZL`, `ZR`, etc.) para el editor y la galería `3×2`.
- Los controles de hombros, gatillos (`LT`/`RT` progresivos `0–255`) y botones auxiliares (`Back`/`Start`, `Share`/`Options`, `−`/`+`) son independientes y clicables.
- El perfil editable `efootball-personalizado` inicia con intercambio exclusivo `X ↔ Y` (`Cuadrado → Y`, `Triángulo → X`), dejando `A`, `B`, `LB`, `RB`, `LT`, `RT`, sticks, cruceta, `Start`, `Back`, `LS` y `RS` sin cambios.
