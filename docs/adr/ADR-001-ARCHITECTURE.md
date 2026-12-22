# ADR-001: Arquitectura Hexagonal y modo simulado en Sprint 0

- **Estado:** Aceptada (fundamentos de Sprint 0; selección de drivers diferida)
- **Fecha:** `2026-12-22`
- **Referencia:** [`docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md`](../reviews/SPRINT_00_TECHNICAL_REVIEW.md)

## Contexto

La auditoría técnica de Sprint 0 concluyó en veredicto **`INCONCLUSIVE`** para integración real debido a riesgos abiertos críticos:

- Ausencia de HidHide en el host y riesgo de entradas duplicadas / bucles de realimentación.
- Colisión de `VID_045E&PID_028E` entre mandos físicos y virtuales (`xdc06hidd` / Remap Union).
- Mutación de `InstanceId` al cambiar de puerto en mandos sin serial USB y serial sospechoso `000000000001`.
- `ViGEmBus 1.21.442.0` instalado en estado EOL (anterior a `v1.22.0`).
- Coexistencia de dos filtros superiores USB/IP (`usbip2_ude`/`usbip2_filter` y `usbipne_ude`/`usbipne_filter`) sobre `USBHUB3`.
- Incompatibilidad CLI observada entre DS4Windows Nexus y VIIPER.

Se requiere establecer una base compilable, verificable y extensible en C# / .NET 10 y WPF sin acoplar el dominio a un driver ni habilitar emulación real prematuramente.

## Decisión

1. Adoptar **Arquitectura Hexagonal** con cuatro proyectos productivos (`PadForge.Domain`, `PadForge.Application`, `PadForge.Infrastructure`, `PadForge.Desktop`) y dos proyectos de pruebas (`PadForge.UnitTests`, `PadForge.IntegrationTests`) agrupados en `PadForge.slnx`.
2. Definir contratos mínimos en `PadForge.Application`: `IInputCaptureSource`, `IDeviceIdentityResolver`, `IMappingEngine`, `IVirtualGamepadSink`, `IDeviceIsolation` e `IProfileStore`.
3. Implementar únicamente adaptadores **simulados en memoria** y un `JsonProfileStore` con `System.Text.Json` durante Sprint 0.
4. Aplicar clasificación *fail-closed* de dispositivos en `PnPDeviceIdentityResolver` basada en árbol PnP, denylist de enumeradores virtuales y rechazo de seriales placeholder.
5. Mantener **diferida** la elección entre `ViGEmBus` y `VIIPER + usbip-win2` hasta resolver los riesgos de entorno y ejecutar los Gates A–E.
6. Utilizar exclusivamente la BCL de .NET 10 / WPF en proyectos productivos y paquetes open-source (`xUnit`, `Microsoft.NET.Test.Sdk`) en proyectos de prueba, sin dependencias comerciales.

## Alternativas descartadas en Sprint 0

- **Acoplar directamente `ViGEmBus`:** descartado por estado EOL y deuda técnica antes de validar alternativa.
- **Acoplar directamente `DS4Windows Nexus` / `VIIPER` CLI:** descartado por incompatibilidad real de argumentos, licenciamiento `GPL-3.0` del servidor VIIPER y coexistencia no validada de `usbip2_*` y `usbipne_*`.
- **Capturar `XInputGetState(0..3)` sin resolución PnP:** descartado por incapacidad de distinguir físico vs virtual y riesgo de bucles de realimentación.

## Consecuencias

- **Positivas:** núcleo testeable sin hardware ni privilegios de administrador; cambio futuro de backend de captura o emulación acotado a `PadForge.Infrastructure`; invariantes de seguridad validadas por pruebas automatizadas.
- **Negativas / deuda pendiente:** ninguna validación real con hardware, drivers o aplicaciones Xbox/UWP todavía; los Gates A–E permanecen abiertos.

## Cumplimiento de licencias

- Runtime productivo: BCL de .NET 10 y WPF (MIT / Microsoft .NET).
- Pruebas: `Microsoft.NET.Test.Sdk` (MIT), `xunit` (Apache-2.0), `xunit.runner.visualstudio` (Apache-2.0).
