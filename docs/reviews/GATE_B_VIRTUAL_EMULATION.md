# PADFORGE-IO — Evaluación Gate B: Emulación Virtual Xbox 360 (Sprint 2)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Gate evaluado** | Gate B — Creación, control, exclusión y limpieza de mandos Xbox 360 virtuales |
| **Backend experimental probado** | `ViGEmBus 1.21.442.0` + `Nefarius.ViGEm.Client 1.21.256` (`MIT`) |
| **Fecha** | `2026-12-22` |
| **Veredicto experimental (alcance Sprint 2)** | **`PASS`** (creación, control, exclusión y limpieza de 1 y 2 mandos) |
| **Veredicto Gate B completo (soak 30 min + latencia E2E + decisión final)** | **`INCONCLUSIVE` (parcial — no cerrado)** |

---

## 1. Evidencia experimental en vivo (`2026-12-22`)

### 1.1 Estado base (antes de crear virtuales)

- **XInput:** `2/4` conectados (`Slot 0`, `Slot 1` físicos en reposo).
- **PnP HID Gamepads:** `2` (`IG_00` y `IG_01`), ambos `Origin=Physical | Eligible=True`.

### 1.2 Prueba 1 — Un mando Xbox 360 virtual (`virtual:exp-pad-1`)

- Estado sintético emitido: `BTN = A | LeftShoulder` (`0x1100`), `LT = 255`, `RT = 64`, `LS = (16000, -16000)`, `RS = (-8000, 8000)`.
- **XInput verificado (`3/4`):**
  - `Slot 2: pkt=1 btn=0x1100 LT=255 RT=64 LS=(16000,-16000) RS=(-8000,8000)` — **coincidencia exacta**.
- **PnP verificado (`3` nodos HID):**
  - `HID\VID_045E&PID_028E&IG_02\3&31639e2f&0&0000` → `USB\VID_045E&PID_028E\01` → `ROOT\SYSTEM\0002` → **`Origin=VirtualKnown | Eligible=False`**.
- **GameInput v4 + `RemappingCoordinator` (`3` snapshots):**
  - `USB\VID_045E&PID_028E\5&230B0289&0&7` → `Mapped | Physical | Eligible=True`
  - `USB\VID_045E&PID_028E\000000000001` → `Mapped | Physical | Eligible=True`
  - **`USB\VID_045E&PID_028E\01` → `IgnoredVirtual | VirtualKnown | Eligible=False | Parent=ROOT\SYSTEM\0002`**
- **Neutralización:** `Slot 2: pkt=2 btn=0x0000 LT=0 RT=0 LS=(0,0) RS=(0,0)`.
- **Eliminación:** XInput regresó a `2/4`; PnP regresó a `2` nodos físicos.

### 1.3 Prueba 2 — Dos mandos Xbox 360 virtuales simultáneos (`4/4` slots XInput)

- Estados sintéticos independientes:
  - `virtual:exp-pad-1`: `BTN = A` (`0x1000`), `LT = 255`, `RT = 0`, `LS = (20000, 0)`, `RS = (0, 0)`.
  - `virtual:exp-pad-2`: `BTN = Y` (`0x8000`), `LT = 0`, `RT = 255`, `LS = (0, 0)`, `RS = (0, -20000)`.
- **XInput verificado (`4/4`):**
  - `Slot 2: pkt=1 btn=0x1000 LT=255 RT=0 LS=(20000,0) RS=(0,0)` — **exacto**.
  - `Slot 3: pkt=1 btn=0x8000 LT=0 RT=255 LS=(0,0) RS=(0,-20000)` — **exacto**.
- **PnP verificado (`4` nodos HID):**
  - Virtual 1 (`IG_02` → `USB\...\01` → `ROOT\SYSTEM\0002`): **`VirtualKnown | Eligible=False`**.
  - Virtual 2 (**`IG_05`** → `USB\...\02` → `ROOT\SYSTEM\0002`): **`VirtualKnown | Eligible=False`**. *(Evidencia adicional de que `IG_xx` no es secuencial ni fiable como índice.)*
- **GameInput v4 + `RemappingCoordinator` (`4` snapshots):**
  - Ambos físicos: `Mapped | Physical | Eligible=True`.
  - Ambos virtuales (`01` y `02`): **`IgnoredVirtual | VirtualKnown | Eligible=False`**.
- **Neutralización y limpieza final (`AFTER-CLEANUP`):**
  - XInput: **`2/4`** (solo físicos `Slot 0` y `Slot 1`).
  - PnP HID Gamepads: **`2`** (solo físicos `IG_00` y `IG_01`). **`0` residuales.**

### 1.4 Ciclo de vida registrado

15 eventos consecutivos emitidos por `ViGEmVirtualGamepadSink`: `Created` → `Updated` → `Neutralized` → `Neutralized (pre-disconnect)` → `Removed` para la Prueba 1, y secuencia equivalente independiente para ambos dispositivos en la Prueba 2, sin errores.

---

## 2. Evaluación de criterios Gate B (`PASS` / `FAIL` / `INCONCLUSIVE`)

| # | Criterio | Estado | Evidencia / Pendiente |
| --- | --- | --- | --- |
| **GB-01** | Crear 1 mando Xbox 360 virtual reconocido por Windows/XInput | **`PASS`** | Validado (`Slot 2`, `3/4`). |
| **GB-02** | Crear 2 mandos virtuales simultáneos e independientes | **`PASS`** | Validado (`Slot 2` y `Slot 3`, `4/4`). |
| **GB-03** | Emitir botones, sticks y gatillos controlados y verificarlos en XInput | **`PASS`** | Coincidencia exacta bit a bit en ambos mandos. |
| **GB-04** | Excluir mandos virtuales de la captura física (PnP + GameInput v4) | **`PASS`** | Ambos virtuales (`01`, `02` bajo `ROOT\SYSTEM\0002`) clasificados como `VirtualKnown / IgnoredVirtual`. |
| **GB-05** | Neutralizar y eliminar dispositivos sin dejar residuales | **`PASS`** | Post-cleanup `2/4` XInput y `2` nodos PnP físicos. |
| **GB-06** | Ausencia de updater heredado activo inseguro en el host | **`PASS` (en este host)** | No se detectaron binarios, servicios, tareas ni claves de registro del updater heredado. |
| **GB-07** | Estabilidad prolongada (30 min, 5+ ciclos físicos de reconexión) y latencia P50/P95/P99 | **`INCONCLUSIVE`** | No ejecutado en Sprint 2. |
| **GB-08** | Selección definitiva del backend (ViGEmBus EOL vs VIIPER + `usbip-win2`) | **`INCONCLUSIVE`** | ViGEmBus permanece **solo experimental** por estado EOL. |
| **GB-09** | Enrutamiento físico → virtual sin entradas duplicadas (requiere Gate C / HidHide) | **`INCONCLUSIVE`** | Intencionalmente **no habilitado** en Sprint 2. |

**Nota de cierre sobre Gate A:** La prueba experimental con mandos virtuales **activos** de `ViGEmBus` (`ROOT\SYSTEM\0002`) refuerza significativamente Gate A (`GA-05`), demostrando en vivo que ambos mandos virtuales compartiendo `VID_045E&PID_028E` fueron excluidos tanto por `Win32PnPDeviceEnumerator` como por `GameInputV4PhysicalCaptureSource`. Gate A sigue sin cerrarse formalmente hasta probar también con nodos virtuales activos de otros buses (`usbip-win2` / `xdc06hidd`) si aplica y completar pruebas físicas manuales de intercambio de puertos USB.
