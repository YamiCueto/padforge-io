<div align="center">

# PADFORGE (`padforge-io`)

**Remapeador visual nativo de mandos para Windows 11 x64 — C# / .NET 10, WPF (MVVM) y Arquitectura Hexagonal.**

[![.NET](https://img.shields.io/badge/.NET-10.0.404-845EF7?style=for-the-badge&logo=dotnet&logoColor=white)](global.json)
[![Platform](https://img.shields.io/badge/Windows-11%20x64-0E0D1B?style=for-the-badge&logo=windows11&logoColor=A081FF)](docs/ARCHITECTURE.md)
[![UI](https://img.shields.io/badge/UI-WPF%20%7C%20MVVM-6D48E5?style=for-the-badge)](docs/UI_DESIGN_SYSTEM.md)
[![Tests](https://img.shields.io/badge/Tests-113%2F113%20Passing-22D38A?style=for-the-badge)](docs/SPRINT_04_2_REPORT.md)
[![Warnings](https://img.shields.io/badge/Warnings-0-22D38A?style=for-the-badge)](PadForge.slnx)
[![Output](https://img.shields.io/badge/Salida%20Virtual-Vista%20Previa-F5B02B?style=for-the-badge)](docs/reviews/GATE_B_VIRTUAL_EMULATION.md)

<br />

<img src="docs/screenshots/sprint-03-1/13-editor-dualshock4-1920x1080.png" alt="Editor visual de PADFORGE con plantilla DualShock 4 y globo de remapeo △ → Y" width="100%" />

<sub><em>Editor visual de PADFORGE (Sprint 3.1) — Superposiciones dinámicas en vivo, globo contextual de remapeo e inspector de destino rápido.</em></sub>

</div>

---

> [!IMPORTANT]
> **Estado actual (Sprint 4.1):** **105/105 pruebas aprobadas**, estado operacional único (`OperationalMode`), atajo global de emergencia `Ctrl+Alt+Shift+F10` (`RegisterHotKey`), integración transaccional con **HidHide** (detectado `CLI 1.5.230.0` / `Driver 1.4.181.0`, actualmente `--cloak-off`), herramienta externa **`PadForge.IsolationProbe`**, botón **ACTIVAR MODO JUEGO** y opción de minimizar a la bandeja del sistema.  
> PADFORGE siempre arranca en **modo seguro** sin ocultar dispositivos ni crear virtuales. Falta validación interactiva del propietario en Modo Juego y compatibilidad con eFootball.

---

## Características principales

- **Editor visual de alta fidelidad:** mando protagonista (`1536×1024` transparente) sobre escenario con cuadrícula de puntos y luz ambiental violeta, halos de estado en vivo (verde presionado, violeta seleccionado, ámbar remapeado), globos flotantes (`△ → Y`), sticks desplazables y medidores progresivos para `LT`/`RT` (`L2`/`R2`, `ZL`/`ZR`).
- **Modo `Aprender` y edición rápida:** pulsa cualquier botón físico para seleccionarlo automáticamente y reasigna su destino desde la cuadrícula visual de chips (sin `ComboBox` de botones), con **deshacer / rehacer**, detección de conflictos y confirmación ante cambios sin guardar.
- **Catálogo de 6 tarjetas y 7 plantillas internas:** `Xbox 360`, `DualShock 4`, `Xbox One / Series` (`XboxOne` y `XboxSeries` independientes), `DualSense`, `Switch Pro` y `Genérico USB` (con etiquetas dinámicas `B1`–`B4` dibujadas sobre botones vacíos). **Cambiar la plantilla visual nunca altera las reglas del perfil.**
- **Gestión multi-mando independiente:** tarjetas individuales con actividad física en tiempo real, renombrado contextual (`Renombrar` / `Listo`), selector de plantilla y selector directo de perfil sin mezclar dispositivos.
- **Identidad segura (*fail-closed*):** enumeración PnP mediante `CfgMgr32` (`InstanceId`, `ContainerId`, `LocationPaths`, ancestros e `INF`). Rechaza cualquier nodo con origen `Unknown`, `Ambiguous`, `VirtualKnown` o `VirtualUnknown`, y nunca utiliza `VID:PID` ni índices XInput (`0..3`) como identidad persistente única.
- **Perfiles locales en JSON:** crear, editar, renombrar, duplicar, eliminar con confirmación, importar y exportar. Incluye perfiles editables de partida (`Predeterminado`, `Xbox estándar`, `PlayStation clásico`, `eFootball personalizado` de ejemplo).
- **Diagnóstico aislado:** la telemetría técnica (`Stopwatch`, `XInput` sin vincular, árbol PnP) y el laboratorio experimental `ViGEmBus` permanecen aislados dentro de la vista **Diagnóstico**.

---

## Galería de pantallas (Sprint 3.1)

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/01-home.png" alt="Pantalla de Inicio" width="100%" /><br />
      <strong>Inicio</strong> — Resumen, accesos rápidos y estado de conexión
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/02-controllers.png" alt="Pantalla Mis mandos" width="100%" /><br />
      <strong>Mis mandos</strong> — Tarjetas con arte dominante y perfil directo
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/03-templates-catalog.png" alt="Catálogo de plantillas 3x2" width="100%" /><br />
      <strong>Plantillas (3×2)</strong> — Selección visual independiente por mando
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/04-editor-dualshock4.png" alt="Editor DualShock 4 a 1366x768" width="100%" /><br />
      <strong>Editor (1366×768)</strong> — Inspector completo sin recortes
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/05-editor-xbox360.png" alt="Editor Xbox 360" width="100%" /><br />
      <strong>Editor — Xbox 360</strong> — Botones frontales y globo superior
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/06-editor-generic-usb.png" alt="Editor Genérico USB" width="100%" /><br />
      <strong>Editor — Genérico USB</strong> — Etiquetas dinámicas <code>B1–B4</code>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/10-profiles.png" alt="Gestión de perfiles" width="100%" /><br />
      <strong>Perfiles</strong> — CRUD local JSON, importación y exportación
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/11-diagnostics.png" alt="Diagnóstico técnico y laboratorio ViGEmBus" width="100%" /><br />
      <strong>Diagnóstico</strong> — PnP, telemetría y laboratorio <code>ViGEmBus</code>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/12-settings.png" alt="Ajustes" width="100%" /><br />
      <strong>Ajustes</strong> — Plantilla por defecto, refresco UI y ruta JSON
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/sprint-03-1/16-editor-resized-1120x680.png" alt="Editor adaptable en 1120x680" width="100%" /><br />
      <strong>Ventana adaptable (1120×680)</strong> — Escalado limpio con scroll
    </td>
  </tr>
</table>

<details>
<summary><strong>Ver comparativa antes / después (Sprint 3 → Sprint 3.1)</strong></summary>

<br />

<table>
  <tr>
    <th width="50%">Antes — Sprint 3 (geometría vectorial)</th>
    <th width="50%">Después — Sprint 3.1 (alta fidelidad)</th>
  </tr>
  <tr>
    <td><img src="docs/screenshots/sprint-03/04-editor-dualshock4.png" alt="Editor DualShock 4 en Sprint 3" width="100%" /></td>
    <td><img src="docs/screenshots/sprint-03-1/04-editor-dualshock4.png" alt="Editor DualShock 4 en Sprint 3.1" width="100%" /></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/sprint-03/02-controllers.png" alt="Mis mandos en Sprint 3" width="100%" /></td>
    <td><img src="docs/screenshots/sprint-03-1/02-controllers.png" alt="Mis mandos en Sprint 3.1" width="100%" /></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/sprint-03/01-home.png" alt="Inicio en Sprint 3" width="100%" /></td>
    <td><img src="docs/screenshots/sprint-03-1/01-home.png" alt="Inicio en Sprint 3.1" width="100%" /></td>
  </tr>
</table>

<sub>Más capturas (<code>DualSense</code>, <code>Xbox One / Series</code>, <code>Switch Pro</code> y resoluciones amplias) disponibles en <a href="docs/screenshots/sprint-03-1/"><code>docs/screenshots/sprint-03-1/</code></a>.</sub>

</details>

---

## Catálogo visual de mandos

Los seis recursos gráficos (`1536×1024`, PNG transparente) residen en [`src/PadForge.Desktop/Assets/Controllers/`](src/PadForge.Desktop/Assets/Controllers/) junto con [`anchors.json`](src/PadForge.Desktop/Assets/Controllers/anchors.json) y se documentan en [`docs/CONTROLLER_ARTWORK_SPEC.md`](docs/CONTROLLER_ARTWORK_SPEC.md).

<table>
  <tr>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/xbox-360.png" alt="Xbox 360" width="90%" /><br />
      <strong>Xbox 360</strong><br />
      <sub><code>LB / RB · LT / RT</code></sub>
    </td>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/dualshock-4.png" alt="DualShock 4" width="90%" /><br />
      <strong>DualShock 4</strong><br />
      <sub><code>L1 / R1 · L2 / R2</code></sub>
    </td>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/xbox-series.png" alt="Xbox One / Series" width="90%" /><br />
      <strong>Xbox One / Series</strong><br />
      <sub><code>LB / RB · LT / RT</code></sub>
    </td>
  </tr>
  <tr>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/dualsense.png" alt="DualSense" width="90%" /><br />
      <strong>DualSense</strong><br />
      <sub><code>L1 / R1 · L2 / R2</code></sub>
    </td>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/switch-pro.png" alt="Switch Pro" width="90%" /><br />
      <strong>Switch Pro</strong><br />
      <sub><code>L / R · ZL / ZR</code></sub>
    </td>
    <td width="33%" align="center">
      <img src="src/PadForge.Desktop/Assets/Controllers/generic-usb.png" alt="Genérico USB" width="90%" /><br />
      <strong>Genérico USB</strong><br />
      <sub><code>Personalizable (B1–B4)</code></sub>
    </td>
  </tr>
</table>

> [!NOTE]
> Según [`docs/design/HELYUM.md`](docs/design/HELYUM.md), estas seis ilustraciones son representaciones visuales aproximadas generadas con IA para desarrollo interno. Una plantilla visual **no garantiza compatibilidad física** con ese modelo; antes de cualquier distribución pública deben revisarse las marcas visibles.

### Equivalencias visuales soportadas

| Xbox | PlayStation | Switch Pro | Genérico USB |
| :---: | :---: | :---: | :---: |
| `A` / `B` / `X` / `Y` | `Cruz (×)` / `Círculo (○)` / `Cuadrado (□)` / `Triángulo (△)` | `B` / `A` / `Y` / `X` | `B1` / `B2` / `B3` / `B4` |
| `LB` / `RB` | `L1` / `R1` | `L` / `R` | `LB` / `RB` |
| `LT` / `RT` | `L2` / `R2` | `ZL` / `ZR` | `LT` / `RT` |
| `LS` / `RS` | `L3` / `R3` | `L3` / `R3` | `LS` / `RS` |

---

## Arquitectura Hexagonal

La solución respeta estrictamente la regla de dependencia hacia el núcleo:

```mermaid
flowchart LR
    Desktop["PadForge.Desktop<br/>(WPF · MVVM · UI)"]
    Infra["PadForge.Infrastructure<br/>(PnP · GameInput v4 · Direct HID · JSON · ViGEm exp.)"]
    App["PadForge.Application<br/>(Contratos · RemappingCoordinator · Validator)"]
    Domain["PadForge.Domain<br/>(Modelos · LayoutCatalog · Invariantes)"]

    Desktop --> App
    Desktop --> Infra
    Desktop --> Domain
    Infra --> App
    Infra --> Domain
    App --> Domain
```

- **Separación física ↔ virtual:** las entradas físicas y salidas virtuales (`virtual:{PersistentKey}`) permanecen estrictamente desacopladas.
- **Neutralización en desconexión:** `RemappingCoordinator` neutraliza la salida virtual **exactamente una vez** por transición de desconexión o desaparición y se rearma al reconectar.
- **Regla de filtrado *fail-closed*:** solo los nodos clasificados como `Physical` son elegibles para captura; `Unknown`, `Ambiguous`, `VirtualKnown` y `VirtualUnknown` quedan excluidos automáticamente.

---

## Estado de Sprints y Gates técnicos

| Fase | Alcance principal | Pruebas | Veredicto / Estado |
| --- | --- | :---: | --- |
| **Sprint 0** | Revisión técnica inicial, arquitectura hexagonal, adaptadores simulados y WPF base | `34/34` | `PASS` (base simulada) |
| **Sprint 1** | Enumeración PnP (`CfgMgr32`), filtro *fail-closed* y captura `Direct HID` | `49/49` | Gate A: **`INCONCLUSIVE` (parcial)** |
| **Sprint 1.1** | Captura real `Microsoft GameInput v4` (`LT`/`RT` independientes y simultáneos) | `57/57` | `PASS` (validado con 2 mandos físicos) |
| **Sprint 2** | Emulación experimental aislada de 1–2 Xbox 360 virtuales (`ViGEmBus`) y fix de neutralización | `58/58` | Gate B: **`PASS` experimental / `INCONCLUSIVE` completo** |
| **Sprint 3** | Sistema de diseño oscuro, catálogo lógico, editor visual y CRUD JSON de perfiles | `77/77` | `PASS` (base funcional UI) |
| **Sprint 3.1** | Rediseño de alta fidelidad con PNGs `1536×1024`, galería `3×2`, `MappingInspector` y vistas modulares | `89/89` | Funcionalidad: **`PASS`** · Visual: **`PASS`** *(parcial en 2K/4K real)* |
| **Sprint 3.2** | Motor desacoplado (`RemappingEngineService`), callbacks `GameInput v4`, neutralización transaccional y perfil eFootball `X ↔ Y` | **`98/98`** | **`PASS`** |
| **Sprint 4.0** | Enrutamiento real experimental (`1–2` rutas), prevención de bucles y parada de emergencia (`Ctrl+Shift+F12`) | `98/98` | Lab: **`PASS`** · Gate C: **`INCONCLUSIVE`** |
| **Sprint 4.1** | Estado operacional único, atajo global `Ctrl+Alt+Shift+F10`, aislamiento transaccional `HidHide`, `PadForge.IsolationProbe` y Modo Juego | `105/105` | Impl/Tests: **`PASS`** |
| **Sprint 4.2** | Hardening de resolución por identidad, limpieza independiente por etapas, sonda con códigos de salida `0/1/2` y `IsolationApplied` | **`113/113`** | Hardening: **`PASS`** · eFootball: **`INCONCLUSIVE`** *(pendiente prueba humana)* |

---

## Estructura del repositorio

```text
padforge-io/
├── src/
│   ├── PadForge.Domain/           Modelos de dominio, ControllerLayoutCatalog (sin dependencias)
│   ├── PadForge.Application/      Contratos, motor determinista, historial undo/redo, validador
│   ├── PadForge.Infrastructure/   PnP (CfgMgr32), GameInput v4, Direct HID, JSON, ViGEmBus exp.
│   └── PadForge.Desktop/          Shell WPF MVVM, Views/, Controls/, Theme/, Assets/Controllers/
├── tests/
│   ├── PadForge.UnitTests/        82 pruebas unitarias (xUnit)
│   └── PadForge.IntegrationTests/ 7 pruebas de integración (xUnit)
├── profiles/                      Perfiles locales JSON (predeterminado, xbox, playstation, efootball)
├── scripts/                       Utilidades PowerShell de diagnóstico PnP / XInput
└── docs/                          Arquitectura, ADRs, revisiones de Gates, reportes y capturas
```

---

## Requisitos, compilación y ejecución

### Requisitos
- **Windows 11 x64** (validado en Build `26300`).
- **.NET SDK `10.0.404`** (fijado en [`global.json`](global.json)).
- *Opcional para captura física:* runtime `GameInputRedist.dll` v4 (`4.0.306.0`). El **modo Simulado** funciona sin hardware ni runtimes adicionales.

### Comandos

```powershell
dotnet restore PadForge.slnx
dotnet build PadForge.slnx --configuration Release --no-restore
dotnet test PadForge.slnx --configuration Release --no-build
dotnet run --project src/PadForge.Desktop/PadForge.Desktop.csproj --configuration Release
```

### Scripts de diagnóstico (solo lectura)

```powershell
powershell -ExecutionPolicy Bypass -File scripts/Test-DeviceIdentity.ps1
powershell -ExecutionPolicy Bypass -File scripts/Detect-Gamepads.ps1
powershell -ExecutionPolicy Bypass -File scripts/Test-XInput.ps1
```

### Perfiles JSON incluidos

| Archivo | Propósito |
| --- | --- |
| [`profiles/predeterminado.json`](profiles/predeterminado.json) | Mapeo identidad (1:1) |
| [`profiles/xbox-estandar.json`](profiles/xbox-estandar.json) | Configuración base estilo Xbox |
| [`profiles/playstation-clasico.json`](profiles/playstation-clasico.json) | Configuración base estilo PlayStation |
| [`profiles/efootball-personalizado.json`](profiles/efootball-personalizado.json) | Perfil de ejemplo editable *(compatibilidad con eFootball no validada)* |
| [`profiles/simulated-default.json`](profiles/simulated-default.json) | Perfil de pruebas simuladas (Sprint 0) |

---

## Dependencias y convenciones

- **`Nefarius.ViGEm.Client` `1.21.256`** (`MIT`, únicamente en `PadForge.Infrastructure`, aislado para laboratorio experimental).
- **`xUnit` `2.9.3` / `Microsoft.NET.Test.Sdk` `17.14.1`** (solo proyectos de pruebas).
- **Sin dependencias comerciales** y **sin comentarios en código fuente** (`Nullable` y `TreatWarningsAsErrors` habilitados).
- **Restricciones de seguridad:** no instala ni desinstala drivers, no modifica el registro de Windows ni reWASD, y mantiene deshabilitado el enrutamiento físico → virtual real hasta cerrar los Gates A–E.

---

## Índice de documentación

| Categoría | Documentos |
| --- | --- |
| **Arquitectura y diseño** | [`ARCHITECTURE.md`](docs/ARCHITECTURE.md) · [`UI_DESIGN_SYSTEM.md`](docs/UI_DESIGN_SYSTEM.md) · [`CONTROLLER_ARTWORK_SPEC.md`](docs/CONTROLLER_ARTWORK_SPEC.md) · [`CONTROLLER_LAYOUTS.md`](docs/CONTROLLER_LAYOUTS.md) · [`HELYUM.md`](docs/design/HELYUM.md) |
| **Decisiones (ADRs)** | [`ADR-001`](docs/adr/ADR-001-ARCHITECTURE.md) · [`ADR-002`](docs/adr/ADR-002-INPUT-CAPTURE.md) · [`ADR-003`](docs/adr/ADR-003-VIRTUAL-OUTPUT.md) · [`ADR-004`](docs/adr/ADR-004-UI-ARCHITECTURE.md) · [`ADR-005`](docs/adr/ADR-005-ENGINE-LIFECYCLE.md) · [`ADR-006`](docs/adr/ADR-006-REAL-ROUTING.md) · [`ADR-007`](docs/adr/ADR-007-DEVICE-ISOLATION.md) |
| **Guías operativas** | [`HIDHIDE_SETUP.md`](docs/HIDHIDE_SETUP.md) · [`RECOVERY_GUIDE.md`](docs/RECOVERY_GUIDE.md) |
| **Revisiones y Gates** | [`SPRINT_00_TECHNICAL_REVIEW.md`](docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md) · [`GATE_A_DEVICE_IDENTITY.md`](docs/reviews/GATE_A_DEVICE_IDENTITY.md) · [`GATE_B_VIRTUAL_EMULATION.md`](docs/reviews/GATE_B_VIRTUAL_EMULATION.md) · [`GATE_C_ROUTING_AND_ISOLATION.md`](docs/reviews/GATE_C_ROUTING_AND_ISOLATION.md) |
| **Reportes de Sprint** | [`Sprint 0`](docs/SPRINT_00_REPORT.md) · [`Sprint 1`](docs/SPRINT_01_REPORT.md) · [`Sprint 1.1`](docs/SPRINT_01_1_REPORT.md) · [`Sprint 2`](docs/SPRINT_02_REPORT.md) · [`Sprint 3`](docs/SPRINT_03_REPORT.md) · [`Sprint 3.1`](docs/SPRINT_03_1_REPORT.md) · [`Sprint 3.2`](docs/SPRINT_03_2_REPORT.md) · [`Sprint 4.0`](docs/SPRINT_04_REPORT.md) · [`Sprint 4.1`](docs/SPRINT_04_1_REPORT.md) · [`Sprint 4.2`](docs/SPRINT_04_2_REPORT.md) |
| **Reglas del repo** | [`AGENTS.md`](AGENTS.md) |
