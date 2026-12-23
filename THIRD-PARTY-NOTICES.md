# Avisos de licencias de terceros — PADFORGE v1.0.0-beta.1

Este paquete incluye o utiliza referencias a los siguientes componentes de terceros:

## 1. Componentes incluidos en el paquete de aplicación

### Nefarius.ViGEm.Client (`1.21.256`)
- **Licencia:** MIT License
- **Fuente oficial:** https://www.nuget.org/packages/Nefarius.ViGEm.Client/
- **Uso:** biblioteca administrada .NET para comunicarse con el controlador ViGEmBus (cuando el usuario lo tiene instalado).

```text
MIT License

Copyright (c) Nefarius Software Solutions e.U. and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### .NET 10 Runtime / WPF / Windows Desktop (publicación self-contained `win-x64`)
- **Licencia:** MIT License (.NET Foundation / Microsoft Corporation)
- **Fuente oficial:** https://github.com/dotnet/runtime/blob/main/LICENSE.TXT

## 2. Componentes externos NO redistribuidos por este instalador

PADFORGE **no incluye, instala ni desinstala** ninguno de los siguientes componentes. Deben ser obtenidos directamente por el usuario desde sus fuentes oficiales cuando sean necesarios:

| Componente | Licencia | Obligatorio | Fuente oficial |
| --- | --- | --- | --- |
| **ViGEmBus** | BSD 3-Clause | Obligatorio para salida Xbox 360 virtual | https://github.com/nefarius/ViGEmBus/releases |
| **Microsoft GameInput Redistributable** | Términos de licencia de software Microsoft (SDK/GDK) | Recomendado / obligatorio para captura GameInput v4 | https://learn.microsoft.com/en-us/gaming/gdk/ |
| **HidHide** | MIT License | Opcional (aislamiento contra entradas duplicadas) | https://github.com/nefarius/HidHide/releases |

## 3. Herramienta de compilación del instalador (NO incluida en el paquete final)

### Inno Setup 6 (`6.7.3`)
- **Licencia:** Inno Setup License (permite uso gratuito y redistribución de instaladores creados con la herramienta; para uso comercial los autores solicitan adquirir licencia comercial).
- **Fuente oficial:** https://jrsoftware.org/files/is/license.txt
- **Nota:** **PADFORGE-IO** no incorpora dependencias comerciales en su código ni en sus paquetes NuGet de producción.

## 4. Recursos gráficos de mandos

Las ilustraciones PNG transparentes en `Assets/Controllers/` (`xbox-360.png`, `xbox-series.png`, `dualshock-4.png`, `dualsense.png`, `switch-pro.png`, `generic-usb.png`) forman parte del proyecto PADFORGE-IO y no provienen de recursos extraídos de aplicaciones comerciales.
