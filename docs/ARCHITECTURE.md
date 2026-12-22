# Arquitectura de PADFORGE-IO

## 1. Estilo arquitectónico

`PADFORGE-IO` adopta **Arquitectura Hexagonal (Ports & Adapters)** sobre .NET 10 (`10.0.404`) y WPF MVVM para desacoplar el núcleo de remapeo y las invariantes de seguridad de los mecanismos de captura, identificación, aislamiento y emulación virtual en Windows.

```mermaid
flowchart TB
    Desktop["PadForge.Desktop (WPF MVVM / Composition Root)"]
    Infra["PadForge.Infrastructure (Adaptadores simulados, PnP resolver, JSON store)"]
    App["PadForge.Application (Contratos, RemappingCoordinator, DeterministicMappingEngine)"]
    Domain["PadForge.Domain (Modelos e invariantes)"]

    Desktop --> App
    Desktop --> Infra
    Desktop --> Domain
    Infra --> App
    Infra --> Domain
    App --> Domain
```

## 2. Capas y responsabilidades

| Proyecto | Target | Dependencias | Responsabilidad |
| --- | --- | --- | --- |
| `PadForge.Domain` | `net10.0` | Ninguna | Enums, structs y records de estado (`GamepadState`, `TriggerState`, `ThumbstickState`), identidad (`DeviceIdentity`, `DeviceDescriptor`, `DeviceOrigin`, `DeviceIdentityKeyKind`) y reglas de remapeo (`MappingProfile`). |
| `PadForge.Application` | `net10.0` | `PadForge.Domain` | Contratos (`IInputCaptureSource`, `IDeviceIdentityResolver`, `IMappingEngine`, `IVirtualGamepadSink`, `IDeviceIsolation`, `IProfileStore`), `DeterministicMappingEngine` y `RemappingCoordinator`. |
| `PadForge.Infrastructure` | `net10.0` | `PadForge.Application`, `PadForge.Domain` | `PnPDeviceIdentityResolver` (*fail-closed*), adaptadores simulados (`SimulatedInputCaptureSource`, `SimulatedVirtualGamepadSink`, `SimulatedDeviceIsolation`) y `JsonProfileStore`. |
| `PadForge.Desktop` | `net10.0-windows` (`x64`) | `PadForge.Application`, `PadForge.Infrastructure`, `PadForge.Domain` | Raíz de composición en `App.xaml.cs` e interfaz WPF MVVM para visualizar ambos mandos simulados. |

## 3. Contratos (Puertos)

- **`IInputCaptureSource`**: lee `DeviceCaptureFrame` con el descriptor crudo del dispositivo, estado y marca de tiempo, obligando a resolver identidad antes de remapear.
- **`IDeviceIdentityResolver`**: clasifica cada `DeviceDescriptor` en `DeviceIdentity` aplicando política *fail-closed*.
- **`IMappingEngine`**: transformación determinista y pura (`GamepadState` + `MappingProfile` → `GamepadState`).
- **`IVirtualGamepadSink`**: creación, envío de estado, neutralización y eliminación de salidas virtuales identificadas lógicamente como `virtual:{PersistentKey}`.
- **`IDeviceIsolation`**: contrato para aislamiento anti-duplicados (actualmente solo implementado de forma simulada).
- **`IProfileStore`**: persistencia local de perfiles en JSON con validación contra *path traversal*.

## 4. Invariantes de seguridad incorporadas

1. **Política *fail-closed* de origen:** `DeviceIdentity.IsEligibleForCapture` solo es `true` cuando `Origin == DeviceOrigin.Physical`, `KeyKind != DeviceIdentityKeyKind.None` y `PersistentKey` no está vacío.
2. **Inmunidad frente a colisiones `VID:PID`:** `PnPDeviceIdentityResolver` clasifica como `VirtualKnown` cualquier dispositivo cuyo padre, enumerador o INF coincida con enumeradores/drivers virtuales conocidos (`ROOT\SYSTEM\*`, `ROOT\USB\*`, `VHF\*`, `SWD\SYNTHETICGAMEPADENUM`, `ViGEmBus`, `usbip2_ude`, `usbipne_ude`, `xdc06hidd`, `sdvhid`, `logi_joy_bus_enum`) o que esté registrado en la denylist dinámica de virtuales propios.
3. **Prohibición de claves frágiles:** ni `VID:PID` ni `XInputSlotHint` se usan jamás como `PersistentKey`. Los seriales vacíos, cortos, idénticos o tipo placeholder (`000000000001`) se descartan y degradan a `LocationPath`.
4. **Neutralización ante desconexiones:** `RemappingCoordinator` llama a `IVirtualGamepadSink.NeutralizeAsync` tanto si un mando reporta `IsConnected == false` como si desaparece del siguiente snapshot.
5. **Separación entrada/salida:** cada salida virtual usa identificador lógico `virtual:{PersistentKey}` independiente de la estructura de entrada.

## 5. Motor desacoplado y enrutamiento experimental (Sprints 3.2 y 4.0)

- **`RemappingEngineService`** ejecuta el bucle de procesamiento en segundo plano (`TaskCreationOptions.LongRunning`), completamente independiente del `DispatcherTimer` de WPF, y publica snapshots inmutables mediante `SnapshotPublisher`.
- **`RemappingCoordinator`** aplica neutralización transaccional con reintentos acotados (`MaxNeutralizeRetries = 3`), serialización con `SemaphoreSlim`, manejo explícito de `CaptureReadStatus` (`Valid`, `Idle`, `TransientError`, `PersistentError`, `Disconnected`, `Recovered`) y exclusión de virtuales propios (`RegisterOwnedVirtualDevice`).
- **`GameInputV4PhysicalCaptureSource`** utiliza `RegisterReadingCallback` (`vtbl[7]`) de `GameInput v4` con cola acotada por dispositivo (`256` eventos) para preservar el orden temporal de pulsaciones rápidas.
- **`CaptureSessionService`** coordina el modo vista previa, el enrutamiento real experimental (`GameInput v4 → PnP → RemappingCoordinator → ViGEmVirtualGamepadSink`) y el **Modo Juego** con aislamiento selectivo HidHide (`DeviceIsolationService`), exponiendo `OperationalMode` como única fuente de verdad del estado visible.
- **`HidHideCliAdapter` + `IsolationRecoveryService` + `JsonIsolationRecoveryStore`** encapsulan la CLI oficial en `PadForge.Infrastructure` (`ArgumentList`, sin shell, `stdin` cerrado, timeout y recuperación transaccional).
- **`tools/PadForge.IsolationProbe/`** verifica desde un proceso externo no autorizado la visibilidad real de mandos físicos vs virtuales.
- La selección definitiva del backend virtual (`ViGEmBus` vs `VIIPER`) y la validación en eFootball siguen pendientes hasta completar los Gates A–E.

Ver también [`ADR-005`](adr/ADR-005-ENGINE-LIFECYCLE.md), [`ADR-006`](adr/ADR-006-REAL-ROUTING.md), [`ADR-007`](adr/ADR-007-DEVICE-ISOLATION.md) y [`GATE_C_ROUTING_AND_ISOLATION.md`](reviews/GATE_C_ROUTING_AND_ISOLATION.md).
