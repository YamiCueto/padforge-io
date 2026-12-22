# Informe de Sprint 4.0 — Enrutamiento real experimental

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Fecha** | `2026-12-22` |
| **Backend experimental** | `ViGEmBus 1.21.442.0` + `Nefarius.ViGEm.Client 1.21.256` (`MIT`, solo `PadForge.Infrastructure`) |
| **Veredicto laboratorio automatizado** | **`PASS`** (creación, exclusión, rendimiento interno y parada de emergencia limpia) |
| **Veredicto compatibilidad real en juego / eFootball** | **`INCONCLUSIVE`** (sin `HidHide` y sin prueba interactiva humana) |

## 1. Implementación

- Flujo `GameInput v4 → Identidad PnP → Exclusión de virtuales → RemappingCoordinator → Perfil independiente → ViGEmVirtualGamepadSink → Xbox 360 virtual` gestionado por `CaptureSessionService` con consumidor único sobre `GameInputV4PhysicalCaptureSource`.
- Prevención de bucles: verificación estricta de `Origin == Physical`, rechazo de `VirtualKnown` y ambiguos, allowlist explícita de 1 o 2 rutas, verificación previa de slots XInput libres y registro de virtuales propios (`RegisterOwnedVirtualDevice`).
- Sección `ENRUTAMIENTO REAL EXPERIMENTAL` añadida dentro de `Diagnóstico` (`DiagnosticsView.xaml`) manteniendo intacto el diseño visual aprobado en Sprint 3.1:
  - Advertencia explícita por ausencia de aislamiento físico (`HidHide`).
  - Selector de 1 o 2 rutas, mando físico y perfil independiente por ruta.
  - Botones manuales: `Iniciar enrutamiento real`, `Detener enrutamiento`, `Neutralizar todas`, `Eliminar virtuales`.
  - **`PARADA DE EMERGENCIA`** visible y atajo configurable (`Ctrl+Shift+F12` por defecto) en `MainWindow.xaml.cs`.
  - Estado original/remapeado en tiempo real y desglose de latencia interna (`IN`, `PROF`, `SINK`, `TOTAL P50/P95/P99/Max`, `Drop`, `Err`, `Retry`, `NeutFail`).
- Optimización en `ViGEmVirtualGamepadSink`: eliminadas las asignaciones de strings por frame en `SubmitAsync`, añadido contador atómico `SubmitCount`, `RemoveAllAsync` y rollback si `SubmitReport` falla tras `Connect()`.

## 2. Evidencia experimental en vivo (`2026-12-22`)

| Prueba | Resultado |
| --- | --- |
| Estado base | `XINPUT=2/4 [S0, S1]`, `GI_AVAILABLE=True`, `HR=0x00000000`, `READING_CB=True` |
| 1 ruta (`USB(7)` + `efootball-personalizado`) | `XINPUT=3/4`, virtual clasificado `IgnoredVirtual \| VirtualKnown`, `TOT p95=0.272 ms`, `p99=0.514 ms`, `max=2.640 ms`, `Drop=0`, `Err=0`, `0` residuales tras detener |
| 2 rutas (`USB(7)` + `USB(2)`) | `XINPUT=4/4`, ambos virtuales clasificados `IgnoredVirtual \| VirtualKnown`, `TOT p50=0.050 ms`, `p95=0.077 ms`, `p99=0.133 ms`, `max=0.154 ms`, `Drop=0`, `Err=0` |
| Parada de emergencia (×2 idempotente) | `ACTIVE_VIRTUALS_AFTER_STOP=0`, `XINPUT=2/4` (estado inicial restaurado) |
| Memoria del proceso (lab) | `WorkingSet=55.0 MB`, `Managed=1.6 MB` |

> Las métricas anteriores miden **latencia interna del pipeline** en laboratorio (sin carga de juego) y **no** latencia física extremo a extremo dentro de eFootball.

## 3. Procedimiento de prueba manual humana pendiente

1. Abrir **PADFORGE** y entrar en **Diagnóstico** (`GameInput v4`).
2. Confirmar que ambos mandos físicos aparecen como `Physical` y que `XInput` muestra `2/4`.
3. Seleccionar `Rutas = 2`, asignar `Mando 1` → `eFootball personalizado` y `Mando 2` → `Predeterminado`.
4. Pulsar **Iniciar enrutamiento real** y confirmar `XInput 4/4` con ambos virtuales excluidos (`IgnoredVirtual`).
5. Pulsar físicamente `X`, `Y`, `A`, `B`, `LT+RT`, sticks y cruceta en cada mando y verificar que `Mando 1` invierte `X ↔ Y` y `Mando 2` permanece `1:1` (y que `n_cb` incrementa con cada cambio).
6. Desconectar y reconectar un cable USB y comprobar neutralización y recuperación sin estados pegados.
7. Pulsar **PARADA DE EMERGENCIA** (o `Ctrl+Shift+F12`) y verificar retorno a `XInput 2/4` sin dispositivos residuales.

## 4. Preparación Sprint 4.1

Ver [`docs/reviews/GATE_C_ROUTING_AND_ISOLATION.md`](reviews/GATE_C_ROUTING_AND_ISOLATION.md): `HidHide` **no** está instalado. No se instaló nada ni se modificó el sistema. Detenido antes del Sprint 4.1.
