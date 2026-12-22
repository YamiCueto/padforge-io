# PADFORGE-IO — Reporte de Sprint 3 (Visual Controller Mapper & Design System)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fase** | Sprint 3 — Visual Controller Mapper & Design System |
| **Fecha** | `2026-12-22` |
| **Baseline** | Sprint 2 (`58/58` pruebas, `0` errores, `0` advertencias) |
| **Compilación final (`Release`)** | **`0` advertencias, `0` errores** (`TreatWarningsAsErrors=true`) |
| **Pruebas automatizadas finales** | **`77/77` aprobadas, `0` fallidas** (`70` unitarias + `7` integración) |
| **Veredicto Sprint 3 (implementación y evidencia visual propia)** | **`PASS`** |
| **Comparación contra imagen de referencia externa** | **`INCONCLUSIVE`** (no se recibió archivo de imagen adjunto en el prompt ni en el workspace) |

---

## 1. Arquitectura y entregables implementados

### Sistema de diseño (`src/PadForge.Desktop/Theme/`)

- `Colors.xaml`, `Typography.xaml`, `Spacing.xaml`, `Icons.xaml`, `Controls.xaml`
- Tema oscuro grafito (`#0E1015` / `#191E2A`), acento violeta (`#7C5CFC`), verde activo (`#22C55E`), ámbar advertencia (`#F59E0B`), rojo error (`#EF4444`), tipografía `Segoe UI Variable`.

### Modelos y servicios de dominio/aplicación/infraestructura

- `src/PadForge.Domain/`: `ControllerLayoutId.cs`, `LogicalInput.cs`, `VirtualOutputTarget.cs`, `ControllerVisualLayout.cs`, `ControllerLayoutCatalog.cs`, `ProfileValidationModels.cs`.
- `src/PadForge.Application/`: `Contracts/IDevicePreferencesStore.cs`, `Contracts/IProfileStore.cs` (`DeleteAsync`), `Services/ProfileValidator.cs`, `Services/MappingEditHistory.cs`, `Services/DefaultProfilesFactory.cs`.
- `src/PadForge.Infrastructure/`: `Persistence/JsonProfileStore.cs` (CRUD + Import/Export JSON), `Persistence/JsonDevicePreferencesStore.cs`.
- `profiles/`: `predeterminado.json`, `xbox-estandar.json`, `playstation-clasico.json`, `efootball-personalizado.json` (*perfil de ejemplo editable, sin declarar compatibilidad validada con eFootball*).

### Interfaz WPF modular (`src/PadForge.Desktop/`)

- Control vectorial interactivo original: `Controls/ControllerCanvasControl.xaml` y `.xaml.cs` (plantillas completas `Xbox 360`, `DualShock 4` y `Gamepad genérico`, con zonas interactivas, estados normal/seleccionado/presionado/remapeado, sticks móviles y gatillos progresivos).
- 6 vistas modulares en `MainWindow.xaml`: **Inicio**, **Mis mandos**, **Editor de mapeo**, **Perfiles**, **Diagnóstico** (conservando intactas las herramientas de Sprint 1–2 y laboratorio `ViGEmBus` aislado) y **Configuración**.
- ViewModels: `AppSection.cs`, `SelectionOptions.cs`, `ProfileItemViewModel.cs`, `ControllerCardViewModel.cs`, `RelayCommand.cs`, `MainViewModel.cs`.

---

## 2. Evidencia automatizada

- **Línea base inicial:** `58/58` aprobadas (`52` unitarias + `6` integración).
- **Compilación Release final:** **`0` advertencias, `0` errores** (`00:00:01.33`).
- **Pruebas finales (`77/77` aprobadas, `0` fallidas):**
  - `PadForge.UnitTests`: **`70/70`** (`69 ms`) — incluye nuevas pruebas: `ControllerLayoutCatalogTests`, `ProfileValidatorTests`, `MappingEditHistoryTests`, `DevicePreferencesAndProfilesTests`.
  - `PadForge.IntegrationTests`: **`7/7`** (`24 ms`) — incluye `DisconnectDuringEditingTests`.
- **Escaneo de comentarios (`src/`, `tests/`, `profiles/`):** **`0` coincidencias**.
- **Dependencias:** cero paquetes NuGet comerciales o nuevos añadidos (se mantiene únicamente `Nefarius.ViGEm.Client 1.21.256` MIT en `PadForge.Infrastructure` y xUnit/Test.Sdk en `tests/`).

---

## 3. Evidencia visual y rendimiento (`docs/screenshots/sprint-03/`)

Capturas reales renderizadas por WPF (`RenderTargetBitmap`, `1352×763`):

- `01-home.png` — Inicio
- `02-controllers.png` — Mis mandos
- `03-editor-xbox360.png` — Editor de mapeo (Xbox 360)
- `04-editor-dualshock4.png` — Editor de mapeo (DualShock 4)
- `05-profiles.png` — Perfiles
- `06-diagnostics.png` — Diagnóstico técnico y laboratorio `ViGEmBus` aislado
- `07-settings.png` — Configuración

**Defectos visuales detectados y corregidos durante la revisión de capturas:**

1. Fondo de `Grid` raíz sin brocha explícita (se veía blanco al renderizar `win.Content`). Corregido con `Background="{StaticResource BgBaseBrush}"`.
2. `ComboBox` mostraba `ToString()` por defecto de `record`/`ViewModel` (`LayoutOption { ... }`). Corregido sobrescribiendo `ToString()` y quitando `DisplayMemberPath`.
3. `BadgeBorderStyle` con `CornerRadius="999"` y `DockPanel` causaban bordes ovalados estirados y superposición del botón `Abrir en editor` sobre `Actividad en vivo`. Corregido con `Grid` + `CornerRadius="11"`.
4. Círculo interior del botón central de `DualShock 4` permanecía en posición de Xbox. Corregido moviendo `GuideInner` junto con `GuideRing`.
5. `Asignación de destino` mostraba selección vacía al entrar al editor por primera vez. Corregido notificando `OnPropertyChanged(nameof(SelectedTargetInput))`.

**Medición de recursos observada durante la captura de las 7 pantallas (modo simulado):**

- Working Set: **`184,9 MB`**
- Memoria administrada (GC heap): **`14,1 MB`**
- Tiempo de CPU acumulado (arranque + 7 renders): **`1140,6 ms`**

---

## 4. Clasificación de criterios (`PASS` / `FAIL` / `INCONCLUSIVE`)

| Criterio | Tipo de evidencia | Estado | Detalle |
| --- | --- | --- | --- |
| Sistema de diseño `ResourceDictionary` (grafito + violeta) | Visual + código | **`PASS`** | Implementado y verificado en las 7 capturas. |
| Navegación en 6 secciones y `ViGEmBus` aislado en `Diagnóstico` | Visual + código | **`PASS`** | Verificado en `01`–`07`. |
| Catálogo de 7 plantillas (3 vectoriales completas: Xbox 360, DS4, Generic) | Automatizada + visual | **`PASS`** | `ControllerLayoutCatalogTests` + `ControllerCanvasControl`. |
| Equivalencias Xbox ↔ PlayStation e independencia de mapeo | Automatizada + visual | **`PASS`** | Verificado en pruebas y capturas `03`/`04`. |
| Editor visual con clics, sticks, gatillos, Undo/Redo, Reset y cambios pendientes | Automatizada + visual | **`PASS`** | `MappingEditHistoryTests` + `03`/`04`. |
| CRUD de perfiles, import/export JSON, conflictos y 4 perfiles iniciales | Automatizada + visual | **`PASS`** | `ProfileValidatorTests`, `DevicePreferencesAndProfilesTests`, `05`. |
| Desconexión durante edición sin mezclar perfiles | Automatizada | **`PASS`** | `DisconnectDuringEditingTests`. |
| Cero IDs PnP en vistas normales; salida marcada como vista previa | Visual | **`PASS`** | Verificado en `01`–`05`. |
| Compilación `Release` 0 warnings/errors y 77/77 pruebas | Automatizada | **`PASS`** | Verificado. |
| Restricciones (sin drivers, sin registro, sin reWASD, sin commits/push, sin comentarios) | Verificación | **`PASS`** | Respetado íntegramente. |
| Comparación con imagen de referencia adjunta | Visual externa | **`INCONCLUSIVE`** | No se adjuntó ninguna imagen de referencia en la solicitud. |
| Pruebas manuales DPI `125/150/200%`, 4K y navegación completa por teclado | Manual | **`INCONCLUSIVE`** | Requiere validación humana en monitor real / escalado Windows. |
| CPU/memoria prolongada en reposo vs actividad física continua | Manual / benchmark | **`INCONCLUSIVE`** | Solo se midió el ciclo de arranque + captura visual. |

---

## 5. Documentación generada

- [`docs/adr/ADR-004-UI-ARCHITECTURE.md`](adr/ADR-004-UI-ARCHITECTURE.md)
- [`docs/UI_DESIGN_SYSTEM.md`](UI_DESIGN_SYSTEM.md)
- [`docs/CONTROLLER_LAYOUTS.md`](CONTROLLER_LAYOUTS.md)
- [`docs/SPRINT_03_REPORT.md`](SPRINT_03_REPORT.md)
- [`docs/screenshots/sprint-03/`](screenshots/sprint-03/)

La aplicación se dejó iniciada para revisión humana. Detenido sin avanzar al Sprint 4.
