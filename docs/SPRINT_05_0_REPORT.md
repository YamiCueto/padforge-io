# Informe Sprint 5.0 — Packaging & Distribution (PADFORGE v1.0.0-beta.1)

**Fecha:** 23 de diciembre de 2026  
**Referencia base:** commit `18a70f065ab07c9b1da76bd3e3f9f8c2f9482f46`  
**Versión publicada:** `1.0.0-beta.1` (`AssemblyVersion` / `FileVersion`: `1.0.0.0`)  
**Firma digital:** **NO firmado con Authenticode** (`authenticodeSigned: false`)

---

## 1. Resumen de resultados por fase

| Fase | Entregable / Criterio | Resultado | Evidencia |
| --- | --- | --- | --- |
| **Fase 0** | Deuda técnica en `ExplicitRestoreBaselineAsync` (no borrar registro si quedan dispositivos, apps o `ChangedCloakState` sin restaurar) y `GetPendingRecoveryAsync` lanzando `TimeoutException` | **PASS** | [DeviceIsolationService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/DeviceIsolationService.cs) + 2 regresiones nuevas en [Sprint43StabilizationTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/Sprint43StabilizationTests.cs) |
| **Fase 1** | Versionado centralizado `1.0.0-beta.1`, icono original, avisos de terceros y scripts reproducibles | **PASS** | [Directory.Build.props](file:///c:/Users/YAMI/projects/padforge-io/Directory.Build.props), `src/PadForge.Desktop/Assets/padforge.ico`, [THIRD-PARTY-NOTICES.md](file:///c:/Users/YAMI/projects/padforge-io/THIRD-PARTY-NOTICES.md), [Publish-Release.ps1](file:///c:/Users/YAMI/projects/padforge-io/scripts/Publish-Release.ps1), [Build-Installer.ps1](file:///c:/Users/YAMI/projects/padforge-io/scripts/Build-Installer.ps1) |
| **Fase 1** | Publicación `self-contained win-x64` (sin trimming ni single-file) fuera del repositorio + smoke test | **PASS** | `%TEMP%\padforge-release-1.0.0-beta.1\publish\win-x64` (`262.87 MB`), `PadForge.Desktop.exe` (`PID=27592`, `Responding=True`, cierre limpio), `PadForge.IsolationProbe.exe` ejecutado standalone |
| **Fase 1** | Exclusión de rutas privadas, `device-preferences.json` y `simulated-default.json` | **PASS** | Escaneo automático limpio (`NO_PRIVATE_PATHS_OR_IDS_IN_SEEDS_OR_DOCS`); 5 perfiles de fábrica limpios copiados a `%LOCALAPPDATA%\PADFORGE-IO\profiles\` |
| **Fase 1** | Paquete portable `.zip`, `SHA256SUMS.txt` y `release-manifest.json` | **PASS** | `PADFORGE-Portable-1.0.0-beta.1-x64.zip` (`123,951,500` bytes), SHA-256 `547f72da2a45216543f48ac5bbb051f15e6e6707b897975423c2600dcb6548bf` |
| **Fase 2** | Script `.iss` mantenible en español con `AppId` estable, detección de ViGEmBus/GameInput/HidHide, bloqueo por proceso activo / recuperación pendiente / `--cloak-on` | **PASS** (script listo) | [PadForge.iss](file:///c:/Users/YAMI/projects/padforge-io/installer/PadForge.iss) |
| **Fase 2** | Compilación de `PADFORGE-Setup-1.0.0-beta.1-x64.exe` (protecciones fail-closed en `InitializeSetup` e `InitializeUninstall`) | **PASS** | `PADFORGE-Setup-1.0.0-beta.1-x64.exe` (`93,222,495` bytes / `88.90 MB`), compilado con Inno Setup `6.7.3` (`32.843 s`), SHA-256 `c2e3f028547a62e1f3d6fb47db91ecd8291aaa6666e1afea507adc700bd0d310`, `AuthenticodeStatus=NotSigned` |
| **Fase 3** | Build `Release` (`0` advertencias, `0` errores) + suite completa + cero comentarios | **PASS** | `159/159` pruebas aprobadas (`152` unitarias + `7` integración), `ZERO COMMENTS FOUND` |

---

## 2. Hallazgos importantes corregidos en Fase 1

- Se detectó que `profiles\simulated-default.json` contenía una ruta física personal (`loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)`). **`Publish-Release.ps1` lo excluye explícitamente**, igual que `profiles\state\device-preferences.json`, e incluye semillas limpias de fábrica (`data-frog-s80-efootball.json`, `predeterminado.json`, `xbox-estandar.json`, `playstation-clasico.json`, `efootball-personalizado.json`) sin modificar los perfiles existentes en el repositorio.

## 3. Verificación oficial de licencias (fuentes consultadas)

- **Inno Setup `6.7.3`:** Inno Setup License (`https://jrsoftware.org/files/is/license.txt`) — uso gratuito open-source; los usuarios comerciales deben adquirir licencia comercial.
- **Nefarius.ViGEm.Client `1.21.256`:** MIT License (`https://www.nuget.org/packages/Nefarius.ViGEm.Client/`).
- **ViGEmBus (externo, no redistribuido):** BSD 3-Clause (`https://github.com/nefarius/ViGEmBus/releases`).
- **HidHide (externo, no redistribuido):** MIT License (`https://github.com/nefarius/HidHide/releases`).
- **Microsoft GameInput Redistributable (externo, no redistribuido):** términos de licencia de software de Microsoft GDK/SDK (`https://learn.microsoft.com/en-us/gaming/gdk/`).

## 4. Artefactos generados localmente

Ubicación: `%TEMP%\padforge-release-1.0.0-beta.1\artifacts\`

| Archivo | Tamaño (bytes) | SHA-256 | Firmado |
| --- | ---: | --- | --- |
| `PADFORGE-Setup-1.0.0-beta.1-x64.exe` | `93222495` | `c2e3f028547a62e1f3d6fb47db91ecd8291aaa6666e1afea507adc700bd0d310` | No |
| `PADFORGE-Portable-1.0.0-beta.1-x64.zip` | `123951500` | `547f72da2a45216543f48ac5bbb051f15e6e6707b897975423c2600dcb6548bf` | No |
| `publish/win-x64/PadForge.Desktop.exe` | `171008` | `aa0896aba550016171f5d2fe4c7dc8dbc6aaad3707a473b8b39fa6954259d521` | No |
| `publish/win-x64/tools/PadForge.IsolationProbe/PadForge.IsolationProbe.exe` | `162816` | `cf8ebb0d91af861bd832e78b1750de90131433248198b7df2c450f97a092d498` | No |
| `SHA256SUMS.txt` | `351` | — | — |
| `release-manifest.json` | `1662` | — | — |

*(Los binarios **no** están firmados con Authenticode; Windows SmartScreen puede mostrar advertencia hasta que se firme con un certificado válido.)*

## 5. Matriz de validación manual pendiente (no declarada PASS)

| Escenario | Estado | Notas |
| --- | --- | --- |
| Instalación limpia en Windows 11 x64 (usuario estándar) | Pendiente | Ejecutar tras compilar `PADFORGE-Setup-1.0.0-beta.1-x64.exe` |
| Actualización sobre versión anterior conservando `%LOCALAPPDATA%\PADFORGE-IO\` | Pendiente | Verificar que perfiles personalizados no se sobrescriben |
| Instalación/actualización bloqueada con PADFORGE abierto | Pendiente | Sin terminación forzada |
| Desinstalación bloqueada con `isolation-recovery.json` pendiente o `--cloak-on` | Pendiente | Protege estado global de HidHide |
| Desinstalación limpia preservando perfiles y drivers externos | Pendiente | Confirmar que ViGEmBus y HidHide siguen intactos |
| Detección con dependencias ausentes (ViGEmBus, GameInput, HidHide) | Pendiente | Validar enlaces oficiales mostrados por el asistente |
| Ejecución desde `Program Files` como usuario estándar (`runasoriginaluser`) | Pendiente | Sin heredar elevación del instalador |
| Aviso SmartScreen con binario sin firmar | Pendiente | Verificar que no se instruye desactivar Defender/SmartScreen |
| Compatibilidad Windows 10 x64 22H2+ | Pendiente | No probado en hardware |

## 6. Documentación adicional y restricciones

- Guías: [INSTALLATION.md](file:///c:/Users/YAMI/projects/padforge-io/docs/INSTALLATION.md), [BUILD_AND_RELEASE.md](file:///c:/Users/YAMI/projects/padforge-io/docs/BUILD_AND_RELEASE.md) y [THIRD-PARTY-NOTICES.md](file:///c:/Users/YAMI/projects/padforge-io/THIRD-PARTY-NOTICES.md).
- Restricciones cumplidas: sin comentarios en código, sin modificar motor ni perfiles funcionales del repositorio, sin modificar drivers/registro/eFootball, sin activar HidHide, sin instalar PADFORGE en este equipo, sin commits/push/tags/GitHub Releases y sin cerrar Gates A–E con simulaciones.

## 7. Comando preparado para GitHub Release (borrador pre-release, NO ejecutado)

Una vez confirmes commit y push de `installer/PadForge.iss`, `docs/SPRINT_05_0_REPORT.md` y `docs/RELEASE_NOTES_v1.0.0-beta.1.md`, sustituye `<COMMIT_OBJETIVO>` por el hash exacto del commit publicado y ejecuta:

```powershell
$art = Join-Path $env:TEMP "padforge-release-1.0.0-beta.1\artifacts"
gh release create v1.0.0-beta.1 `
  (Join-Path $art "PADFORGE-Setup-1.0.0-beta.1-x64.exe") `
  (Join-Path $art "PADFORGE-Portable-1.0.0-beta.1-x64.zip") `
  (Join-Path $art "SHA256SUMS.txt") `
  (Join-Path $art "release-manifest.json") `
  --title "PADFORGE v1.0.0-beta.1" `
  --notes-file "docs/RELEASE_NOTES_v1.0.0-beta.1.md" `
  --target "<COMMIT_OBJETIVO>" `
  --draft `
  --prerelease
```
