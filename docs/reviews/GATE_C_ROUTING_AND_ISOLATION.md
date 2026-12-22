# Gate C — Enrutamiento real y preparación de aislamiento (Sprint 4.0)

| Campo | Valor |
| --- | --- |
| **Fecha** | `2026-12-22` |
| **Entorno** | Windows 11 x64 Build `26300`, .NET `10.0.404` |
| **Backend experimental** | `ViGEmBus 1.21.442.0` (`Running / System`, `ROOT\SYSTEM\0002`) + `Nefarius.ViGEm.Client 1.21.256` |
| **Estado Gate C (laboratorio sin aislamiento)** | **`INCONCLUSIVE` (parcial: enrutamiento y exclusión probados; falta prueba interactiva humana + aislamiento físico)** |

## 1. Evidencia experimental en vivo (2026-12-22)

Ejecutado contra los dos mandos USB físicos conectados (`VID_045E&PID_028E`, `xusb22.inf`):

- **Base inicial:** `XINPUT=2/4 [S0, S1]`, `GameInput v4` (`HR=0x00000000`, `RegisterReadingCallback=True`).
  - `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)` → `Physical | Eligible=True`
  - `loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` → `Physical | Eligible=True`
- **Prueba 1 ruta (`efootball-personalizado`):**
  - `XINPUT=3/4 [S0, S1, S2(pkt:0)]`
  - Snapshots: `Mapped | Physical (USB(7))` + `IgnoredVirtual | VirtualKnown`
  - Métricas internas (`NO E2E`): `IN p95=0.042 ms`, `PROF p95=0.005 ms`, `SINK p95=0.063 ms`, `TOT p50=0.091 / p95=0.272 / p99=0.514 / max=2.640 ms`, `Drop=0`, `Err=0`, `Retry=0`, `NeutFail=0`.
  - Tras `StopRealRoutingAsync`: `XINPUT=2/4` (`0` residuales).
- **Prueba 2 rutas (`efootball-personalizado` + `predeterminado`):**
  - `XINPUT=4/4 [S0, S1, S2(pkt:0), S3(pkt:0)]`
  - Snapshots: ambos físicos `Mapped | Physical` + ambos virtuales `IgnoredVirtual | VirtualKnown` (**cero bucles de realimentación**).
  - Métricas internas (`NO E2E`): `IN p95=0.022 ms`, `PROF p95=0.002 ms`, `SINK p95=0.035 ms`, `TOT p50=0.050 / p95=0.077 / p99=0.133 / max=0.154 ms`, `Drop=0`, `Err=0`, `Retry=0`, `NeutFail=0`.
- **Parada de emergencia idempotente (×2):** `ACTIVE_VIRTUALS_AFTER_STOP=0`, `XINPUT=2/4` (**estado base restaurado**).

> **Pendiente manual humano:** durante la prueba automatizada ambos mandos estaban en reposo (`LAB_CALLBACK_READINGS=0`). Falta pulsar físicamente `X`, `Y`, `A`, `B`, `LT+RT`, sticks y probar desconexión/reconexión en vivo.

## 2. Inspección de solo lectura — HidHide y alternativas (preparación Sprint 4.1)

No se instaló ningún controlador ni se modificaron filtros USB, servicios ni registro.

| Componente / Alternativa | Estado detectado en host | Evaluación para Sprint 4.1 |
| --- | --- | --- |
| **`HidHide`** (`C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe`, servicio `HidHide`, PnP `ROOT\SYSTEM\0005`) | **Instalado en Sprint 4.1** (`CLI 1.5.230.0`, `HidHide.sys 1.4.181.0`, firmas `Valid`, servicio `Running`, `--cloak-off`, `--inv-off`) | Integrado vía `HidHideCliAdapter` + recuperación transaccional (`ADR-007`). **No activado automáticamente.** Pendiente prueba interactiva real con `PadForge.IsolationProbe` y confirmación de lectura `GameInput` bajo aislamiento. |
| **`ViGEmBus`** (`ROOT\SYSTEM\0002`) | Instalado (`1.21.442.0`, `Running / System`) | Solo emulación virtual; **no** oculta dispositivos físicos. |
| **`usbip2_ude` / `usbipne_ude`** (`ROOT\USB\0001`, `ROOT\USB\0000`) | Presentes (sin validar para este flujo) | Emulación USB/IP alternativa (VIIPER); **no** provee ocultamiento de mandos físicos por proceso. |
| **`xdc06hidd` / `sdvhid` / `logi_joy_bus_enum`** | Presentes (`ROOT\SYSTEM\0004`, `0003`, `0001`) | Drivers de terceros ya presentes; **no modificar ni reutilizar**. |

**Recomendación para Sprint 4.1:** no instalar automáticamente ni modificar filtros del sistema. Solicitar aprobación explícita del propietario para instalar manualmente **HidHide** (repositorio oficial de Nefarius, licencia MIT) o definir una política alternativa de pruebas controladas antes de ejecutar eFootball desde Xbox para Windows.
