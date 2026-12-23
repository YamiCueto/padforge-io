# Propuesta técnica de empaquetado y distribución — PADFORGE (Windows x64)

> **Estado:** propuesta técnica de solo documentación. **No** se ha construido instalador en Sprint 4.3.

## 1. Inventario de dependencias y licencias

### Dependencias de producción

| Componente | Proyecto | Versión | Licencia | Redistribución |
| --- | --- | --- | --- | --- |
| `PadForge.Domain` | Interno | — | Propia | Incluido |
| `PadForge.Application` | Interno | — | Propia | Incluido |
| `PadForge.Infrastructure` | Interno | — | Propia | Incluido |
| `PadForge.Desktop` | Interno | — | Propia | Incluido |
| `PadForge.IsolationProbe` | Interno (`tools/`) | — | Propia | Incluido en subcarpeta `tools/` |
| `Nefarius.ViGEm.Client` | `PadForge.Infrastructure` | `1.21.256` | MIT | Permitida conservando aviso de licencia |
| .NET 10 Windows Desktop Runtime | SDK `10.0.404` | `10.0.x` | MIT | Framework-dependent o self-contained `win-x64` |
| `GameInputRedist.dll` | Nativo (runtime Microsoft) | Sistema / Redist | Microsoft | Verificar términos vigentes antes de redistribuir; preferir prerequisito |

### Dependencias solo de prueba (excluidas del paquete final)

| Paquete | Versión | Licencia |
| --- | --- | --- |
| `Microsoft.NET.Test.Sdk` | `17.14.1` | MIT |
| `xunit` | `2.9.3` | Apache-2.0 |
| `xunit.runner.visualstudio` | `3.1.0` | Apache-2.0 |

### Prerrequisitos externos (NO empaquetados dentro del ejecutable)

1. **ViGEmBus** (controlador virtual Xbox 360) — driver kernel firmado. No se debe instalar silenciosamente sin consentimiento explícito del usuario ni modificar su actualizador.
2. **HidHide** (Nefarius Software Solutions) — driver opcional para aislamiento selectivo. El instalador solo debe detectar su presencia y enlazar a la descarga oficial (`https://github.com/nefarius/HidHide/releases`).
3. **Microsoft GameInput Redistributable** — requerido para captura física de alta fidelidad (gatillos independientes LT/RT y `RegisterReadingCallback`).

## 2. Estrategia de publicación (`win-x64`)

| Opción | Ventajas | Desventajas | Recomendación |
| --- | --- | --- | --- |
| **Framework-dependent** (`--self-contained false`) | Paquete pequeño (~15–25 MB). Actualizaciones de seguridad vía Windows Update / .NET installer. | Requiere .NET 10 Desktop Runtime x64 preinstalado. | Ideal para usuarios técnicos / releases menores. |
| **Self-contained** (`--self-contained true -r win-x64`) | Cero dependencia del runtime instalado en el equipo destino. Reproducible. | Mayor tamaño (~160–190 MB). | **Recomendada para distribución general.** |

Comando propuesto (no ejecutado en Sprint 4.3):

```powershell
dotnet publish src/PadForge.Desktop/PadForge.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o artifacts/publish/win-x64
dotnet publish tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o artifacts/publish/win-x64/tools/PadForge.IsolationProbe
```

> Nota: mantener `PublishSingleFile=false` inicialmente evita incompatibilidades con `AppContext.BaseDirectory`, recursos WPF y la resolución de `PadForge.IsolationProbe.exe`.

## 3. Rutas de instalación y permisos

- **Binarios (solo lectura, por equipo):**
  - `C:\Program Files\PADFORGE\` (`PadForge.Desktop.exe` y DLLs)
  - `C:\Program Files\PADFORGE\tools\PadForge.IsolationProbe\PadForge.IsolationProbe.exe` *(ajustar `ResolveIsolationProbePath()` para buscar también `AppContext.BaseDirectory\tools\PadForge.IsolationProbe\`)*
- **Datos mutables (por usuario, sin UAC):**
  - `%LOCALAPPDATA%\PADFORGE-IO\profiles\` (perfiles JSON y `state\device-preferences.json`)
  - `%LOCALAPPDATA%\PADFORGE-IO\logs\` (registros JSONL rotativos)
  - `%LOCALAPPDATA%\PADFORGE-IO\isolation-recovery.json` (registro transaccional de recuperación)
- **Modelo de permisos:**
  - `PadForge.Desktop.exe` se ejecuta como **usuario estándar (`asInvoker`)**, nunca elevado permanentemente.
  - Elevación UAC únicamente en el instalador (para copiar a `Program Files`) o al ejecutar instaladores externos oficiales de `ViGEmBus`/`HidHide`.
  - No requiere modificar el registro de Windows ni filtros USB propios.

## 4. Comparativa de tecnología de instalador

| Herramienta | Licencia | Pros | Contras | Veredicto |
| --- | --- | --- | --- | --- |
| **Inno Setup 6** | Gratuita / uso comercial permitido | Script `.iss` sencillo, soporte excelente de desinstalación, verificación de prerequisitos y UI en español. | Menor integración nativa con pipelines MSI empresariales. | **Recomendada (Fase 1 / comunidad).** |
| **WiX Toolset v5** | MS-RL / open source | Estándar MSI empresarial, actualizaciones limpias, compatible con GPO/Intune. | Mayor complejidad de mantenimiento XML. | Alternativa futura si se requiere MSI corporativo. |
| **MSIX** | Plataforma Windows | Aislamiento fuerte y firma integrada. | Restricciones de sandbox que complican `HidHideCLI.exe`, rutas `LocalAppData` compartidas y la sonda externa `PadForge.IsolationProbe`. | **No recomendada** para esta arquitectura. |

## 5. Firma digital, integridad y desinstalación

- **Integridad:** generar `SHA256SUMS.txt` por cada release y artefacto `.exe`/`.zip`.
- **Firma digital (Authenticode):** recomendada con certificado EV/OV antes de distribución pública para evitar advertencias de SmartScreen (actualmente no se posee certificado; documentar explícitamente).
- **Verificación en desinstalación:**
  1. Comprobar que `PadForge.Desktop.exe` no esté en ejecución (verificar mutex `Local\PADFORGE-IO-SingleInstance`).
  2. Comprobar existencia de `%LOCALAPPDATA%\PADFORGE-IO\isolation-recovery.json` y avisar al usuario que restaure HidHide antes de eliminar binarios.
  3. Preguntar si desea conservar o eliminar perfiles y logs en `%LOCALAPPDATA%\PADFORGE-IO\`.
  4. **No** desinstalar `ViGEmBus` ni `HidHide` automáticamente.

## 6. Requisitos mínimos del sistema

- Windows 11 x64 (probado en build `26300`; Windows 10 x64 22H2+ pendiente de validación real).
- Mandos XInput compatibles conectados por USB.
- `ViGEmBus` instalado para salida Xbox 360 virtual.
- `HidHide` instalado (opcional, requerido para aislamiento contra entradas duplicadas).
- `GameInputRedist.dll` disponible para captura GameInput v4.
