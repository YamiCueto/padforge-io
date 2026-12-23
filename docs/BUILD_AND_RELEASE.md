# Guía de compilación y release — PADFORGE

## Versionado centralizado

La versión se define en [Directory.Build.props](file:///c:/Users/YAMI/projects/padforge-io/Directory.Build.props):

- `Version`: `1.0.0-beta.1`
- `AssemblyVersion` / `FileVersion`: `1.0.0.0`
- `InformationalVersion`: `1.0.0-beta.1`

## 1. Compilar y probar

```powershell
dotnet build PadForge.slnx --configuration Release
dotnet build tools/PadForge.IsolationProbe/PadForge.IsolationProbe.csproj --configuration Release
dotnet test PadForge.slnx --configuration Release --no-build
```

## 2. Publicar fuera del repositorio (self-contained `win-x64`)

```powershell
.\scripts\Publish-Release.ps1 -Version "1.0.0-beta.1" -CreatePortableZip
```

Por defecto publica en `%TEMP%\padforge-release-1.0.0-beta.1\publish\win-x64` y deposita artefactos (`PADFORGE-Portable-1.0.0-beta.1-x64.zip`, `SHA256SUMS.txt` y `release-manifest.json`) en `%TEMP%\padforge-release-1.0.0-beta.1\artifacts`.

El script:
- Publica sin trimming (`PublishTrimmed=false`) y sin single-file (`PublishSingleFile=false`).
- Incluye `seed-profiles\` **sin** `simulated-default.json` ni `profiles\state\device-preferences.json`.
- Incluye `THIRD-PARTY-NOTICES.md` e `INSTALLATION.md`.
- Verifica automáticamente que no existan archivos privados, logs, tests ni registros de recuperación en la salida.

## 3. Compilar el instalador Inno Setup

Requiere **Inno Setup 6** (`ISCC.exe`, p. ej. `6.7.3`):

```powershell
.\scripts\Build-Installer.ps1 -Version "1.0.0-beta.1"
```

Genera `PADFORGE-Setup-1.0.0-beta.1-x64.exe` y actualiza `SHA256SUMS.txt` y `release-manifest.json`.
*(No firma el ejecutable automáticamente; `authenticodeSigned: false` en el manifiesto.)*
