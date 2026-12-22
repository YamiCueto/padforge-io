# PADFORGE-IO

Aplicación nativa Windows 11 x64 en C# / .NET 10 (`10.0.404`) y WPF (MVVM) basada en **Arquitectura Hexagonal**, orientada al remapeo determinista de mandos físicos XInput hacia mandos Xbox 360 virtuales sin depender de reWASD.

> **Estado actual (Sprint 0):** **MODO SIMULADO ÚNICAMENTE.** La emulación virtual real, la captura real de hardware y el aislamiento mediante drivers de kernel están **deshabilitados** hasta cerrar los Gates A–E definidos en [`docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md`](docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md).

## Estructura

- `src/PadForge.Domain` — Modelos de dominio e invariantes (sin dependencias externas).
- `src/PadForge.Application` — Puertos (contratos), motor determinista de remapeo y coordinador del pipeline.
- `src/PadForge.Infrastructure` — Resolvedor PnP *fail-closed*, adaptadores simulados y persistencia local JSON.
- `src/PadForge.Desktop` — Interfaz WPF MVVM en modo simulado (composition root).
- `tests/PadForge.UnitTests` — Pruebas unitarias (xUnit).
- `tests/PadForge.IntegrationTests` — Pruebas de integración del pipeline simulado (xUnit).
- `profiles/` — Perfiles locales de remapeo en formato JSON.
- `scripts/` — Scripts de diagnóstico existentes (sin modificar).
- `docs/` — Arquitectura, ADRs, revisión técnica y reporte de Sprint 0.

## Requisitos

- Windows 11 x64
- .NET SDK `10.0.404` (fijado en `global.json`)

## Comandos

```powershell
dotnet restore PadForge.slnx
dotnet build PadForge.slnx --configuration Release --no-restore
dotnet test PadForge.slnx --configuration Release --no-build
dotnet run --project src/PadForge.Desktop/PadForge.Desktop.csproj --configuration Release
```

## Documentación clave

- [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)
- [`docs/adr/ADR-001-ARCHITECTURE.md`](docs/adr/ADR-001-ARCHITECTURE.md)
- [`docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md`](docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md)
- [`docs/SPRINT_00_REPORT.md`](docs/SPRINT_00_REPORT.md)
