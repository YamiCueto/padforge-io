# ADR-002: Estrategia de captura física — Microsoft GameInput v4 frente a Direct HID y XInput

- **Estado:** Propuesta / Implementada para validación manual (pendiente de pruebas físicas interactivas)
- **Fecha:** `2026-12-22`
- **Relacionado con:** [`ADR-001`](ADR-001-ARCHITECTURE.md), [`GATE_A_DEVICE_IDENTITY.md`](../reviews/GATE_A_DEVICE_IDENTITY.md), [`SPRINT_01_1_REPORT.md`](../SPRINT_01_1_REPORT.md)

## Contexto

Durante Sprint 1 se detectaron limitaciones críticas en las dos vías previas de captura:

1. **XInput (`xinput1_4.dll`):** entrega LT y RT independientes (`0–255`), pero no expone identidad PnP por slot `0..3` y el orden de enumeración `XUSB` (`EC87F1E3-...`) no coincide necesariamente con el índice XInput (`IG_01` apareció antes que `IG_00`).
2. **Direct HID (`4D1E55B2-...` + `hid.dll`):** ofrece correlación 1:1 con el árbol PnP, pero:
   - Microsoft `xusb22` combina **LT y RT en un único eje Z (`Usage 0x32`)**, impidiendo detectar pulsaciones simultáneas LT+RT.
   - Se diagnosticó experimentalmente el origen del `p99 ≈ 264 ms`: la cola HID entrega **32 reportes acumulados** de forma síncrona (`syncImmediate=32`, `queueDrain=32`, `avg=0,01 ms`) al abrir el handle, seguida de silencio total en reposo (`timeouts=2` en 2000 ms).

## Evidencia oficial verificada (`Microsoft.GameInput` `4.0.306`)

Se descargó en carpeta temporal fuera del repositorio el paquete oficial **`Microsoft.GameInput` `4.0.306`** (sin instalar drivers ni modificar servicios) para inspeccionar literalmente `native/include/GameInput.h` (licencia **MIT** en header/lib; redistribuible ya presente en `C:\Windows\System32\GameInputRedist.dll 4.0.306.0` con `GameInputRedistService` en ejecución):

- `GameInputInitialize(IID_IGameInput, &ppv)` exportado por `GameInputRedist.dll` (`4.0.306.0`).
- `IGameInput` v4 IID: `F2DAAE4C-4D21-4250-8953-4F791E6279AB`.
- `IGameInputReading` v4 IID: `0DFAA2A2-688B-4A9C-A3A9-0FEB4F90EE12`.
- `IGameInputDevice` v4 IID: `4420F01D-8918-49D4-B302-DBEAD986105F`.
- `IGameInputDevice` expone directamente `GetVendorId`, `GetProductId`, `GetDeviceId` (`APP_LOCAL_DEVICE_ID`), `GetDeviceRootId`, `GetDeviceFamily` (`GameInputFamilyVirtual = -1`, `GameInputFamilyXbox360 = 2`), `GetContainerId`, `GetDisplayName`, **`GetPnpPath`** y **`GetXInputDeviceIndex`**.
- `IGameInputReading::GetGamepadState` devuelve **`leftTrigger` y `rightTrigger` independientes (`float` `0.0..1.0`)**, máscara de botones y 4 ejes de sticks (`float` `-1.0..1.0`).
- Ningún GUID, firma, struct ni desplazamiento de vtable fue inventado: todos provienen del header oficial `GameInput.h` (`4.0.306`).

## Decisión

1. Implementar **`GameInputV4PhysicalCaptureSource`** como adaptador `IInputCaptureSource` principal en `PadForge.Infrastructure/Windows/`, utilizando `GameInputRedist.dll` del sistema (sin añadir paquetes NuGet ni dependencias comerciales al proyecto productivo).
2. Aplicar **doble barrera *fail-closed*** contra dispositivos virtuales:
   - Rechazar `GameInputFamilyVirtual` (`-1`).
   - Resolver `GetPnpPath()` mediante `Win32PnPDeviceEnumerator` (`CfgMgr32`) + `PnPDeviceIdentityResolver` verificando la cadena completa de ancestros hasta `USB\ROOT_HUB*` / `PCI\*`.
3. Corregir `Win32PnPDeviceEnumerator.BuildDescriptor` para consultar `KeyLocationPaths` en el **propio nodo** antes de escalar a sus padres (evita colisión de clave en `USB\ROOT_HUB30` cuando el nodo raíz USB llega desde `GameInput`).
4. Conservar **`DirectHidPhysicalCaptureSource`** como alternativa explícitamente limitada (LT/RT combinados en eje Z) y **`SimulatedInputCaptureSource`** para pruebas automatizadas y desarrollo sin hardware.
5. Mantener pendiente la aprobación definitiva hasta completar las **pruebas físicas manuales** (pulsación simultánea LT+RT, botones, sticks, desconexión/reconexión, intercambio de puertos 2 ↔ 7 y cadencia bajo movimiento continuo).

## Consecuencias

- **Positivas:** independencia real de gatillos LT y RT en el contrato y runtime v4; `0` callbacks espurios en reposo (`1500 ms`); correlación exacta con `ContainerId`, `DeviceId` y `PnpPath`; `EnableBackgroundInput(true)` disponible para remapeo en segundo plano.
- **Negativas / riesgos:** requiere `AllowUnsafeBlocks` en `PadForge.Infrastructure` para llamadas `delegate* unmanaged[Stdcall]` sin overhead; depende de `GameInputRedist.dll` (`4.0.306.0`) presente en el sistema; descubrimiento inicial asíncrono (~`600–900 ms` tras `GameInputInitialize`).
