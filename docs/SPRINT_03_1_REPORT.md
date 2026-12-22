# Informe de Sprint 3.1 — High Fidelity Visual Redesign

Fecha: 2026-12-22  
Proyecto: **PADFORGE** (`padforge-io`)  
Línea base: Sprint 3 (`77/77` pruebas aprobadas)  
Estado final Sprint 3.1: `89/89` pruebas aprobadas (`82` unitarias + `7` integración), `0` errores, `0` advertencias, `0` comentarios en código fuente.

## 1. Referencias y recursos inspeccionados

- `docs/design/references/editor.png` (referencia del editor principal)
- `docs/design/references/catalog.png` (referencia del catálogo de plantillas `3×2`)
- `docs/design/HELYUM.md` (guía de integración y notas de procedencia)
- `src/PadForge.Desktop/Assets/Controllers/`: seis PNG transparentes `1536×1024` y `anchors.json`

## 2. Resumen de cambios implementados

### Arquitectura de presentación y marca
- Marca comercial visible actualizada a **PADFORGE** (repositorio se mantiene `padforge-io`).
- `MainWindow.xaml` refactorizado como shell ligero con 7 secciones: `Inicio`, `Mis mandos`, `Plantillas`, `Editor`, `Perfiles`, `Diagnóstico` y `Ajustes`.
- Vistas modulares extraídas en `src/PadForge.Desktop/Views/`: `HomeView`, `ControllersView`, `MappingEditorView`, `ProfilesView`, `DiagnosticsView`, `SettingsView`.
- Controles reutilizables en `src/PadForge.Desktop/Controls/`: `ControllerArtworkControl`, `ControllerTemplateGallery`, `MappingInspector`, `ControllerCard`, `ControllerArtworkSpec`.
- ViewModels auxiliares: `GalleryTemplateItemViewModel`, `VisualTargetChipViewModel`, `SpanishText`, actualización de `AppSection`, `ProfileItemViewModel`, `ControllerCardViewModel` y `MainViewModel`.
- `ControllerLayoutCatalog.GetShortSymbol` añadido en `PadForge.Domain` manteniendo intacta la separación hexagonal.

### Sistema de diseño e integración visual
- Paleta índigo-grafito oscura (`#0A0913` / `#0E0D1B` / `#141326`) con acentos violeta (`#845EF7` / `#A081FF`), verde activo (`#22D38A`), ámbar (`#F5B02B`) y rojo (`#F05252`).
- Catálogo `3×2` de 6 tarjetas (`Xbox 360`, `DualShock 4`, `Xbox One / Series`, `DualSense`, `Switch Pro`, `Genérico USB`) conservando las 7 entradas internas (`XboxOne` y `XboxSeries` independientes).
- Editor con el mando como elemento central, pestañas con miniatura y punto verde, barra auxiliar independiente (`LT`/`LB`/`Back`/`Start`/`RB`/`RT` adaptada por layout), globos contextuales (`△ → Y`), modo de aprendizaje (`Aprender`) y cuadrícula visual de 5 columnas de chips en `MappingInspector` (sin `ComboBox` de botones).
- `Mis mandos` con tarjetas de arte predominante, botón contextual `Renombrar` / `Listo` (sin `TextBox` permanentemente abierto), selector de plantilla y selector directo de perfil.
- Corrección de sincronización de modo en la barra superior (`ModeTabButtonStyle` con `IsSimulatedMode`, `IsGameInputMode`, `IsDirectHidMode`). Verificado en ejecución: `MODE_SYNC_SIM=True GI=False HID=False`.
- Pluralización natural en español (`2 mandos conectados`, `4 botones · 0 gatillos`).
- Eliminación de jerga técnica interna (`Sprint`, `Gates`, `Dispatcher`, `reWASD`, IDs PnP) en vistas ordinarias; conservada únicamente en `Diagnóstico`.

### Correcciones visuales detectadas tras inspección de capturas
1. **`StageDotGridBrush`:** los puntos aparecían sobredimensionados porque `GeometryDrawing` estiraba el círculo a todo el mosaico `22×22`. Se corrigió con `DrawingGroup` + `RectangleGeometry` transparente `24×24`, logrando puntos sutiles fieles a `editor.png`.
2. **`MappingInspector` recortado a `1366×768`:** los chips `Bk`/`St`, `Aplicar cambios` y `Restablecer` quedaban fuera del borde inferior. Se compactó el panel, se cambió la cuadrícula a 5 columnas y se envolvió en `ScrollViewer` dentro de `MappingEditorView`. Ahora todo el panel cabe sin scroll a `1366×768` y sigue accesible en `1120×680`.
3. **Nitidez de texto en `PrimaryButtonStyle`:** el `DropShadowEffect` sobre el `Border` contenedor difuminaba el texto blanco. Se movió el efecto a un `Border` hermano de fondo detrás del `ContentPresenter`.
4. **Posición de globos contextuales:** en `Xbox 360` y `Switch Pro` el globo podía cubrir botones frontales vecinos. Se fijó `pillY = 58` para los botones frontales y se desplazó lateralmente.
5. **Optimización de recursos:** `BitmapImage` compartido y congelado desde `ControllerArtworkCatalog.LoadBitmap`; `DropShadowEffect` y pinceles congelados como estáticos para evitar asignaciones por tick.

## 3. Comparación visual antes y después

| Aspecto | Sprint 3 (`docs/screenshots/sprint-03/`) | Sprint 3.1 (`docs/screenshots/sprint-03-1/`) |
| --- | --- | --- |
| Arte de mandos | Siluetas geométricas vectoriales simplificadas | PNG `1536×1024` de alta fidelidad con superposiciones dinámicas |
| Catálogo de plantillas | Solo `ComboBox` de texto | Galería visual `3×2` con borde iluminado, check y nomenclatura |
| Editor de mapeo | Mando geométrico + `ComboBox` de destino | Mando protagonista + globo contextual + chips visuales `5×N` + `Aprender` |
| Tarjetas en `Mis mandos` | Caja de texto fija para renombrar y arte pequeño | Arte dominante, acción contextual `Renombrar`, selector de perfil directo |
| Selector de modo en cabecera | `GameInput v4` resaltado incluso en modo `Simulado` | `RadioButton` sincronizado con el modo realmente activo |
| Pluralización | `mando(s) conectado(s)` / `botón(es)` | `2 mandos conectados` / `4 botones · 0 gatillos` |

## 4. Validación ejecutada

### Compilación y pruebas automatizadas
- `dotnet restore`: correcto.
- `dotnet build --configuration Release --no-restore`: **0 advertencias, 0 errores**.
- `dotnet test --configuration Release --no-build`:
  - `PadForge.UnitTests`: **82/82 aprobadas**.
  - `PadForge.IntegrationTests`: **7/7 aprobadas**.
  - Total: **89/89 aprobadas** (incluyendo 11 nuevas pruebas de `GetShortSymbol` y validación de integridad/límites de los 6 PNG + `anchors.json`).
- Escaneo de comentarios en `src/` y `tests/` (`*.cs`, `*.xaml`, `*.csproj`): **`ZERO COMMENTS FOUND`**.

### Capturas reales WPF (`docs/screenshots/sprint-03-1/`)
- `01-home.png` (`1352×731`)
- `02-controllers.png` (`1352×731`)
- `03-templates-catalog.png` (`1352×731`)
- `04-editor-dualshock4.png` (`1352×731`) — comparada contra `editor.png`
- `05-editor-xbox360.png` (`1352×731`)
- `06-editor-generic-usb.png` (`1352×731`) — verifica etiquetas `B1`–`B4` centradas sobre botones vacíos
- `07-editor-dualsense.png` (`1352×731`)
- `08-editor-xbox-series.png` (`1352×731`)
- `09-editor-switch-pro.png` (`1352×731`)
- `10-profiles.png` (`1352×731`)
- `11-diagnostics.png` (`1352×731`)
- `12-settings.png` (`1352×731`)
- `13-editor-dualshock4-1920x1080.png` (`1710×1043` efectivos*)
- `14-templates-1920x1080.png` (`1710×1043` efectivos*)
- `15-editor-dualshock4-2560x1440.png` (`1710×1047` efectivos*)
- `16-editor-resized-1120x680.png` (`1106×643`)

*Nota honesta de entorno: Windows limita el tamaño máximo de ventana renderizable al área de trabajo del monitor actual (`~1710×1047` píxeles lógicos en el host de pruebas). Por ello las capturas solicitadas a `1920×1080` y `2560×1440` quedaron acotadas por el sistema operativo.*

### Métricas de proceso (ejecución de captura con 16 renders)
- `MEMORY_WORKING_SET_MB`: `326.9 MB` (incluye 6 bitmaps `1536×1024` cacheados + render targets de captura)
- `MEMORY_MANAGED_MB`: `10.1 MB`
- `CPU_TOTAL_MS`: `4031.2 ms` (acumulado en toda la secuencia de 16 capturas)

## 5. Veredictos separados

| Dimensión | Veredicto | Justificación |
| --- | --- | --- |
| **Funcionalidad** | **PASS** | `89/89` pruebas en verde, arquitectura hexagonal intacta, sincronización de modo corregida, CRUD de perfiles, catálogo `3×2`, `Aprender`, `Renombrar` contextual y laboratorio `ViGEmBus` aislado en `Diagnóstico`. |
| **Fidelidad visual** | **PASS (parcial en 2K/4K)** | Alta coincidencia con `editor.png` y `catalog.png` en `1366×768`, `1710×1043` y `1120×680`, con las 6 plantillas alineadas y corregidos los 4 defectos detectados. Queda `INCONCLUSIVE` la verificación nativa a `2560×1440` y escalado DPI `125%–200%` en monitor físico. |
| **Compatibilidad real con hardware** | **INCONCLUSIVE** | Este sprint solo rediseñó la UI manteniendo la salida en vista previa simulada. No se ejecutaron pruebas manuales con juegos ni se habilitaron rutas físicas→virtuales reales; los Gates A–E continúan abiertos. |

## 6. Riesgos y pendientes

- Revisar marcas comerciales visibles en los 6 PNG generados con IA antes de una eventual distribución pública.
- Validar visualmente en hardware físico con DPI `125%`, `150%`, `200%` y monitor `2560×1440` real.
- No se realizó ningún commit, push, cambio de registro ni instalación de drivers. No se avanzó al Sprint 4.
