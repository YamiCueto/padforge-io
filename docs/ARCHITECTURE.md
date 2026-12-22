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

## 5. Estado frente a adaptadores reales

No existe aún ningún adaptador real de captura (XInput/GameInput/HID), emulación virtual (ViGEmBus/VIIPER) ni aislamiento (HidHide). La elección definitiva del backend queda diferida hasta completar las PoCs de los Gates A–E.
