# PADFORGE v1.0.0-beta.1 (Pre-release)

Primera compilación instalable y portable para **Windows 11 x64** (`self-contained win-x64`, sin trimming ni single-file).

> **Aviso importante (Pre-release sin firma digital):** los binarios **no están firmados con certificado Authenticode**. Windows SmartScreen puede mostrar una advertencia. Verifica los hashes en `SHA256SUMS.txt` antes de ejecutar cualquier archivo. **No** desactives SmartScreen ni Windows Defender.

## Artefactos incluidos

- `PADFORGE-Setup-1.0.0-beta.1-x64.exe` (`88.90 MB` / `93,222,495` bytes) — Instalador Inno Setup 6 (español, instala en `C:\Program Files\PADFORGE`, ejecución como usuario estándar `runasoriginaluser`).
- `PADFORGE-Portable-1.0.0-beta.1-x64.zip` (`118.21 MB` / `123,951,500` bytes) — Paquete portable autocontenido.
- `SHA256SUMS.txt` — Hashes SHA-256 de verificación.
- `release-manifest.json` — Metadatos, versiones, tamaños y estado de firma.

## Requisitos externos (no incluidos ni instalados automáticamente)

- **ViGEmBus** (obligatorio para salida virtual Xbox 360): https://github.com/nefarius/ViGEmBus/releases
- **Microsoft GameInput Redist** (recomendado para captura GameInput v4 con LT/RT independientes): https://learn.microsoft.com/en-us/gaming/gdk/
- **HidHide** (opcional para evitar entradas duplicadas): https://github.com/nefarius/HidHide/releases

## Destacados

- Motor determinista desacoplado de WPF con captura GameInput v4 y perfil incluido **Data Frog S80 - eFootball** (`X↔Y`, `A↔B`).
- Logging estructurado JSONL con cola acotada, trazabilidad opcional de remapeo y exportación diagnóstica seudonimizada (`summary.json` + JSONL).
- Instancia única por sesión Windows (`Local\`), cierre ordenado (`UserExit`, `TrayExit`, `SessionEnding`) y propagación real de `StopOperationResult`.
- Diagnóstico de estado huérfano de HidHide, recuperación transaccional/idempotente y protecciones **fail-closed** en instalación, actualización y desinstalación (bloquea si PADFORGE está abierto, existe `isolation-recovery.json`, HidHide está en `--cloak-on` o la consulta falla).
- Datos mutables en `%LOCALAPPDATA%\PADFORGE-IO\` (preservados en actualizaciones y desinstalación).

## Estado y limitaciones

- Validación automatizada: `159/159` pruebas en verde (`0` errores, `0` advertencias).
- Clasificación de aislamiento estricta: la enumeración `RawInput` visible se mantiene como `INCONCLUSIVE`, nunca se convierte artificialmente en `PASS`.
- Pendiente de validación manual en instalación limpia, actualización, desinstalación y Windows 10 x64 22H2+.
