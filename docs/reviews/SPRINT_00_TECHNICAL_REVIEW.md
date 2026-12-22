# PADFORGE-IO — Revisión Técnica y Auditoría de Arquitectura (Sprint 0)

| Campo | Valor |
| --- | --- |
| **Proyecto** | `PADFORGE-IO` |
| **Rol** | Arquitecto Auditor Independiente |
| **Fase** | Sprint 0 — Validación de viabilidad técnica (sin código productivo) |
| **Fecha de auditoría** | `2026-12-22` |
| **Entorno objetivo** | Windows 11 x64 (Build `26300`), C# / .NET 10 (`10.0.404`) |
| **Alcance** | Investigación técnica, inspección local de solo lectura y evaluación de riesgos |
| **Veredicto global Sprint 0** | **`INCONCLUSIVE` (no apto todavía para implementación productiva sin cerrar PoCs bloqueantes)** |

> [!IMPORTANT]
> Este informe **no aprueba** la arquitectura propuesta por el simple hecho de coincidir con el diseño inicial. Varios supuestos críticos —especialmente la emulación virtual, el aislamiento anti-duplicados (HidHide **no instalado**), la convivencia de **dos controladores filtro USB/IP simultáneos** en `USBHUB3`, la identificación persistente de un mando sin número de serie y el comportamiento real en aplicaciones Xbox/UWP/GameInput— carecen de validación experimental suficiente o presentan riesgos altos (`FAIL` o `INCONCLUSIVE`).

---

## 1. Taxonomía de evidencia y metodología

Para separar estrictamente hechos medidos de afirmaciones teóricas, cada hallazgo del documento lleva una etiqueta explícita:

| Etiqueta | Significado | Peso probatorio |
| --- | --- | --- |
| **`[EMPÍRICO-SUMINISTRADO]`** | Dato reportado por el equipo en el brief de Sprint 0 (no re-ejecutado por el auditor en esta sesión). | Alto (contexto base; validar reproducibilidad cuando corresponda). |
| **`[EMPÍRICO-LOCAL]`** | Dato verificado directamente por el auditor el `2026-12-22` mediante consultas de **solo lectura** (CIM/WMI, PnP, `dotnet`, Authenticode, AppX). | Muy alto (estado real del host auditado). |
| **`[DOCUMENTAL]`** | Dato respaldado exclusivamente por documentación oficial, repositorios GitHub, paquetes NuGet o literatura técnica consultada el `2026-12-22`. | Medio (no garantiza compatibilidad real en este host sin PoC). |
| **`[INFERENCIA]`** | Deducción arquitectónica derivada de combinar evidencia empírica y documental; **requiere prueba experimental**. | No concluyente hasta validar. |

---

## 2. Resumen ejecutivo

1. **Captura física de entrada — Parcialmente viable (`INCONCLUSIVE` para arquitectura final):** `xinput1_4.dll` permite capturar ambos mandos físicos con entradas independientes y rango completo de gatillos (`0–255`) **`[EMPÍRICO-SUMINISTRADO]`**, pero **no expone identidad persistente de hardware** ni diferencia dispositivos físicos de virtuales **`[EMPÍRICO-LOCAL][DOCUMENTAL]`**. Microsoft GameInput v4 (`GameInputRedist.dll 4.0.306.0` ya activo en el host) sí ofrece `IGameInputDevice::GetDeviceId`, `GetContainerId` y consulta del índice XInput, aunque carece de wrapper .NET oficial de Microsoft y sigue atado al puerto físico si el mando no expone serial único **`[EMPÍRICO-LOCAL][DOCUMENTAL]`**.
2. **Diferenciación físico vs virtual — Viable vía árbol PnP, pero NO por VID/PID (`FAIL` si se usa VID/PID o `IG_xx`):** Los mandos físicos y los nodos virtuales/sintéticos observados en este host comparten exactamente **`VID_045E&PID_028E`** **`[EMPÍRICO-LOCAL]`**. La diferenciación determinista debe basarse en `DEVPKEY_Device_Parent`, `DEVPKEY_Device_EnumeratorName`, `DEVPKEY_Device_LocationPaths` y `DEVPKEY_Device_BusReportedDeviceDesc` (p. ej., `USB\ROOT_HUB30\...` frente a `ROOT\SYSTEM\0002`, `ROOT\SYSTEM\0004`, `ROOT\USB\0000`, `ROOT\USB\0001`).
3. **Identificación persistente — Riesgo ALTO (`FAIL` con esquema actual):** Uno de los mandos físicos presenta sufijo de instancia `000000000001` (sospechosamente genérico) y el otro carece de serial USB (`5&230B0289&0&7`). Además, existe un dispositivo fantasma `USB\VID_045E&PID_028E\5&230B0289&0&2` que **demuestra empíricamente** que al mover el mando del puerto 2 al puerto 7 Windows generó un `InstanceId` distinto **`[EMPÍRICO-LOCAL]`**.
4. **Backend de emulación virtual — Sin validar (`INCONCLUSIVE`):**
   - **ViGEmBus** está instalado en el host en versión **`1.21.442.0`** (`2022-08-29`), anterior a la última versión final **`1.22.0`** (`2023-11-02`), y el proyecto está **archivado/EOL** (BSD-3-Clause; cliente `Nefarius.ViGEm.Client` MIT archivado) **`[EMPÍRICO-LOCAL][DOCUMENTAL]`**.
   - **VIIPER + `usbip-win2`** está activamente mantenido (`usbip-win2` BSD-2-Clause; `VIIPER` GPL-3.0, cliente TCP MIT) y evita Test Signing mediante firma WHLK, pero **no está validado** en este host y ya existe una **incompatibilidad confirmada** entre los argumentos de lanzamiento de DS4Windows Nexus y VIIPER **`[EMPÍRICO-SUMINISTRADO][DOCUMENTAL]`**.
   - Hallazgo crítico local: coexisten **dos controladores USB/IP distintos activos como filtro superior de `USBHUB3`**: `usbip2_ude`/`usbip2_filter` (`USBIP-WIN2`, `12.1.30.403`) y `usbipne_ude`/`usbipne_filter` (`USBIPNE-WIN`, `16.16.1.137`) **`[EMPÍRICO-LOCAL]`**.
5. **Prevención de entradas duplicadas y bucles — Bloqueante (`FAIL` actualmente):** **HidHide NO está instalado** en el equipo (`HidHide.sys` y `HidHideCLI.exe` ausentes) **`[EMPÍRICO-LOCAL]`**. Sin ocultamiento kernel de los mandos físicos (o sin un filtro equivalente validado), cualquier mando Xbox 360 virtual creará entradas duplicadas en juegos y **bucles de realimentación** si el motor de captura lee sus propios dispositivos virtuales. Además, el ocultamiento de nodos XInput/`xusb22` con HidHide tiene restricciones conocidas (ruta `USB\...` vs `HID\...`, uso de `HidHideCLI.exe`) y **limitaciones de whitelist en apps UWP/MSIX/GameInput** **`[DOCUMENTAL]`**.
6. **Prioridad inmediata para Sprint 1:** Antes de escribir código productivo de remapeo, ejecutar PoCs acotadas de: (a) identidad y exclusión físico/virtual por árbol PnP, (b) elección y prueba de backend de emulación (sin mezclar drivers), (c) aislamiento anti-duplicado en Win32 y Xbox/UWP/GameInput, y (d) medición real de latencia/jitter de extremo a extremo.

---

## 3. Evidencia empírica del entorno auditado (`2026-12-22`)

### 3.1 Plataforma y toolchain

| Componente | Valor verificado | Fuente |
| --- | --- | --- |
| Sistema operativo | `Microsoft Windows 11 Home Single Language`, `10.0.26300` (Build `26300`), `64 bits` | `[EMPÍRICO-LOCAL]` + `[EMPÍRICO-SUMINISTRADO]` |
| SDK .NET | `10.0.404` (`C:\Program Files\dotnet\sdk`) | `[EMPÍRICO-LOCAL]` + `[EMPÍRICO-SUMINISTRADO]` |
| Control de versiones | Directorio actual **no es un repositorio Git** (`fatal: not a git repository`) | `[EMPÍRICO-LOCAL]` |
| Captura XInput previa | `1011` muestras válidas; gatillos `0` y `255`; ambos mandos generan entradas independientes | `[EMPÍRICO-SUMINISTRADO]` |
| Emulación virtual previa | **No validada** | `[EMPÍRICO-SUMINISTRADO]` |
| DS4Windows Nexus / VIIPER | Incompatibilidad entre argumentos de lanzamiento de DS4Windows Nexus y VIIPER | `[EMPÍRICO-SUMINISTRADO]` |

### 3.2 Dispositivos Xbox 360 / XInput presentes y fantasmas (`[EMPÍRICO-LOCAL]`)

| Estado | `InstanceId` | `DEVPKEY_Device_Parent` | `LocationInfo` / `LocationPaths` | `ContainerId` | `BusReportedDeviceDesc` | Interpretación del auditor |
| --- | --- | --- | --- | --- | --- | --- |
| `OK` | `USB\VID_045E&PID_028E\000000000001` | `USB\ROOT_HUB30\4&43afe80&0&0` | `Port_#0002.Hub_#0005` / `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)` | `{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}` | `XBOX 360 For Windows` | **Físico** (raíz USB real), `REV_0102`, `xusb22.inf 10.0.26100.10068`. Serial `000000000001` **sospechoso de ser genérico**. |
| `OK` | `USB\VID_045E&PID_028E\5&230B0289&0&7` | `USB\ROOT_HUB30\4&43afe80&0&0` | `Port_#0007.Hub_#0005` / `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)` | `{7DF96945-FBEA-11F1-858F-98FE3E21D6BB}` | `XBOX 360 For Windows` | **Físico** (raíz USB real), `REV_0102`, `xusb22.inf 10.0.26100.10068`. **Sin serial USB** (ID derivado de puerto). |
| `OK` | `USB\VID_045E&PID_028E&IG_00\6&242E8720&2&00` | `USB\VID_045E&PID_028E\000000000001` | `XBOX_360_DEVICE_00:00` | `{12FC67DD-...}` | `Controller (XBOX 360 For Windows)` | Interfaz hija HID/XInput del mando físico en puerto 2. |
| `OK` | `USB\VID_045E&PID_028E&IG_01\6&7FC4F41&0&01` | `USB\VID_045E&PID_028E\5&230B0289&0&7` | `XBOX_360_DEVICE_01:01` | `{7DF96945-...}` | `Controller (XBOX 360 For Windows)` | Interfaz hija HID/XInput del mando físico en puerto 7. |
| `OK` | `HID\VID_045E&PID_028E&IG_00\7&350BB584&0&0000` | `USB\...\IG_00\6&242E8720&2&00` | — | `{12FC67DD-...}` | — | Nodo HID final (`input.inf`). |
| `OK` | `HID\VID_045E&PID_028E&IG_01\7&1CAF1A1&0&0000` | `USB\...\IG_01\6&7FC4F41&0&01` | — | `{7DF96945-...}` | — | Nodo HID final (`input.inf`). |
| `Unknown` | `USB\VID_045E&PID_028E\5&230B0289&0&2` | `USB\ROOT_HUB30\4&43afe80&0&0` | `Port_#0002.Hub_#0005` | — | `XBOX 360 For Windows` | **Evidencia directa** de que un mando físico sin serial cambia de `InstanceId` al cambiar de puerto USB. |
| `Unknown` | `USB\VID_045E&PID_028E\1&431A56F&1&00000001` | `ROOT\SYSTEM\0004` | `HID Driver` | — | `Controller` | **Virtual** (creado por `xdc06hidd` / Remap Union). **Mismo VID/PID que el físico.** |
| `Unknown` | `USB\VID_045E&PID_028E\1&431A56F&1&00000002` | `ROOT\SYSTEM\0004` | `HID Driver` | — | `Controller` | **Virtual** (creado por `xdc06hidd` / Remap Union). **Mismo VID/PID que el físico.** |
| `Unknown` | `USB\VID_045E&PID_028E&IG_01..03\*` y `HID\...\IG_01..04\*` | (múltiples) | — | — | — | **Nodos fantasma `IG_02`, `IG_03`, `IG_04`**, evidencia de asignaciones históricas de slots más allá de `IG_00`/`IG_01`. |
| `OK` | `BTHENUM\DEV_98B6E98D5DCB\*` y `DEV_98B6E9BD1162\*` | Bus Bluetooth | — | — | `Xbox Wireless Controller` | Dos mandos Bluetooth adicionales emparejados/presentes; **riesgo de disputa por los 4 slots XInput** si se activan. |

### 3.3 Drivers virtuales, filtros de kernel y subsistemas de entrada (`[EMPÍRICO-LOCAL]`)

| Driver / Servicio | Dispositivo / `INF` | Versión | Fabricante | Estado / Inicio | Firma Authenticode | Observación de auditoría |
| --- | --- | --- | --- | --- | --- | --- |
| `ViGEmBus` (`ViGEmBus.sys`) | `ROOT\SYSTEM\0002` (`oem99.inf`) | `1.21.442.0` (`2022-08-29`) | Nefarius Software Solutions e.U. | `Running` / `System` | `Valid` (Microsoft WHCP) | **Desactualizado respecto al cierre EOL `1.22.0`** (`2023-11-02`). No se detectó `ViGEmBus_Updater.exe` en las rutas por defecto de `Program Files` (presencia de updater/tarea/registro en otras rutas: **`INCONCLUSIVE`**, no se inspeccionó/modificó el registro). |
| `usbip2_ude` + `usbip2_filter` | `ROOT\USB\0001` (`oem174.inf`) | Driver `12.1.30.403` (`2026-09-21`); `FileVersion` vacío | `USBIP-WIN2` | `Running` / `Manual` | `Valid` (Microsoft WHCP) | Filtro superior sobre `USBHUB3` + controlador host emulado. |
| `usbipne_ude` + `usbipne_filter` | `ROOT\USB\0000` (`oem188.inf`) | Driver `16.16.1.137` (`2026-01-20`); `FileVersion` `1.0.0.2` | `USBIPNE-WIN` | `Running` / `Manual` | `Valid` (Microsoft WHCP) | **Segundo filtro superior USB/IP simultáneo sobre `USBHUB3`**. Riesgo de colisión/interferencia de pila USB. |
| `xdc06hidd` (`xdc06hidd.sys`) | `ROOT\SYSTEM\0004` (`oem227.inf`) | `3.50.0.0` (`2026-10-11`) | Remap Union | `Running` / `Boot` | `Valid` (Microsoft WHCP) | Driver virtual HID asociado previamente a nodos `VID_045E&PID_028E` fantasma. **No modificado por el auditor.** |
| `sdvhid` / `sdvhidmf` | `ROOT\SYSTEM\0003` (`oem35.inf`) | `1.0.0.2` (`2026-08-11`) | GearUP Portal Pte. Ltd. | `Running` / `Manual` | — | Driver de entrada virtual StarDesk (coexistencia adicional). |
| `logi_joy_bus_enum` | `ROOT\SYSTEM\0001` (`oem43.inf`) | `2026.0.0.0` | (Standard system devices) | `OK` | — | Bus virtual Logitech G HUB. |
| `XboxService` / `XBOX Synthetic Gamepad Bus` | `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` (`oem33.inf`) | `18.14.58.767` (`2026-08-09`) | `XBOX` | `Running` / `Automatic` | — | Bus sintético nativo/Xbox presente en el sistema. |
| `xusb22` (`xusb22.sys`) | `xusb22.inf` | `10.0.26100.10068` (`2026-11-10`) | Microsoft | `Running` / `Manual` | `Valid` (Microsoft Windows) | Driver estándar de mandos Xbox 360. |
| `HidHide` | `HidHide.sys` / `HidHideCLI.exe` | **No instalado** | Nefarius | **Ausente** | N/A | **Bloqueante para prevención de duplicados con HidHide.** |
| `GameInputRedistService` | `System32\GameInputRedist.dll` | `4.0.306.0` (`2026-10-28`) | Microsoft | `Running` / `Automatic` | — | GameInput v4 redistribuible activo en el host. |
| `GameInputSvc` | `System32\GameInput.dll` | `0.2309.26100.10248` (`2026-12-09`) | Microsoft | `Stopped` / `Manual` | — | Componente inbox del SO (coexistiendo con Redist 4.x). |
| Librerías XInput | `XInput1_4.dll` / `XInputUap.dll` / `XInput1_3.dll` / `XInput9_1_0.dll` | `10.0.26100.9949` / `10.0.26100.9818` / `10.0.26200.1` / `10.0.26100.9949` | Microsoft | Presentes | — | Soporte completo XInput Win32 y UAP. |
| Paquetes AppX Xbox | `Microsoft.GamingServices` (`39.120.8001.0`), `Microsoft.XboxGamingOverlay` (`7.326.11042.0`), `Microsoft.Xbox.TCUI` (`1.24.10001.0`), `Microsoft.XboxIdentityProvider` (`12.130.16001.0`), `Microsoft.XboxGameCallableUI` (`1000.25128.1000.0`), `Microsoft.XboxSpeechToTextOverlay` (`1.97.17002.0`) | Ver columna | Microsoft | Instalados | — | Nota: `Microsoft.GamingApp` (app Xbox principal) no apareció en la consulta `*Xbox*` / `*GamingServices*`. |

### 3.4 Revisión de scripts existentes en el workspace (`[EMPÍRICO-LOCAL]`)

| Script | Líneas | Hallazgos de auditoría (solo lectura; no modificados) |
| --- | --- | --- |
| [`Detect-Gamepads.ps1`](file:///c:/Users/YAMI/projects/padforge-io/scripts/Detect-Gamepads.ps1) | 64 | Compara snapshots de `Get-PnpDevice -PresentOnly` y extrae `VID`/`PID` por regex. **Deficiencias:** no captura `DEVPKEY_Device_Parent`, `LocationPaths`, `ContainerId`, `BusReportedDeviceDesc`, `DriverInfPath` ni `EnumeratorName`; tampoco correlaciona el nodo PnP con el índice XInput (`0..3`). |
| [`Test-XInput.ps1`](file:///c:/Users/YAMI/projects/padforge-io/scripts/Test-XInput.ps1) | 68 | Hace polling a `xinput1_4.dll!XInputGetState(0..3)` con `Start-Sleep -Milliseconds 16`. **Deficiencias:** (1) `Start-Sleep 16` no garantiza 62.5 Hz (en resolución de timer por defecto de Windows ~15.6 ms puede degradarse a 31–62 Hz con alto jitter); (2) no mide timestamps (`Stopwatch`) ni tasa real de muestreo; (3) ignora `ERROR_DEVICE_NOT_CONNECTED` (`1167`) sin registrar desconexiones/reconexiones; (4) no distingue origen físico vs virtual. |

---

## 4. Investigación detallada (11 ejes técnicos)

### 4.1 XInput frente a Microsoft GameInput

| Aspecto | XInput (`xinput1_4.dll`) | Microsoft GameInput (`Microsoft.GameInput` v4) | Evidencia |
| --- | --- | --- | --- |
| Estado oficial | API heredada (solo feature set Xbox: botones, gatillos, sticks, vibración básica). | Superconjunto oficial recomendado por Microsoft (sustituye XInput, DirectInput, Raw Input y WinRT Input). | `[DOCUMENTAL]` |
| Modelo de API | C plana (`XInputGetState`, etc.), polling por `dwUserIndex` (`0..3`). | Interfaces estilo C++/COM con conteo de referencias, callbacks por eventos, lectura global con marcas de tiempo. | `[DOCUMENTAL]` |
| Identidad de dispositivo | **Ninguna.** Solo índice `0..3` asignado dinámicamente. | `IGameInputDevice::GetDeviceId` (`APP_LOCAL_DEVICE_ID` de 256 bits) y `GetContainerId` (`GUID`), **y en v4 consulta del índice XInput cuando aplica**. Nota: `GameInputDeviceInfo` quedó **deprecado/eliminado en v4**. | `[DOCUMENTAL]` |
| Disponibilidad en .NET 10 | Trivial vía P/Invoke (`[LibraryImport]`). | Sin wrapper oficial administrado de Microsoft; requiere interop COM/vtable propio o wrapper comunitario (p. ej. `GameInputSharp.Core`). | `[DOCUMENTAL]` |
| Estado en el host | `XInput1_4.dll 10.0.26100.9949`; probado con `1011` muestras. | `GameInputRedist.dll 4.0.306.0` activo (`GameInputRedistService` Running) + `GameInput.dll 0.2309.26100.10248`. Última versión NuGet `Microsoft.GameInput` en rama `4.x` (p. ej. `4.1.327`). | `[EMPÍRICO-LOCAL]`, `[EMPÍRICO-SUMINISTRADO]`, `[DOCUMENTAL]` |
| Límite de dispositivos | Máximo 4 (`XUSER_MAX_COUNT = 4`). | Sin el límite artificial de 4 slots de XInput. | `[DOCUMENTAL]` |

**Conclusión de auditoría:** Para **captura de mandos XInput**, `XInput` por sí solo es **insuficiente** para `PADFORGE-IO` porque no permite identificar de forma fiable si un slot `0..3` pertenece a un mando físico o virtual ni sobrevivir a reconexiones/cambios de índice. `GameInput v4` resuelve mejor la enumeración y metadatos (aunque requiere interop nativo en C# y sigue siendo sensible al puerto físico si no hay serial único), y su **interacción con filtros como HidHide y el bus sintético** no está validada. La opción más robusta para Sprint 1 es evaluar **GameInput v4** frente a **lectura HID/SetupAPI/CfgMgr32 directa + correlación de árbol PnP**, manteniendo XInput únicamente como línea base de comparación.

---

### 4.2 Identificación persistente de mandos físicos

**Prioridad crítica del Sprint 0.**

- **`[EMPÍRICO-LOCAL]`** Ambos mandos comparten `VID_045E&PID_028E&REV_0102`. Sus identificadores de instancia difieren en naturaleza:
  - Mando A: `USB\VID_045E&PID_028E\000000000001` — aparenta serial USB `000000000001`, pero valores secuenciales/rellenos con ceros son frecuentes en clones/mandos de terceros (riesgo de colisión entre unidades idénticas; **no asumir unicidad global** sin verificar un tercer ejemplar o el descriptor `iSerialNumber` real).
  - Mando B: `USB\VID_045E&PID_028E\5&230B0289&0&7` — **sin serial USB**; Windows construye el ID usando la topología del hub/puerto (`&7`). El nodo fantasma `USB\VID_045E&PID_028E\5&230B0289&0&2` prueba que al moverlo al puerto 2 el `InstanceId` cambió.
- **`[DOCUMENTAL]`** Incluso `APP_LOCAL_DEVICE_ID` de Microsoft GameInput solo garantiza estabilidad entre reinicios **mientras el dispositivo se conecte al mismo puerto físico** cuando el hardware no expone un identificador único.
- **`[DOCUMENTAL]`** En XInput, `dwUserIndex` (`0..3`) lo gestiona automáticamente la pila según orden de conexión/puerto y no es asignable por la aplicación; al desconectar devuelve `ERROR_DEVICE_NOT_CONNECTED` y **puede reasignarse dinámicamente** al reconectar (p. ej. si el mando 1 se desconecta y reconecta, o si aparece un mando virtual/Bluetooth antes).

**Estrategia de identidad recomendada (jerarquía de claves, a validar en PoC):**
1. **Serial USB real validado** (solo si no coincide con patrones genéricos como `000000000001`, vacío o repetidos).
2. **`DEVPKEY_Device_LocationPaths`** (p. ej. `PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)`) — persistente para el mismo puerto físico incluso si no hay serial, aunque falla si el usuario cambia de puerto.
3. **`DEVPKEY_Device_ContainerId`** (para agrupar nodos padre/hijos del mismo mando durante una sesión).
4. **Enlace explícito por usuario (fallback obligatorio):** Flujo *"Pulsa botón A / identifica Mando 1 / Mando 2"* cuando el dispositivo carece de serial único y se conecta en un puerto distinto.
5. **Prohibido** usar `dwUserIndex` (`0..3`), `IG_xx` o `VID:PID` como clave persistente de perfil.

---

### 4.3 Diferenciación de dispositivos físicos y virtuales

**Prioridad crítica del Sprint 0.**

- **`[EMPÍRICO-LOCAL]`** Queda demostrado que **`VID_045E&PID_028E` NO discrimina físico vs virtual**:
  - `USB\VID_045E&PID_028E\000000000001` → Padre `USB\ROOT_HUB30\4&43afe80&0&0` (**físico**).
  - `USB\VID_045E&PID_028E\1&431A56F&1&00000001` → Padre `ROOT\SYSTEM\0004` (**virtual**, `xdc06hidd` / Remap Union).
- **`[INFERENCIA]`** Los mandos virtuales creados por `ViGEmBus` colgarán de `ROOT\SYSTEM\0002` (`Nefarius\ViGEmBus\Gen1`), y los creados por `usbip-win2` / `usbipne-win` colgarán de los controladores host emulados `ROOT\USB\0001` (`ROOT\USBIP_WIN2\UDE`) o `ROOT\USB\0000` (`ROOT\USBIPNE_WIN\UDE`) — **no confirmado experimentalmente en este Sprint 0**.
- **`[EMPÍRICO-LOCAL]`** Además coexisten otros enumeradores virtuales activos (`ROOT\SYSTEM\0001` Logitech, `ROOT\SYSTEM\0003` StarDesk, `SWD\SYNTHETICGAMEPADENUM\SYNTHETICGAMEPAD0` Xbox Synthetic).

**Criterio auditable de clasificación (allowlist física, fail-closed):**
Un dispositivo solo se clasifica como **`PHYSICAL_CANDIDATE`** si al ascender por `DEVPKEY_Device_Parent` hasta la raíz del bus:
- El ancestro es un controlador USB físico (`PCI\VEN_...` → `USB\ROOT_HUB30\...`) o radio Bluetooth físico (`BTHENUM\...` con hardware real), **y**
- **Ningún** ancestro pertenece a una lista de enumeradores/servicios virtuales (`ROOT\SYSTEM\*`, `ROOT\USB\*`, `ViGEmBus`, `usbip2_ude`, `usbipne_ude`, `xdc06hidd`, `sdvhid`, `logi_joy_bus_enum`, `SYNTHETICGAMEPADENUM`, `VHF\*`), **y**
- Si el backend de emulación (VIIPER/ViGEmBus) registra el serial/metadata/VID-PID exacto de los nodos que él mismo creó, esos IDs quedan también en denylist dinámica de la sesión.
- Ante clasificación ambigua → **`UNKNOWN` (no capturar ni re-emitir)** (*fail-closed*).

---

### 4.4 ViGEmBus: estado de mantenimiento y licenciamiento

- **Estado de mantenimiento (`[DOCUMENTAL]`):** Repositorio `nefarius/ViGEmBus` **archivado y en End-of-Life (EOL)** el **`2023-11-02`** (solo lectura) debido a una disputa de marca registrada por el nombre "ViGEm". Sin parches ni soporte oficial futuro.
- **Licenciamiento (`[DOCUMENTAL]`):**
  - Driver kernel `ViGEmBus`: **BSD-3-Clause**.
  - Librería cliente `Nefarius.ViGEm.Client` (NuGet `1.21.256`, también archivada): **MIT**.
- **Versiones (`[EMPÍRICO-LOCAL]` + `[DOCUMENTAL]`):**
  - Última versión publicada: **`v1.22.0`** (`2023-11-02`) — eliminó únicamente el auto-updater obsoleto dejando intacto el driver.
  - Versión **instalada en este host**: **`1.21.442.0`** (`2022-08-29`), **anterior** a `v1.22.0`.
- **Riesgo del auto-updater (`[DOCUMENTAL]`):** Versiones `<= 1.21.442` incluían un updater apuntando al dominio retirado `updates.vigem.org` (mitigado por Nefarius mediante la herramienta `Legacinator`). En este host no se encontró `ViGEmBus_Updater.exe` en las rutas estándar de `Program Files`, pero el estado completo de tareas programadas/registro no fue inspeccionado por restricción de no modificación/mínima intrusión (**`INCONCLUSIVE`** respecto al updater residual).
- **Evaluación:** Técnicamente maduro para Xbox 360 virtual en Windows, pero **deuda técnica y riesgo de sostenibilidad desde el día 0** por estar EOL y requerir una versión ya no mantenida (o un fork propio sin firma WHLK).

---

### 4.5 VIIPER y `usbip-win2` como alternativa

- **Arquitectura (`[DOCUMENTAL]`):**
  - **VIIPER** (`Alia5/VIIPER`) es un servidor/framework userspace multiplataforma que emula dispositivos USB de entrada (Xbox 360, DS4, DualSense, teclado, ratón) sobre **USB/IP**.
  - **`usbip-win2`** (`vadimgrn/usbip-win2`) aporta el cliente USB/IP en Windows mediante un driver **UDE (USB Device Emulation)** con Winsock Kernel (WSK) y zero-copy MDL.
- **Licenciamiento — Implicación legal crítica (`[DOCUMENTAL]`):**
  - **`usbip-win2`**: **BSD-2-Clause** (permisiva).
  - **VIIPER servidor / `libVIIPER`**: **GPL-3.0**. Enlazar directamente contra `libVIIPER` obliga a compatibilidad GPL-3.0; usar el **binario standalone vía API TCP** con una librería cliente **MIT** evita el *copyleft* sobre el proceso C# de `PADFORGE-IO` (sujeto a revisión legal si se redistribuye el binario).
- **Firmado y estado (`[DOCUMENTAL]` + `[EMPÍRICO-LOCAL]`):**
  - `usbip-win2` (versiones recientes en rama `0.9.7.x`–`0.9.8.x`) distribuye drivers **WHLK** (sin exigir *Test Signing* ni deshabilitar Secure Boot). En este host, `usbip2_ude.sys` y `usbip2_filter.sys` tienen firma **`Valid` (`Microsoft Windows Hardware Compatibility Publisher`)** **`[EMPÍRICO-LOCAL]`**.
- **Hallazgos bloqueantes en este host (`[EMPÍRICO-SUMINISTRADO]` + `[EMPÍRICO-LOCAL]`):**
  1. DS4Windows Nexus presentó **incompatibilidad entre sus argumentos de lanzamiento y VIIPER** **`[EMPÍRICO-SUMINISTRADO]`** (ejemplo real de fragilidad por acoplamiento CLI/versiones entre forks). `PADFORGE-IO` no debería depender de invocar DS4Windows Nexus ni de flags CLI no versionados; en su caso debería usar la API TCP versionada de VIIPER directamente o fijar versión/checksum.
  2. Coexisten **`usbip2_ude`/`usbip2_filter` (`12.1.30.403`)** y **`usbipne_ude`/`usbipne_filter` (`16.16.1.137`)** instalados y en ejecución sobre `USBHUB3` **`[EMPÍRICO-LOCAL]`**. No existe evidencia de estabilidad con ambos filtros simultáneos; su coexistencia es un riesgo operativo real (conflictos de interceptación URB, BSOD potencial o adjuntos fallidos).
  3. **Emulación virtual con VIIPER aún no validada** en este entorno **`[EMPÍRICO-SUMINISTRADO]`**.

---

### 4.6 Prevención de entradas duplicadas mediante HidHide

- **Estado local (`[EMPÍRICO-LOCAL]`):** **HidHide NO está instalado** (`HidHide.sys` y `HidHideCLI.exe` ausentes).
- **Mecanismo y licencia (`[DOCUMENTAL]`):** Filtro KMDF open-source (**MIT**), última versión estable verificada **`v1.5.230`** (`nefarius/HidHide`). Actúa como cortafuegos de dispositivos de entrada mediante **lista de dispositivos ocultos** + **allowlist de ejecutables (`.exe`)** que sí pueden verlos (`HidHideCLI.exe --dev-hide`, `--app-reg`, `--cloak-on`).
- **Limitaciones documentadas críticas para `PADFORGE-IO` (`[DOCUMENTAL]`):**
  1. **Mandos Xbox 360 / XInput (`xusb22.sys`):** DirectInput abre nodos `HID\...`, mientras que XInput puede abrir el contenedor **`USB\...`**. La documentación/FAQ oficial advierte que el cliente GUI puede no ocultar completamente un mando Xbox nativo tras reconstruir la pila, obligando a ocultar explícitamente **ambas rutas de instancia** mediante `HidHideCLI.exe`.
  2. **Aplicaciones UWP / MSIX / Xbox y `GameInput`:** La allowlist de HidHide se basa en rutas `.exe` Win32 clásicas. Apps empaquetadas en `WindowsApps` / AppContainer o servicios del sistema con altos privilegios (`GameInputRedistService`, `XboxService`, Game Bar) pueden eludir la ocultación esperada o provocar conflictos (p. ej. el juego sigue viendo doble mando o componentes sintéticos fallan).
  3. **Riesgo de desinstalación incorrecta:** La documentación de Nefarius advierte que **no debe eliminarse HidHide manualmente desde el Administrador de Dispositivos** sin usar su desinstalador oficial, ya que los filtros superiores de clase pueden dejar teclado, ratón y mandos inoperativos.
  4. **Mutación de `InstanceId` al cambiar de puerto:** Si la regla `--dev-hide` apunta a `USB\VID_045E&PID_028E\5&230B0289&0&7`, mover el mando al puerto 2 invalida silenciosamente la regla y **reintroduce entradas duplicadas**.
- **Nota:** HidHide **no** resuelve por sí solo la duplicación en apps que corren bajo el mismo contexto privilegiado/sistema ni reemplaza la clasificación físico vs virtual interna de `PADFORGE-IO`.

---

### 4.7 Riesgo de bucles de realimentación (feedback loops)

**Prioridad crítica del Sprint 0.** Escenario de fallo:

```mermaid
flowchart LR
    P["Mando físico (USB Root Hub)"] --> C["PADFORGE-IO (Captura XInput / GameInput)"]
    C --> M["Motor de remapeo"]
    M --> V["Mando Xbox 360 virtual (ViGEmBus / usbip-win2)"]
    V --> G["Juego / App destino"]
    V -. "SI NO HAY FILTRO DE ÁRBOL PnP" .-> C
```

**Causas raíz que disparan un bucle:**
1. Leer `XInputGetState(0..3)` sin saber qué `InstanceId` respalda cada índice.
2. Reasignación de índices XInput tras reconexión: un virtual recién adjuntado ocupa el slot `0` que antes era físico.
3. No usar exclusión por ancestro PnP (`DEVPKEY_Device_Parent`) ni registrar dinámicamente los IDs de los mandos virtuales creados por el propio proceso.
4. No usar HidHide (o que HidHide no oculte el nodo `USB\...` físico mientras el motor **sí** queda accidentalmente en la allowlist del virtual o viceversa).
5. **Reacción con `xdc06hidd` / reWASD u otras herramientas de remapeo:** en este host ya existen nodos virtuales previos bajo `ROOT\SYSTEM\0004` (`Remap Union`). Si otra herramienta está activa simultáneamente, `PADFORGE-IO` podría capturar su salida virtual y realimentarla.

**Controles obligatorios (diseño defensivo antes de Sprint 1):**
- **Prohibido** abrir/capturar cualquier dispositivo cuyo árbol PnP no termine en bus físico real (`PHYSICAL_CANDIDATE`).
- **Auto-exclusión explícita:** si `PADFORGE-IO` crea `N` mandos virtuales, mantener su correlación de instancia/serial/puerto virtual en una *denylist* de captura y aplicar *circuit breaker* (p. ej. suspender salida virtual si aumenta inesperadamente el número de dispositivos no clasificados o ante eventos de reconexión hasta re-evaluar topología).
- **Watchdog de desconexión:** ante `ERROR_DEVICE_NOT_CONNECTED` o cambio PnP (`WM_DEVICECHANGE` / `CM_Register_Notification`), **congelar mapeo**, poner salida virtual en estado neutral (`0`) y re-clasificar antes de reanudar.

---

### 4.8 Limitación de cuatro dispositivos XInput

- **`[DOCUMENTAL]`** XInput define `XUSER_MAX_COUNT = 4` (índices `0`, `1`, `2`, `3`). No es ampliable por software.
- **`[EMPÍRICO-LOCAL]`** Riesgo de agotamiento inmediato en este host:
  - `2` mandos físicos USB actualmente conectados (`IG_00`, `IG_01`).
  - `2` mandos virtuales proyectados por `PADFORGE-IO` → **4/4 slots ocupados (`100 %`)**.
  - Además existen **`2` mandos Bluetooth (`Xbox Wireless Controller`)** emparejados en el host (`BTHENUM\...`) y rastros históricos **`IG_02`, `IG_03`, `IG_04`**.
- **Impacto crítico:**
  - Si HidHide **no** oculta los 2 físicos para las apps destino, los juegos con XInput verán 2 físicos + 2 virtuales = **4 slots llenos** (y sin garantía de orden).
  - Si el usuario enciende un mando Bluetooth adicional o conecta un 3.er mando físico antes de crear el virtual, **el virtual no podrá obtener slot XInput** (o desplazará índices).
  - Aunque HidHide oculte los 2 físicos a los juegos, **el motor `PADFORGE-IO` en sí** (si captura mediante XInput) seguiría sujeto al límite de 4 slots compartidos entre físicos y virtuales (`2 + 2 = 4` en el mejor caso; **imposible escalar a 3 mandos remapeados con XInput como captura**). **`[INFERENCIA]`**

---

### 4.9 Latencia y frecuencia de captura y emisión

- **Hardware / protocolo USB (`[DOCUMENTAL]`):** Los mandos Xbox 360 cableados y la pila XInput estándar operan típicamente a **`125 Hz` (intervalo ~`8 ms`)**, pese a que el descriptor USB full-speed puede declarar `bInterval = 1`.
- **Script actual (`[EMPÍRICO-LOCAL]`):** `Test-XInput.ps1` usa `Start-Sleep -Milliseconds 16` (~`62.5 Hz` teórico), que en Windows con resolución de timer por defecto (~`15.6 ms`) introduce cuantización y jitter significativos. **No existen aún mediciones de latencia P50/P95/P99 ni tasa real en este host.**
- **Presupuesto teórico de pipeline (`[INFERENCIA]` — NO medido):**
  - Captura física (`8 ms` periodo USB si es Xbox 360 cableado) + espera de loop de polling (si no se sincroniza por eventos/timer de alta precisión, hasta `+1–16 ms`) + procesamiento en C# (`< 0.5 ms` esperado sin GC pauses) + emisión virtual (kernel IOCTL en ViGEmBus **o** TCP + loopback + WSK/UDE en VIIPER/`usbip-win2` — **overhead relativo no medido en este host**).
  - En VIIPER + `usbip-win2`, el salto adicional por TCP loopback (`userspace → TCP → kernel usbip2_ude`) exige benchmarking explícito frente a `ViGEmBus` (IOCTL directo a `ViGEmBus.sys`), además de verificar `TCP_NODELAY` y comportamiento bajo carga de CPU.
- **Requisito para Sprint 1:** Instrumentar `Stopwatch` (alta resolución) midiendo: (a) tasa real Hz, (b) jitter entre muestras, (c) latencia entrada→reporte emitido (P50/P95/P99/máx), y (d) pausas GC en .NET 10 (evitar asignaciones en hot path).

---

### 4.10 Compatibilidad con aplicaciones Xbox de Windows

- **Ecosistema verificado localmente (`[EMPÍRICO-LOCAL]`):** `Microsoft.GamingServices 39.120.8001.0`, `Microsoft.XboxGamingOverlay 7.326.11042.0`, `XInputUap.dll 10.0.26100.9818`, `GameInputRedist.dll 4.0.306.0`, `XBOX Synthetic Gamepad Bus 18.14.58.767`.
- **Evidencia documental (`[DOCUMENTAL]`):**
  - Tanto un mando virtual Xbox 360 creado por `ViGEmBus` como uno expuesto por `VIIPER`+`usbip-win2` se presentan en la capa de hardware/driver estándar (`xusb22.sys`), por lo que en teoría son visibles vía `XInputUap`, `Windows.Gaming.Input` y `GameInput` en juegos de la app Xbox / Game Pass.
  - **Sin embargo**, no existe validación experimental en este host (`[EMPÍRICO-SUMINISTRADO]`), y hay tres puntos de fricción documentados:
    1. **Anti-cheat / títulos competitivos:** drivers kernel de terceros (`ViGEmBus`, `usbip2_ude`, `HidHide`, `xdc06hidd`) pueden ser inspeccionados o bloqueados según la política de cada publisher.
    2. **Apps UWP/MSIX y Game Bar:** la whitelist de HidHide presenta limitaciones con procesos AppContainer/`WindowsApps` y servicios del sistema (`XboxService`, `GameInputRedistService`).
    3. **Convivencia con `XBOX Synthetic Gamepad Bus` (`XboxService`):** se han reportado en la comunidad conflictos entre filtros superiores de clase y buses sintéticos modernos de Xbox/GameInput.
- **Veredicto:** **`INCONCLUSIVE`** hasta probar un juego real de Microsoft Store / Xbox / Game Bar con ambos mandos y validar que no ocurra doble entrada ni bloqueo.

---

### 4.11 Riesgos de seguridad de los drivers y dependencias

| Componente | Privilegio | Riesgo identificado | Nivel | Evidencia |
| --- | --- | --- | --- | --- |
| `ViGEmBus.sys 1.21.442.0` | Kernel (Ring 0) | Proyecto **EOL sin parches**. Riesgo inherente de drivers Ring 0 (superficie IOCTL / posible LPE local si existen fallos de validación; no se verificó un CVE formal de alto perfil). Versión instalada `1.21.442.0` pre-`1.22.0` (histórico de auto-updater hacia dominio retirado `updates.vigem.org`). | **Alto** | `[EMPÍRICO-LOCAL]`, `[DOCUMENTAL]` |
| `usbip2_ude` + `usbip2_filter` | Kernel (Ring 0) | Driver firmado WHLK, proyecto activo (`BSD-2-Clause`). Riesgo por estar acoplado como filtro superior en `USBHUB3`: un fallo afecta toda la pila USB. Además, `FileVersion` vacío dificulta inventario/trazabilidad binaria. | **Medio-Alto** | `[EMPÍRICO-LOCAL]`, `[DOCUMENTAL]` |
| `usbipne_ude` + `usbipne_filter` | Kernel (Ring 0) | **Segundo filtro USB/IP activo simultáneamente** sobre `USBHUB3`. Origen y mantenimiento oficial menos trazables que `vadimgrn/usbip-win2` (`INCONCLUSIVE`). Mayor superficie de ataque e inestabilidad. | **Alto** | `[EMPÍRICO-LOCAL]`, `[DOCUMENTAL]` |
| `VIIPER` (servidor TCP) | User-mode (TCP) | Escucha en socket TCP; si se bindea fuera de `127.0.0.1` o sin autenticación, permite inyección remota de entradas HID/USB. Licenciamiento **GPL-3.0** requiere cuidado de redistribución/cumplimiento. | **Medio** | `[DOCUMENTAL]` |
| `HidHide` (si se instala) | Kernel (Ring 0) | Filtro KMDF sobre clases HID/XUSB. Mantenimiento activo (`MIT`), pero una mala desinstalación bloquea periféricos; una mala regla puede ocultar periféricos críticos o ser evadida por apps AppContainer. | **Medio** | `[DOCUMENTAL]` |
| `xdc06hidd` / `sdvhid` / `logi_joy_bus_enum` | Kernel (Ring 0) | Terceros drivers virtuales preexistentes en el host (`Remap Union`, `StarDesk`, `Logitech`). Amplían superficie de ataque e interferencia de entrada. **No modificar.** | **Medio** (contexto) | `[EMPÍRICO-LOCAL]` |
| Dependencias .NET / Supply chain | User-mode | Riesgo de acoplarse a forks no oficiales (p. ej. DS4Windows Nexus con incompatibilidad CLI ya observada) o paquetes NuGet archivados (`Nefarius.ViGEm.Client`). | **Medio** | `[EMPÍRICO-SUMINISTRADO]`, `[DOCUMENTAL]` |

> [!CAUTION]
> **Principio de menor privilegio:** La aplicación `PADFORGE-IO` no debería ejecutarse permanentemente con privilegios de administrador salvo operaciones puntuales explícitas (instalación/configuración de filtros aprobada por el usuario), ni exponer puertos TCP fuera de loopback.

---

## 5. Matrices comparativas

### 5.1 Estrategia de captura de entrada física

| Criterio | XInput (`xinput1_4.dll`) | Microsoft GameInput v4 (`GameInputRedist.dll`) | HID / SetupAPI / CfgMgr32 directo (correlación PnP) |
| --- | --- | --- | --- |
| Identidad persistente nativa | ❌ No (solo `0..3`) | ⚠️ `APP_LOCAL_DEVICE_ID` + `ContainerId` (sensible al puerto si falta serial) | ⚠️ `InstanceId` + `LocationPaths` + `Parent` (sensible al puerto si falta serial) |
| Diferencia físico vs virtual | ❌ No | ⚠️ Parcial (`ContainerId` / `VID:PID` insuficiente por sí solo; cruzar con PnP) | ✅ Sí (recorrido completo de `DEVPKEY_Device_Parent`) |
| Límite de dispositivos | ❌ 4 (`XUSER_MAX_COUNT`) | ✅ Sin límite de 4 slots | ✅ Sin límite de 4 slots |
| Interop en C# / .NET 10 | ✅ Trivial (P/Invoke) | ⚠️ Complejo (COM/vtable nativo o wrapper 3P) | ⚠️ Medio (P/Invoke Win32 + parsing reporte) |
| Estado en host | ✅ Probado (`1011` muestras) | ⚠️ Runtime `4.0.306.0` presente, no probado en PoC | ⚠️ No probado en PoC |
| Mantenimiento oficial | Herencia / sin evolución | ✅ Activo (Microsoft) | ✅ Estable (Win32) |

### 5.2 Backend de emulación de mando Xbox 360 virtual

| Criterio | ViGEmBus (`1.21.442.0` local / `1.22.0` EOL) | VIIPER + `usbip-win2` |
| --- | --- | --- |
| Estado de mantenimiento | ❌ Archivado / EOL (`2023-11-02`) | ✅ Activo |
| Licencia | Driver `BSD-3-Clause`; cliente NuGet `MIT` (archivado) | `usbip-win2` `BSD-2-Clause`; `VIIPER` `GPL-3.0` (cliente TCP `MIT`) |
| Firma de kernel en Windows 11 | ✅ WHCP (`Valid` en host) | ✅ WHLK (`Valid` en host para `usbip2_*`) |
| Riesgo de coexistencia local | Driver `1.21.442.0` instalado (pre-`1.22.0`) | ❌ Dos filtros USB/IP (`usbip2_*` + `usbipne_*`) activos simultáneamente |
| Salto de proceso / IPC | IOCTL directo a kernel (bajo overhead esperado) | TCP loopback → userspace → WSK/UDE (latencia a medir) |
| Validación en este host | ❌ **No validada** | ❌ **No validada** (y DS4Windows Nexus incompatible con args de VIIPER) |
| Adecuación a largo plazo | Baja (deuda técnica EOL) | Alta (si se resuelve licencia, duplicidad de filtros USB/IP y estabilidad) |

### 5.3 Estrategia anti-duplicados

| Criterio | Sin HidHide | Con HidHide (`v1.5.230`) |
| --- | --- | --- |
| Prevención en juegos Win32 (XInput) | ❌ **Imposible** (doble entrada garantizada) | ⚠️ Probable, pero requiere ocultar ruta `USB\...` y `HID\...` vía `HidHideCLI` |
| Prevención en apps Xbox / UWP / MSIX | ❌ **Imposible** | ⚠️ Limitaciones documentadas (AppContainer / `WindowsApps` / `GameInput`) |
| Estabilidad ante cambio de puerto USB | N/A | ❌ Regla por `InstanceId` queda huérfana si el mando carece de serial |
| Riesgo operativo / desinstalación | Nulo | Medio (filtro KMDF; exige desinstalador oficial) |
| Estado en este host | Estado actual | ❌ **No instalado** |

---

## 6. Registro de riesgos prioritarios

| ID | Riesgo | Probabilidad | Impacto | Severidad | Mitigación recomendada | Estado |
| --- | --- | --- | --- | --- | --- | --- |
| **R-01** | Entradas duplicadas y bucles de realimentación al no estar instalado HidHide ni existir exclusión físico/virtual por árbol PnP. | Muy alta | Crítico | **Crítico** | Implementar clasificador `PHYSICAL_CANDIDATE` *fail-closed* por ancestros PnP y validar ocultamiento real en Sprint 1 antes de habilitar emisión continua. | Abierto |
| **R-02** | Cambios de `InstanceId` y de `dwUserIndex` al reconectar o cambiar de puerto USB (comprobado localmente con `5&230B0289&0&2` vs `&7`). | Alta | Alto | **Alto** | Nunca usar `dwUserIndex`/`IG_xx`/`VID:PID` como identidad; combinar `LocationPaths` + serial validado + re-vinculación manual asistida; congelar salida en reconexión. | Abierto |
| **R-03** | Conflicto entre dos filtros USB/IP simultáneos (`usbip2_filter` y `usbipne_filter`) sobre `USBHUB3`. | Media-Alta | Crítico | **Alto** | Auditar origen de `usbipne_ude` y, fuera del alcance del auditor (decisión del propietario del entorno), dejar **un solo** stack USB/IP antes de probar VIIPER. | Abierto |
| **R-04** | Agotamiento del límite de 4 slots XInput (`2` físicos + `2` virtuales + `2` Bluetooth emparejados). | Alta | Alto | **Alto** | Si se usa XInput para captura, documentar tope estricto de 2 físicos remapeados; evaluar captura por GameInput v4 o HID directo para eliminar el tope en entrada. | Abierto |
| **R-05** | Deuda técnica y seguridad de `ViGEmBus 1.21.442.0` (EOL, pre-`1.22.0`). | Media | Alto | **Alto** | No basar la arquitectura a largo plazo exclusivamente en ViGEmBus sin abstracción `IVirtualGamepadSink`; priorizar PoC de VIIPER+`usbip-win2` directa (sin DS4Windows Nexus). | Abierto |
| **R-06** | Incompatibilidad de HidHide / virtualización con apps Xbox, UWP/MSIX, Game Bar y `GameInputRedistService`. | Media | Alto | **Alto** | Ejecutar matriz de pruebas real en Sprint 1 (Win32 XInput, DirectInput, juego Xbox/Store, Game Bar) antes de prometer soporte. | Abierto |
| **R-07** | Copyleft `GPL-3.0` de VIIPER si se enlaza `libVIIPER` o redistribuye indebidamente; acoplamiento frágil por CLI. | Media | Medio-Alto | **Medio-Alto** | Usar exclusivamente integración por TCP loopback (cliente MIT) o aislar proceso separado bajo revisión legal; nunca depender de DS4Windows Nexus. | Abierto |
| **R-08** | Latencia/jitter por `Start-Sleep 16`, overhead TCP en VIIPER o GC pauses en .NET 10. | Media | Medio | **Medio** | Benchmarks comparativos con `Stopwatch` (P50/P95/P99) y arquitectura *zero-allocation* en hot path. | Abierto |
| **R-09** | Interferencia de drivers virtuales preexistentes (`xdc06hidd`/Remap Union, `sdvhid`, `logi_joy_bus_enum`). | Media | Medio | **Medio** | Excluir sus enumeradores raíz en el clasificador PnP; no modificarlos ni asumir que están apagados en el equipo de usuario final. | Abierto |
| **R-10** | Posible detección por sistemas anti-cheat en títulos competitivos. | Media | Medio-Alto | **Medio-Alto** | Documentar limitación en términos de uso; no implementar técnicas de evasión. | Abierto |

---

## 7. Criterios de evaluación (`PASS` / `FAIL` / `INCONCLUSIVE`)

| # | Criterio auditado | Resultado | Fundamento |
| --- | --- | --- | --- |
| **C-01** | Entorno base Windows 11 x64 (`26300`) + .NET 10 (`10.0.404`) disponible | **`PASS`** | Verificado localmente (`[EMPÍRICO-LOCAL]`). |
| **C-02** | Captura básica independiente de 2 mandos físicos vía XInput (`0–255` en gatillos) | **`PASS`** | Reportado con `1011` muestras válidas (`[EMPÍRICO-SUMINISTRADO]`). No equivale a validar captura productiva. |
| **C-03** | Identificación persistente de mandos físicos ante cambio de puerto o reconexión | **`FAIL`** | `Detect-Gamepads.ps1` y `Test-XInput.ps1` no implementan claves persistentes; un mando no tiene serial USB (cambiando `InstanceId` de `&2` a `&7`) y el otro tiene serial sospechoso `000000000001`. |
| **C-04** | Diferenciación fiable entre dispositivos físicos y virtuales | **`FAIL`** | En el diseño actual no está implementada; además se probó que `VID_045E&PID_028E` colisiona con nodos virtuales (`ROOT\SYSTEM\0004`). Se requiere filtro PnP por ancestro antes de aprobar. |
| **C-05** | Prevención de entradas duplicadas en el host actual | **`FAIL`** | `HidHide` no está instalado y no existe mecanismo alternativo validado. |
| **C-06** | Protección contra bucles de realimentación | **`FAIL`** | Sin clasificador de árbol PnP, sin denylist de virtuales propios y sin watchdog de desconexión/reconexión. |
| **C-07** | Viabilidad y sostenibilidad de `ViGEmBus` como backend único a largo plazo | **`FAIL`** | Proyecto EOL archivado (`2023-11-02`); versión local `1.21.442.0` desactualizada respecto a `1.22.0`. |
| **C-08** | Viabilidad operativa de `VIIPER + usbip-win2` en este host | **`INCONCLUSIVE`** | Emulación no validada; incompatibilidad CLI con DS4Windows Nexus; coexistencia riesgosa de `usbip2_*` y `usbipne_*` en `USBHUB3`. |
| **C-09** | Gestión del límite de 4 dispositivos XInput (`2` físicos + `2` virtuales + `2` BT) | **`INCONCLUSIVE`** | No se ha probado el escenario de 4/4 slots ni la disputa con Bluetooth ni el uso de GameInput/HID para liberar slots en captura. |
| **C-10** | Latencia, jitter y frecuencia real de captura y emisión | **`INCONCLUSIVE`** | Sin benchmarks de extremo a extremo (solo `Start-Sleep -Milliseconds 16` sin instrumentación). |
| **C-11** | Compatibilidad con aplicaciones Xbox / UWP / Game Bar / GameInput | **`INCONCLUSIVE`** | Documentación favorable a nivel de driver estándar, pero cero pruebas empíricas en este host y limitaciones conocidas con HidHide + AppContainer. |
| **C-12** | Postura de seguridad de drivers y dependencias | **`INCONCLUSIVE`** | `ViGEmBus 1.21.442.0` EOL y coexistencia `usbip2_*`/`usbipne_*` elevan el riesgo; falta definición de modelo de privilegios, binding loopback y trazabilidad binaria. |

**Veredicto consolidado Sprint 0:** **`INCONCLUSIVE` (condicionado — NO iniciar implementación productiva de remapeo aún).** Se habilita únicamente pasar a **PoCs acotadas de Sprint 1** para cerrar los `FAIL` (`C-03` a `C-07`) y resolver los `INCONCLUSIVE` (`C-08` a `C-12`).

---

## 8. Recomendaciones arquitectónicas priorizadas

> Todas las recomendaciones se limitan a lineamientos de arquitectura y experimentos de validación; **no se ha implementado código productivo**.

1. **Separar abstracciones desde el diseño (puertos y adaptadores):**
   - `IInputCaptureSource`: permitir comparar `GameInput v4` / `HID directo` / `XInput` sin acoplar el motor de remapeo.
   - `IDeviceIdentityResolver`: clasificar obligatoriamente cada nodo en `Physical`, `VirtualKnown`, `VirtualUnknown` o `Ambiguous` recorriendo `DEVPKEY_Device_Parent` + `LocationPaths` + `EnumeratorName` + `DriverInfPath`. Política **fail-closed**.
   - `IVirtualGamepadSink`: abstraer la salida (`ViGEmBus` temporal solo para línea base de pruebas vs `VIIPER` vía TCP loopback directo) para no quedar rehén de un driver EOL ni de wrappers frágiles como DS4Windows Nexus.
2. **Resolver el conflicto USB/IP antes de probar VIIPER:** El propietario del entorno debe verificar qué aplicación instaló `USBIPNE-WIN` (`usbipne_ude` / `usbipne_filter`) y decidir si mantiene un entorno limpio con un único stack `usbip-win2` antes de emitir juicios de estabilidad. *(Acción manual fuera de la sesión de auditoría.)*
3. **Priorizar integración directa con VIIPER (TCP loopback) frente a DS4Windows Nexus:** Prohibir lanzar ejecutables de terceros mediante flags CLI no versionados; enlazar únicamente a `127.0.0.1`, con protocolo/versión fijada y validación legal de distribución `GPL-3.0`.
4. **No prometer cero duplicados sin PoC real con HidHide (o estrategia equivalente):** Cuando el propietario del entorno autorice instalar `HidHide v1.5.230` (con protocolo seguro de desinstalación), probar explícitamente:
   - Ocultamiento de `USB\...` **y** `HID\...` vía `HidHideCLI.exe`.
   - Comportamiento en cambio de puerto físico (detección y actualización controlada de regla o alerta al usuario).
   - Prueba real en juego Win32 XInput + aplicación Xbox/Store/Game Bar + `GameInput`.
5. **Diseñar la máquina de estados contra bucles y reconexiones:**
   - Neutralizar salida (`buttons=0`, `triggers=0`, `axes=0`) inmediatamente ante desconexión o evento PnP inesperado.
   - Nunca capturar un índice XInput recién aparecido hasta completar su resolución de identidad PnP.
   - Persistir perfiles por clave jerárquica (`Serial validado` → `LocationPaths` → `Etiqueta asignada manualmente por el usuario`), nunca por `dwUserIndex`.
6. **Plan de PoCs de salida (Gates para aprobar arquitectura antes de código productivo):**
   - **Gate A (Identidad):** Desconectar/reconectar ambos mandos e intercambiar puertos 2 y 7; demostrar `0` falsos positivos físico/virtual (incluyendo nodos bajo `ROOT\SYSTEM\0002`, `ROOT\SYSTEM\0004`, `ROOT\USB\0000` y `ROOT\USB\0001`).
   - **Gate B (Emulación):** Crear 2 mandos Xbox 360 virtuales estables durante 30 min (con al menos 5 ciclos de desconexión/reconexión física) y medir latencia P50/P95/P99.
   - **Gate C (Duplicados & Bucles):** Demostrar `0` entradas duplicadas y `0` bucles en un juego Win32 y en una app Xbox/Game Bar/UWP.
   - **Gate D (Slots XInput):** Validar comportamiento con un 3.er mando (Bluetooth o físico) conectado.
   - **Gate E (Seguridad):** Confirmar que no existen sockets fuera de loopback, documentar estrategia frente a `ViGEmBus 1.21.442.0` EOL y verificar ausencia de elevación permanente innecesaria.

---

## 9. Fuentes oficiales y trazabilidad

**Fecha de consulta de todas las fuentes documentales:** `2026-12-22`.

| ID | Fuente / Proyecto | Versión / Estado verificado | Fecha de publicación (si consta) | Tipo | URL |
| --- | --- | --- | --- | --- | --- |
| **F-01** | Microsoft Learn — *XInput and Multiple Controllers* (`XUSER_MAX_COUNT`) | XInput (`xinput1_4.dll` `10.0.26100.9949` en host) | N/D en extracto | `[DOCUMENTAL]` | https://learn.microsoft.com/en-us/windows/win32/xinput/xinput-and-multiple-controllers |
| **F-02** | Microsoft Learn — *GameInput overview* / GDK (`APP_LOCAL_DEVICE_ID`, `IGameInputDevice`, migración desde `GameInputDeviceInfo` en v4) | GameInput v4 (`GameInputRedist.dll 4.0.306.0` en host) | N/D en extracto | `[DOCUMENTAL]` | https://learn.microsoft.com/en-us/gaming/gdk/docs/features/common/input/overviews/input-overview |
| **F-03** | NuGet — `Microsoft.GameInput` | Rama `4.x` (p. ej. `4.1.327`) | Actualizado 2025–2026 | `[DOCUMENTAL]` | https://www.nuget.org/packages/Microsoft.GameInput |
| **F-04** | GitHub — `nefarius/ViGEmBus` (repositorio, licencia BSD-3-Clause, releases `v1.21.442` y `v1.22.0`) | `v1.22.0` final — **Archived / EOL** | `v1.21.442`: `2022-08-30`; `v1.22.0` / archivo: `2023-11-02` | `[DOCUMENTAL]` | https://github.com/nefarius/ViGEmBus |
| **F-05** | Nefarius Documentation — *ViGEm End-of-Life* | EOL oficial (disputa de marca / dominio `updates.vigem.org`) | 2023 | `[DOCUMENTAL]` | https://docs.nefarius.at/projects/ViGEm/End-of-Life/ |
| **F-06** | GitHub — `nefarius/Legacinator` | Utilidad de remediación del updater heredado | N/D en extracto | `[DOCUMENTAL]` | https://github.com/nefarius/Legacinator |
| **F-07** | NuGet — `Nefarius.ViGEm.Client` | `1.21.256` (MIT, **archivado/retirado**) | 2023 | `[DOCUMENTAL]` | https://www.nuget.org/packages/Nefarius.ViGEm.Client |
| **F-08** | GitHub — `nefarius/HidHide` & Releases | `v1.5.230` (MIT) | Activo | `[DOCUMENTAL]` | https://github.com/nefarius/HidHide/releases |
| **F-09** | Nefarius Documentation — *HidHide Documentation & FAQ* (limitaciones XInput/Xbox, desinstalación segura, `HidHideCLI`) | Vigente | Activo | `[DOCUMENTAL]` | https://docs.nefarius.at/projects/HidHide/ |
| **F-10** | GitHub — `Alia5/VIIPER` & Releases | Activo (`GPL-3.0`; cliente TCP `MIT`) | Activo | `[DOCUMENTAL]` | https://github.com/Alia5/VIIPER |
| **F-11** | GitHub — `vadimgrn/usbip-win2` & Releases | Rama `0.9.7.x`–`0.9.8.x` (`BSD-2-Clause`, WHLK) | Activo | `[DOCUMENTAL]` | https://github.com/vadimgrn/usbip-win2/releases |
| **F-12** | GitHub — `cezanne/usbip-win` (antecesor histórico de `usbip-win2`) | Superado por `usbip-win2` | Histórico | `[DOCUMENTAL]` | https://github.com/cezanne/usbip-win |
| **F-13** | GitHub — `hbashton/DS4Windows` & `emucores/DS4WindowsNexus` (referencia de ecosistema VIIPER/USBIP) | Forks comunitarios | Activo | `[DOCUMENTAL]` | https://github.com/emucores/DS4WindowsNexus |
| **F-14** | Inspección local de solo lectura en host (`PADFORGE-IO`) | Win 11 Build `26300`, .NET `10.0.404`, scripts Sprint 0 | `2026-12-22` | `[EMPÍRICO-LOCAL]` | [`Detect-Gamepads.ps1`](file:///c:/Users/YAMI/projects/padforge-io/scripts/Detect-Gamepads.ps1), [`Test-XInput.ps1`](file:///c:/Users/YAMI/projects/padforge-io/scripts/Test-XInput.ps1) |

> **Nota de transparencia sobre URLs:** Las consultas de búsqueda documental se realizaron vía índice web el `2026-12-22`; las URLs anteriores corresponden a las páginas canónicas oficiales de Microsoft Learn, NuGet, GitHub y Nefarius Docs. No se citan CVE formales específicos para `ViGEmBus` por no haberse verificado ninguno en la base consultada. Para `usbipne-win` (`USBIPNE-WIN`, `16.16.1.137`) **no se localizó** un repositorio oficial verificable en GitHub con ese nombre exacto, lo cual queda registrado como brecha de trazabilidad.

---

## 10. Cumplimiento de restricciones y estado de parada

| Restricción | Estado |
| --- | --- |
| No modificar código del implementador | ✅ Respetado (`Detect-Gamepads.ps1` y `Test-XInput.ps1` intactos). |
| No instalar dependencias ni drivers | ✅ Respetado. |
| No modificar el registro de Windows | ✅ Respetado. |
| No modificar reWASD (`xdc06hidd` / Remap Union) | ✅ Respetado (únicamente lectura de metadatos PnP/Authenticode). |
| No realizar commits ni push | ✅ Respetado (el workspace tampoco es un repositorio Git). |
| No asumir compatibilidad sin evidencia | ✅ Respetado (criterios no probados marcados `INCONCLUSIVE` o `FAIL`). |
| Generar exclusivamente `docs/reviews/SPRINT_00_TECHNICAL_REVIEW.md` | ✅ Respetado. |

**Estado:** Investigación de Sprint 0 finalizada. **Detenido a la espera de instrucciones** para auditar las PoCs de cierre de riesgos o la implementación posterior.
