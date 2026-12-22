# Especificación de Recursos Gráficos de Mandos — PADFORGE

Ubicación de recursos: `src/PadForge.Desktop/Assets/Controllers/`  
Empaquetado WPF: `<Resource Include="Assets\Controllers\*.png" />` y `anchors.json` en `PadForge.Desktop.csproj`.  
Resolución base compartida: `1536 × 1024` píxeles (PNG con canal alfa transparente).

## 1. Separación de responsabilidades

| Concepto | Implementación | Responsabilidad |
| --- | --- | --- |
| `ControllerArtwork` | `ControllerArtworkSpec.cs` | Metadatos de imagen, URI `pack://`, nomenclatura, bandera `IsBlankFaceButtons` y geometría |
| `ControllerGeometry` | `ControllerArtworkSpec.cs` | Dimensiones `1536×1024`, radios de botones/sticks y desplazamiento de cruceta |
| `ControllerHitZone` | `ControllerArtworkSpec.cs` | Coordenadas interactivas `[x, y, r]` derivadas de `anchors.json` |
| `ControllerVisualState` | `ControllerArtworkSpec.cs` | Estado visual en vivo, selección, entradas remapeadas y texto del globo |
| `ControllerLayout` | `PadForge.Domain/ControllerLayoutCatalog.cs` | Catálogo interno de 7 entradas, etiquetas localizadas, símbolos cortos y equivalencias |
| `ControllerInputState` | `PadForge.Domain/GamepadState.cs` | Estado físico/simulado inmutable (`Buttons`, `Triggers`, `Thumbsticks`) |

## 2. Inventario de archivos PNG y licencias/procedencia

| Archivo | Layout(s) interno(s) | Tarjeta en galería 3×2 | Nomenclatura | Procedencia y notas |
| --- | --- | --- | --- | --- |
| `xbox-360.png` | `Xbox360` | Xbox 360 | `LB / RB · LT / RT` | Ilustración generada con IA incorporada para Sprint 3.1 (`docs/design/HELYUM.md`) |
| `dualshock-4.png` | `DualShock4` | DualShock 4 | `L1 / R1 · L2 / R2` | Ilustración generada con IA incorporada para Sprint 3.1 |
| `xbox-series.png` | `XboxSeries`, `XboxOne` | Xbox One / Series | `LB / RB · LT / RT` | Ilustración generada con IA incorporada para Sprint 3.1 |
| `dualsense.png` | `DualSense` | DualSense | `L1 / R1 · L2 / R2` | Ilustración generada con IA incorporada para Sprint 3.1 |
| `switch-pro.png` | `SwitchPro` | Switch Pro | `L / R · ZL / ZR` | Ilustración generada con IA incorporada para Sprint 3.1 |
| `generic-usb.png` | `Generic` | Genérico USB | `Personalizable` | Ilustración generada con IA con botones frontales vacíos; la UI dibuja `B1`–`B4` dinámicamente |

> **Aviso de marca y distribución:** conforme a `docs/design/HELYUM.md`, las seis ilustraciones son representaciones visuales aproximadas generadas con IA. Antes de cualquier distribución pública comercial deberán revisarse o sustituirse las marcas comerciales visibles en las ilustraciones. No se incluyen ni extraen recursos de aplicaciones de terceros.

## 3. Coordenadas base (`anchors.json`)

Todos los puntos son centros aproximados `[x, y]` desde la esquina superior izquierda en el espacio compartido `1536 × 1024`:

| Modelo | `north` | `east` | `south` | `west` | `leftStick` | `rightStick` | `dpadCenter` |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `xbox-360.png` | `(1180, 185)` | `(1284, 293)` | `(1180, 400)` | `(1074, 291)` | `(368, 289)` | `(963, 539)` | `(557, 542)` |
| `dualshock-4.png` | `(1249, 220)` | `(1361, 336)` | `(1251, 451)` | `(1136, 336)` | `(530, 551)` | `(1011, 551)` | `(298, 338)` |
| `xbox-series.png` | `(1141, 228)` | `(1237, 327)` | `(1141, 428)` | `(1047, 327)` | `(394, 321)` | `(954, 549)` | `(574, 558)` |
| `dualsense.png` | `(1232, 204)` | `(1340, 312)` | `(1232, 424)` | `(1128, 312)` | `(536, 520)` | `(1000, 520)` | `(304, 308)` |
| `switch-pro.png` | `(1164, 232)` | `(1276, 332)` | `(1164, 432)` | `(1052, 332)` | `(364, 316)` | `(952, 556)` | `(560, 540)` |
| `generic-usb.png` | `(1237, 241)` | `(1346, 345)` | `(1237, 455)` | `(1126, 345)` | `(551, 561)` | `(985, 561)` | `(307, 350)` |

## 4. Superposiciones dinámicas en `ControllerArtworkControl`

- **Escena compartida:** `Viewbox Stretch="Uniform"` → `Grid Width="1536" Height="1024"` con `Image` + `Canvas`.
- **Controles auxiliares independientes:** barra superior con `LT`/`RT` (medidor progresivo), `LB`/`RB`, `Back`/`Select`/`Share`/`−`, `Start`/`Options`/`+` con etiquetas dependientes del layout.
- **Joysticks:** anillos vectoriales desplazados mediante `TranslateTransform` (`±58 px` máximos en el espacio de `1536×1024`).
- **Botones frontales vacíos (`generic-usb.png`):** etiquetas `B1`, `B2`, `B3`, `B4` centradas automáticamente sobre cada botón físico.
- **Globo contextual de remapeo:** línea conectora + píldora flotante posicionada sobre la zona superior (`y = 58`) para botones frontales, evitando cubrir botones adyacentes.
- **Rendimiento:** imágenes cargadas una sola vez y congeladas (`BitmapCache` en `ControllerArtworkCatalog.LoadBitmap`); pinceles y `DropShadowEffect` congelados como instancias estáticas.
