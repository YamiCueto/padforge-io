# Informe Sprint 5.1 — Consistencia de mapeo y portabilidad de configuración

**Fecha:** 23 de diciembre de 2026  
**Referencia base:** commit `4025c9428633deef151191b8f6122f28300cec9e` (`main`)  
**Versión preparada:** `1.0.0-beta.2` (`AssemblyVersion` / `FileVersion`: `1.0.0.0`) — **instalador NO compilado aún**  
**Build Release:** **`0` advertencias, `0` errores** (`PadForge.slnx` + `PadForge.IsolationProbe`)  
**Pruebas automatizadas:** **`173/173` aprobadas (`166` unitarias + `7` de integración)**  
**Comentarios en código (`src/`, `tests/`, `tools/`):** **`ZERO COMMENTS FOUND`**

---

## 1. Fase 0 — Auditoría inicial (solo lectura)

- **Git:** rama `main`, `HEAD = 4025c9428633deef151191b8f6122f28300cec9e`, remoto `origin` (`https://github.com/YamiCueto/padforge-io.git`). Cambios locales previos de Sprint 5.0.1: `installer/PadForge.iss`, `docs/SPRINT_05_0_REPORT.md`, `docs/RELEASE_NOTES_v1.0.0-beta.1.md`.
- **HidHide:** `--cloak-off`, `--inv-off`, lista de dispositivos ocultos vacía, sin `isolation-recovery.json`.
- **Servicios:** `GameInputRedistService` (`Running`), `HidHide` (`Running`), `ViGEmBus` (`Running`), `GameInputSvc` (`Stopped`).
- **Persistencia tras desinstalación:** `%LOCALAPPDATA%\PADFORGE-IO\` conservó intactos `logs\` (incluidos los 3 JSONL del `22/12/2026`) y `profiles\` (incluidos `data-frog-s80-efootball.json` y `state\device-preferences.json`).
- **Línea base:** `0` advertencias, `0` errores, `159/159` pruebas aprobadas.

---

## 2. Resumen de correcciones implementadas

| Fase | Cambio | Evidencia | Estado |
| --- | --- | --- | --- |
| **Fase 1** | Separación explícita de **entrada lógica capturada** vs **etiqueta Nintendo Switch Pro** vs **posición física**. En `MappingInspector`, `SelectedInputDisplayLabel`, `SelectedInputShortSymbol` y `EditorCalloutText` muestran la entrada lógica real (`X → Y`, `Y → X`, `A → B`, `B → A`) junto con `SelectedInputClarificationNote`. | [ControllerLayoutCatalog.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Domain/ControllerLayoutCatalog.cs), [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs), [MappingInspector.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Controls/MappingInspector.xaml) | **PASS** (automatizado) |
| **Fase 1** | **Bug corregido:** `SelectedInputEquivalence` usaba `_selectedLogicalInput` en lugar de **`_selectedTargetInput`**. Ahora muestra la equivalencia PlayStation de la **salida Xbox** seleccionada (p. ej. `X → Y` muestra `Xbox Y = PlayStation Triángulo`) y se actualiza al cambiar destino. | [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs) | **PASS** (automatizado) |
| **Fase 2** | Estado operacional sincronizado en `HomeView`, `ControllersView`, `SettingsView`, `TrayIconService` y `ToggleGameModeCommand`: durante `DIAGNÓSTICO SUPERVISADO` ya no se muestra `ACTIVAR MODO JUEGO`, sino **`Detener diagnóstico supervisado`** y badge ámbar separado de `MODO JUEGO ACTIVO`. `INCONCLUSIVE` nunca se convierte en `PASS`. | [MainViewModel.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/ViewModels/MainViewModel.cs), [HomeView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/HomeView.xaml), [ControllersView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/ControllersView.xaml), [TrayIconService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Services/TrayIconService.cs) | **PASS** (compilación / estático) |
| **Fase 2** | Mandos simulados ahora se presentan como **`"2 mandos simulados"`** en vez de `"2 mandos conectados"`. | [SpanishText.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/SpanishText.cs) | **PASS** (automatizado) |
| **Fase 3** | Importación robusta de perfiles: validación estricta (`256 KB`, JSON objeto, enumeraciones válidas, sin `None`, sin duplicados por entrada, sin path traversal), vista previa, conflicto por `profileId` (`Reemplazar` / `Importar como copia` / `Cancelar`), respaldo `.bak`, **escritura atómica** (`.tmp` + `File.Move`), rollback ante error, bloqueo durante enrutamiento activo y logging JSONL. | [ProfileImportModels.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/ProfileImportModels.cs), [ProfileImportService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/ProfileImportService.cs), [JsonProfileStore.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Infrastructure/Persistence/JsonProfileStore.cs) | **PASS** (automatizado) |
| **Fase 4** | Sección **Copia de seguridad y restauración** en Ajustes (`schemaVersion = 1`): exportar/importar configuración completa y restaurar valores de fábrica con confirmación, identidades físicas opcionales, exclusión de HidHide/recuperación/virtuales/sesiones/logs/rutas absolutas/secretos, respaldo previo y bloqueo durante enrutamiento activo. | [PortableConfigModels.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Models/PortableConfigModels.cs), [ConfigurationPortabilityService.cs](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Application/Services/ConfigurationPortabilityService.cs), [SettingsView.xaml](file:///c:/Users/YAMI/projects/padforge-io/src/PadForge.Desktop/Views/SettingsView.xaml), [CONFIGURATION_SCHEMA.md](file:///c:/Users/YAMI/projects/padforge-io/docs/CONFIGURATION_SCHEMA.md) | **PASS** (automatizado) |
| **Fase 5** | Suite ampliada: `159` pruebas previas intactas + `14` nuevas en [Sprint51MappingAndPortabilityTests.cs](file:///c:/Users/YAMI/projects/padforge-io/tests/PadForge.UnitTests/Sprint51MappingAndPortabilityTests.cs). | `173/173` aprobadas | **PASS** |
| **Fase 7** | Preparación `1.0.0-beta.2` en `Directory.Build.props`, scripts `Publish-Release.ps1`/`Build-Installer.ps1` y aviso de licencias en texto plano (`THIRD-PARTY-NOTICES.txt`) para evitar Markdown crudo en el asistente Inno Setup. **Instalador NO generado aún** a la espera de pruebas manuales. | [Directory.Build.props](file:///c:/Users/YAMI/projects/padforge-io/Directory.Build.props), [THIRD-PARTY-NOTICES.txt](file:///c:/Users/YAMI/projects/padforge-io/THIRD-PARTY-NOTICES.txt), [PadForge.iss](file:///c:/Users/YAMI/projects/padforge-io/installer/PadForge.iss) | **PASS** (preparado) |

---

## 3. Nota sobre el perfil `data-frog-s80-efootball.json`

Se preservó intacto sin alterar el motor ni el perfil. La evidencia real de `RemapTrace` del `22/12/2026` ya confirmó que los DATA FROG S80 reportan las letras Xbox directamente (`IN=[X] -> OUT=[Y]`, `IN=[Y] -> OUT=[X]`, `IN=[A] -> OUT=[B]`, `IN=[B] -> OUT=[A]`). La confusión visual provenía de que el inspector mostraba la etiqueta de carcasa Nintendo en vez de la entrada lógica capturada y mostraba la equivalencia PlayStation de la *entrada* en lugar de la *salida*.

---

## 4. Matriz de validación manual pendiente (NO declarada PASS)

| Prueba manual | Estado | Requiere intervención humana |
| --- | --- | --- |
| Detección individual de ambos DATA FROG S80 | Pendiente | Sí |
| Pulsación física de `X`, `Y`, `A`, `B` verificando correspondencia visual (`X → Y`, `Y → X`, `A → B`, `B → A`) | Pendiente | Sí |
| Equivalencia PlayStation bajo `Salida Xbox` (ej. `X → Y` muestra `Xbox Y = PlayStation Triángulo`) | Pendiente | Sí |
| Verificación de `RemapTrace` con entradas/salidas reales de ambos mandos | Pendiente | Sí |
| Prueba real dentro de eFootball (2 mandos locales) | Pendiente | Sí |
| Importación de perfil JSON con conflicto (`Reemplazar` / `Copia` / `Cancelar`) | Pendiente | Sí |
| Exportación e importación de copia de seguridad (`schemaVersion = 1`) en Ajustes | Pendiente | Sí |
| Detención de sesión supervisada desde `Inicio`, `Mis mandos` y bandeja | Pendiente | Sí |
| Restauración de HidHide y cierre seguro | Pendiente | Sí |
| Compilación de instalador `1.0.0-beta.2` | En espera de aprobación tras pruebas manuales | Sí |

---

## 5. Riesgos y limitaciones abiertas

- La plantilla visual sigue utilizando las 7 entradas existentes en `ControllerLayoutCatalog` (no se añadió una 8.ª entrada `DataFrogS80` para preservar intacto el contrato de pruebas previas `Layouts.Count == 7` y etiquetas Nintendo de `SwitchPro`); la clarificación se resuelve explícitamente en `MappingInspector` y `GetInputClarificationNote`.
- Los binarios `1.0.0-beta.2` seguirán sin firma digital Authenticode hasta disponer de certificado.
- No se modificaron drivers, registro de Windows, eFootball, ni se ejecutaron commits, push, tags o GitHub Releases.
