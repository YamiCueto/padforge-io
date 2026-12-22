# Sistema de Diseño — PADFORGE

Ubicación: `src/PadForge.Desktop/Theme/`

Marca comercial visible: **PADFORGE** (`padforge-io` como repositorio).

## 1. Paleta (`Colors.xaml` — Sprint 3.1)

| Token | Hex | Uso |
| --- | --- | --- |
| `BgBaseBrush` | `#0A0913` | Fondo principal índigo-grafito profundo |
| `BgSidebarBrush` | `#0E0D1B` | Navegación lateral |
| `BgSurfaceBrush` | `#141326` | Tarjetas y paneles |
| `BgElevatedBrush` | `#1C1A33` | Botones secundarios y popups |
| `BgInputBrush` | `#0F0E1D` | Campos de texto, selectores y barras |
| `BorderSubtleBrush` | `#262344` | Bordes de tarjetas y divisores |
| `BorderStrongBrush` | `#3B3568` | Bordes activos y hover |
| `AccentBrush` | `#845EF7` | Acento violeta principal |
| `AccentHoverBrush` | `#A081FF` | Hover, selección y halos violeta |
| `AccentPressedBrush` | `#6B46E5` | Estado presionado de botones primarios |
| `AccentSoftBrush` | `#251D4A` | Fondo de elemento activo |
| `SuccessBrush` | `#22D38A` | Conexión activa y entrada presionada en vivo |
| `SuccessSoftBrush` | `#102E24` | Fondo de badge conectado |
| `WarningBrush` | `#F5B02B` | Cambios pendientes y entradas remapeadas |
| `WarningSoftBrush` | `#332408` | Fondo de aviso |
| `ErrorBrush` | `#F05252` | Acciones destructivas y errores |
| `ErrorSoftBrush` | `#38141A` | Fondo de botón destructivo |
| `TextPrimaryBrush` | `#F5F3FF` | Texto principal de alto contraste |
| `TextSecondaryBrush` | `#A7A5C6` | Texto secundario |
| `TextMutedBrush` | `#6F6D8E` | Etiquetas discretas y pie de página |

### Gradientes e iluminación ambiental

- `AccentButtonGradient`: `#8F6BFF` → `#6D48E5` para CTAs primarios.
- `HeroCardGradient`: `#23194D` → `#141326` → `#0E0D1B`.
- `StageAmbientGlow`: `RadialGradientBrush` violeta centrado bajo el mando (`Center="0.5,0.62"`).
- `CardSelectedGlow`: halo violeta para la tarjeta seleccionada en el catálogo de plantillas.
- `StageDotGridBrush`: `DrawingBrush` con `DrawingGroup`, `RectangleGeometry` transparente `24×24` y punto central `#7B68F0` de radio `1.25` (`Opacity="0.28"`).

## 2. Tipografía (`Typography.xaml`)

- Principal: `Segoe UI Variable, Segoe UI, Arial`.
- Monoespaciada (restringida a `Diagnóstico` y rutas locales): `Cascadia Mono, Consolas, Courier New`.
- Pluralización natural en español mediante `SpanishText` (`0 mandos conectados`, `1 mando conectado`, `2 mandos conectados`, `1 botón · 0 gatillos`).

## 3. Controles (`Controls.xaml`)

- `PrimaryButtonStyle`: fondo en `Border` hermano con `DropShadowEffect` independiente del `ContentPresenter` para mantener el texto blanco completamente nítido.
- `SecondaryButtonStyle`, `DangerButtonStyle`, `GhostLinkButtonStyle`.
- `NavButtonStyle`: navegación lateral con indicador vertical violeta (`#A081FF`).
- `ModeTabButtonStyle`: pestañas sincronizadas (`Simulado`, `GameInput v4`, `Direct HID`) enlazadas a `IsSimulatedMode`, `IsGameInputMode` e `IsDirectHidMode`.
- `VisualTargetChipStyle`: chips compactos de destino en `MappingInspector` (cuadrícula de 5 columnas) que reemplazan el `ComboBox` de botones.
- `TriggerBarStyle`: barras progresivas para gatillos `LT`/`RT`.
- `BadgeBorderStyle`: `CornerRadius="11"` para chips de estado sin distorsión.

## 4. Arquitectura de presentación modular

- **Shell:** `MainWindow.xaml` (solo navegación, cabecera sincronizada, host de vistas y pie de estado).
- **Vistas (`src/PadForge.Desktop/Views/`):** `HomeView`, `ControllersView`, `MappingEditorView`, `ProfilesView`, `DiagnosticsView`, `SettingsView`.
- **Controles reutilizables (`src/PadForge.Desktop/Controls/`):** `ControllerArtworkControl`, `ControllerTemplateGallery`, `MappingInspector`, `ControllerCard`.

## 5. Estados interactivos del Editor

- **Normal:** zona transparente sobre la ilustración PNG `1536×1024`.
- **Hover:** contorno violeta translúcido `#66A081FF`.
- **Seleccionado:** contorno violeta `#A081FF` con `DropShadowEffect` congelado (`SelectedEffect`) y globo flotante contextual (por ejemplo `△ → Y`).
- **Presionado (en vivo):** halo verde `#22D38A` con `PressedEffect` congelado.
- **Remapeado:** relleno y borde ámbar `#F5B02B`.
