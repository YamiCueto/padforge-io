# Investigación HOTFIX 4.2.3 — Discrepancia `joy.cpl` (2) vs `eFootball` (4)

- **Fecha:** `2026-12-22`
- **Entorno:** Windows 11 x64 Build `26300`, `HidHideCLI 1.5.230.0`, `HidHide.sys 1.4.181.0`, `ViGEmBus 1.21.442.0`, `GameInputRedistService` (`Running`)

## 1. Evidencia empírica medida bajo `HidHide --cloak-on`

Con `HidHide` activo (`--cloak-on`, `--inv-off`, `UpperFilters = {HidHide}` en `HIDClass` y `XnaComposite`) y los 4 nodos físicos ocultos (`HID\...\IG_00`, `HID\...\IG_01`, `USB\...\000000000001`, `USB\...\5&230B0289&0&7`):

| API / Mecanismo | Resultado real medido | ¿Bloqueado por `HidHide`? |
| --- | --- | :---: |
| `CreateFile` HID (`4D1E55B2`) | `UnauthorizedAccessException` (`Win32=5`) en ambos físicos | ✅ Sí |
| `CreateFile` XUSB (`EC87F1E3`) | `UnauthorizedAccessException` (`Win32=5`) en ambos físicos | ✅ Sí |
| `CreateFile` USB (`A5DCBF10`) | `UnauthorizedAccessException` (`Win32=5`) en ambos físicos | ✅ Sí |
| `XInput` (`xinput1_4.dll`) | `0/4` slots | ✅ Sí |
| `DirectInput8` (`dinput8.dll`) | `0` mandos (`DINPUT8_ATTACHED_GAMECONTROLLERS=0`) | ✅ Sí |
| `WinMM / joy.cpl` (`joyGetPosEx`) | `0` mandos | ✅ Sí |
| `GameInput v4` (`GameInputRedist.dll`) | `0` conectados (`PHYSICAL=0`, `VIRTUAL=0`) | ✅ Sí |
| **`RawInput` (`GetRawInputDeviceList`)** | **2 físicos AÚN LISTADOS (`IG_00` e `IG_01`)** | ❌ **No** |
| **`CM_Get_Device_Interface_ListW`** | **2 `XUSB`, 2 `HID`, 2 `USB` AÚN LISTADOS** | ❌ **No** |

*(Nota: `Windows.Gaming.Input` no pudo evaluarse desde PowerShell 5.1 sin proyección WinRT; requiere prueba dedicada en .NET WinRT si se desea aislar aún más ese vector.)*

## 2. Causa raíz identificada

1. **Limitación arquitectónica documentada de `HidHide`:** `HidHide.sys` intercepta operaciones `IRP_MJ_CREATE` (`CreateFile`), bloqueando `XInput`, `DirectInput8`, `WinMM` (`joy.cpl`) y `GameInputRedist`. Sin embargo, **no** filtra las listas de enumeración de `win32k` (`GetRawInputDeviceList`) ni de `SetupAPI` / `CfgMgr32` (`CM_Get_Device_Interface_ListW`). Por eso `joy.cpl` ve solo los 2 mandos virtuales, mientras que un juego que enumera vía `RawInput` / `SetupAPI` (como puede hacer `eFootball`) sigue listando los 2 nodos físicos (`IG_00`, `IG_01`) junto con los 2 virtuales (`3` y `4`, que desaparecen al detener Modo Juego).
2. **Defecto real en `PadForge.IsolationProbe` (corregido):**
   - Anteriormente obtenía `GameInputConnectedCount` pero **no** lo incluía en `ClassifyScenario`.
   - Tampoco verificaba `DirectInput8`, `WinMM` ni `RawInput`.
   - Ahora verifica las 5 capas y devuelve **`GAME_MODE_RAWINPUT_ENUM_VISIBLE` / `INCONCLUSIVE (EXIT=2)`** cuando `RawInput` sigue exponiendo los nodos físicos, evitando falsos `PASS`.
3. **Estado residual detectado en `HidHide` durante la auditoría:**
   - Al momento de la inspección, `PadForge.Desktop` no estaba en ejecución, `isolation-recovery.json` no existía y `HidHide` permanecía en `--cloak-on` con las 4 rutas físicas ocultas. No se modificó automáticamente.

## 3. Alternativas viables para amistosos locales (2 mandos en eFootball)

1. **Probar primero con eFootball cerrado antes de activar Modo Juego:** restaurar `HidHide`, activar `Modo Juego`, verificar con `PadForge.IsolationProbe` qué reportan las 5 capas y recién entonces abrir `eFootball`. Comprobar en pantalla si los controles `1–2` son entradas fantasma sin respuesta (`Win32=5`) o si responden realmente.
2. **Remapeo nativo dentro de eFootball (0 virtuales):** si el juego permite ajustar la asignación de botones por mando en `Configuración → Mando`, configurar `X ↔ Y` y `A ↔ B` directamente elimina por completo la presencia de controles duplicados.
3. **Evaluar aislamiento más allá de `HidHide` (futuro):** `HidHide` no puede ocultar rutas de `GetRawInputDeviceList`. Cualquier mecanismo de nivel superior (como deshabilitación USB/PnP temporal o remapeadores comerciales) implica riesgos de recuperación y compatibilidad antitrampa y debe evaluarse por separado con aprobación explícita.

## 4. Verificación pendiente de pulsaciones físicas

El remapeo `X → Y`, `Y → X`, `A → B`, `B → A` está validado con `137/137` pruebas automatizadas (`DataFrogS80ProfileTests`). La confirmación física con pulsaciones reales sobre los dos mandos virtuales requiere intervención humana durante la siguiente prueba manual.
