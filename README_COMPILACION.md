# LendroExplorer 1.0.0

LendroExplorer es un explorador de archivos para Windows 11 (x64) pensado para usarse a diario en lugar del Explorador de Windows, sin reemplazarlo. Tiene pestañas, búsqueda instantánea con índice propio, vista previa, temas y un asistente que lo instala solo para tu usuario. Todo se entrega en un único `LendroExplorer.exe` que no necesita tener .NET instalado.

LendroExplorer nunca sustituye a `explorer.exe`, no escribe en `HKLM`, en `Program Files` ni en la carpeta de Windows, y no cambia asociaciones de archivos. Solo si activas la opción **Usar LendroExplorer como explorador predeterminado**, las carpetas, las unidades y el atajo Win+E se abren en LendroExplorer; se registra solo para tu usuario y se deshace al desactivarla o al desinstalar. Todo lo que borra va a la Papelera de reciclaje salvo que pidas expresamente borrar de forma permanente.

## Requisitos

| Para | Necesitas |
|---|---|
| Usar el programa | Windows 10 2004 (build 19041) o posterior, x64. Recomendado Windows 11 22H2 o posterior para los fondos Mica y Acrílico. |
| Compilarlo | El SDK de .NET 10 (incluye todo lo demás) y conexión a internet la primera vez para descargar los paquetes NuGet. |

## Herramientas y por qué se usan

| Herramienta | Motivo |
|---|---|
| .NET 10 LTS | Versión con soporte largo; permite publicar un ejecutable único autocontenido y compilado de antemano (ReadyToRun) para arrancar rápido. |
| WPF | Interfaz nativa de Windows con aceleración por GPU, enlace de datos y virtualización de listas para carpetas con decenas de miles de archivos. |
| CommunityToolkit.Mvvm | Generadores de código para propiedades y comandos del patrón MVVM, sin reflexión en tiempo de ejecución. |
| Microsoft.Extensions.DependencyInjection | Composición de servicios en un único punto de arranque. |
| Microsoft.Data.Sqlite | Índice de búsqueda global en SQLite con modo WAL y FTS5 con trigramas. |
| xUnit | Pruebas automáticas del núcleo (búsqueda, rutas, agrupación, configuración, instalador). |
| IconForge (incluido en `tools`) | Genera `LendroExplorer.ico` con todas las resoluciones a partir del logotipo vectorial. |

No se usa ninguna biblioteca de interfaz de terceros: los controles, el tema y los iconos de línea están hechos a mano.

## Instalar el SDK de .NET 10

Abre PowerShell o Terminal y ejecuta:

```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
```

Cierra y vuelve a abrir la terminal y comprueba la versión:

```powershell
dotnet --list-sdks
```

Debe aparecer una línea que empiece por `10.`. Si no tienes winget, descarga el instalador desde https://dotnet.microsoft.com/download/dotnet/10.0.

## Compilar

Haz doble clic en `build.bat` o ejecútalo desde una terminal en la carpeta del proyecto:

```powershell
& "E:\Python proyectos\lendroexplorer\build.bat"
```

El script hace, en orden:

1. Comprueba que está instalado el SDK de .NET 10 y, si falta, te dice cómo instalarlo.
2. Restaura los paquetes NuGet.
3. Genera el icono con IconForge.
4. Ejecuta las pruebas. Si alguna falla, se detiene.
5. Publica el ejecutable único en `dist\`.
6. Muestra la ruta y el tamaño del ejecutable.

Si además quieres el zip del código fuente:

```powershell
& "E:\Python proyectos\lendroexplorer\build.bat" zip
```

El zip `LendroExplorer_Source_v1.0.0.zip` se crea en la carpeta del proyecto y no incluye `bin`, `obj`, `dist`, `.vs` ni otros zip.

El resultado queda en:

```
E:\Python proyectos\lendroexplorer\dist\LendroExplorer.exe
```

Es un único archivo autocontenido para Windows x64: puedes copiarlo a cualquier equipo sin instalar .NET.

## Primer arranque: el asistente

La primera vez que abres `LendroExplorer.exe` aparece el asistente de instalación:

1. **Idioma**: español o inglés. Se puede cambiar luego en Configuración.
2. **Diseño**: tema (Nebula, Amethyst Light, Midnight o Mono) con vista previa en vivo, color de acento, fondo (Mica, Acrílico o Sólido), radio de las esquinas, densidad, tamaño de letra y animaciones.
3. **Comportamiento**: carpeta de inicio (Inicio, Este equipo, Descargas o una carpeta propia), vista predeterminada, archivos ocultos, extensiones, agrupación por fecha, confirmación al eliminar y panel de vista previa.
4. **Búsqueda**: carpetas que se indexan (tu carpeta de usuario y las unidades fijas, sin la carpeta de Windows), exclusiones y ritmo de indexación.
5. **Integración** (todo opcional y reversible, solo para tu usuario): acceso directo en el menú Inicio, acceso directo en el escritorio, "Abrir con LendroExplorer" en el menú contextual de carpetas, inicio con Windows, atajo global Ctrl+Alt+E y **explorador predeterminado** (desactivado por defecto).
6. **Resumen**: revisas lo elegido y pulsas Instalar. Al terminar puedes abrirlo directamente.

El botón **Rápido** instala con la configuración recomendada sin pasar por los pasos.

Al instalar se copia el programa a `%LOCALAPPDATA%\Programs\LendroExplorer` y se registra en "Aplicaciones instaladas" de Windows con el editor "Lendro".

## Abrir, reconfigurar y reparar

- Si abres el ejecutable instalado (por ejemplo desde el menú Inicio), se abre el explorador.
- Si abres otra copia, como la de `dist`, aparece la pantalla de mantenimiento con cuatro opciones: **Abrir**, **Reconfigurar**, **Reparar** y **Desinstalar**.
- Si pasas una carpeta como argumento, se abre directamente en esa carpeta. Si LendroExplorer ya está abierto, la carpeta se abre en una pestaña nueva de la ventana existente.

Opciones de línea de comandos:

| Opción | Efecto |
|---|---|
| `"C:\una\carpeta"` | Abre esa carpeta (o el archivo seleccionado dentro de su carpeta). |
| `--setup` | Abre el asistente de instalación. |
| `--reconfigure` | Abre el asistente con tu configuración actual para cambiarla. |
| `--repair` | Vuelve a aplicar todo lo que registra el manifiesto de instalación. |
| `--uninstall` | Abre la desinstalación. |

Reparar vuelve a copiar el ejecutable, regenera los accesos directos, las entradas del registro y la integración elegida, sin tocar tu configuración.

## Desinstalar

Hay tres formas, todas equivalentes:

1. **Configuración de Windows**: Aplicaciones > Aplicaciones instaladas > LendroExplorer > Desinstalar.
2. **Desde LendroExplorer**: Configuración > Acerca de > Desinstalar.
3. **Desde la pantalla de mantenimiento**: abre `dist\LendroExplorer.exe` (o ejecuta `LendroExplorer.exe --uninstall`) y elige Desinstalar.

La desinstalación elimina exactamente lo que se anotó en el manifiesto al instalar: el programa, los accesos directos, las claves del registro de tu usuario, el índice, los registros y los archivos temporales. Puedes marcar **Conservar mi configuración** para mantener tus preferencias si piensas volver a instalarlo. Como el programa no puede borrarse a sí mismo mientras se ejecuta, la última limpieza la termina un proceso en segundo plano unos segundos después de cerrarse.

## Dónde guarda sus datos

| Qué | Dónde |
|---|---|
| Programa | `%LOCALAPPDATA%\Programs\LendroExplorer\LendroExplorer.exe` |
| Configuración | `%APPDATA%\LendroExplorer\config.json` (con versión de esquema y migraciones automáticas) |
| Vista recordada por carpeta | `%APPDATA%\LendroExplorer\folders.json` |
| Sesión (pestañas abiertas) | `%APPDATA%\LendroExplorer\session.json` |
| Índice de búsqueda | `%LOCALAPPDATA%\LendroExplorer\index.db` |
| Registros (5 archivos de 1 MB rotativos) | `%LOCALAPPDATA%\LendroExplorer\logs` (sin instalar: `%TEMP%\LendroExplorer\logs`) |
| Manifiesto de instalación | `HKCU\Software\LendroExplorer` |
| Entrada de "Aplicaciones instaladas" | `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\LendroExplorer` |
| Explorador predeterminado (solo si lo activas) | `HKCU\Software\Classes\Directory\shell`, `HKCU\Software\Classes\Drive\shell` y `HKCU\Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}`; al desactivarlo se restaura lo que había antes |

Si ejecutas el programa sin instalarlo (por ejemplo, abriendo una carpeta con la copia de `dist`), no guarda configuración, sesión ni índice.

## Atajos de teclado

| Atajo | Acción |
|---|---|
| Ctrl+T | Nueva pestaña |
| Ctrl+W, Ctrl+F4 | Cerrar pestaña |
| Ctrl+Tab, Ctrl+Mayús+Tab | Pestaña siguiente / anterior |
| Ctrl+1 … Ctrl+9 | Ir a la pestaña 1 … 9 |
| Ctrl+N | Nueva ventana |
| Alt+Izquierda, Alt+Derecha | Atrás / Adelante (también los botones laterales del ratón) |
| Alt+Arriba, Retroceso | Subir a la carpeta superior |
| F5, Ctrl+R | Actualizar |
| Alt+D, Ctrl+L, F4 | Editar la ruta en la barra de direcciones |
| Ctrl+F, Ctrl+E, F3 | Buscar en la carpeta actual |
| Ctrl+Mayús+F | Búsqueda global |
| Ctrl+K, Ctrl+Mayús+P | Paleta de comandos |
| Ctrl+Coma | Configuración |
| Alt+P | Mostrar u ocultar la vista previa |
| F11 | Pantalla completa |
| Entrar | Abrir |
| Alt+Entrar | Propiedades |
| F2 | Cambiar nombre (selecciona el nombre sin la extensión) |
| Ctrl+Mayús+N | Nueva carpeta |
| Ctrl+X, Ctrl+C, Ctrl+V | Cortar, copiar y pegar (compatible con el Explorador de Windows) |
| Ctrl+Mayús+C | Copiar la ruta |
| Supr, Ctrl+D | Enviar a la Papelera de reciclaje |
| Mayús+Supr | Eliminar permanentemente (pide confirmación con número de elementos y tamaño) |
| Ctrl+Z | Deshacer |
| Ctrl+A | Seleccionar todo |
| Mayús+F10, tecla Menú | Menú contextual |
| Ctrl+Mayús+1 … 7 | Iconos extragrandes, grandes, medianos, pequeños, Lista, Detalles, Mosaicos |
| Ctrl+Rueda del ratón | Acercar o alejar los iconos |
| Escribir letras | Saltar al elemento cuyo nombre empieza así |
| Ctrl+Alt+E | Abrir LendroExplorer desde cualquier sitio (si lo activaste en Integración) |

## Sintaxis de búsqueda

Escribir en el cuadro de búsqueda filtra la carpeta actual al instante, sin distinguir tildes ni mayúsculas, y resalta las coincidencias. Pulsa Entrar o Ctrl+Mayús+F para buscar en todo el índice. Los resultados se ordenan por coincidencia exacta, luego por inicio de nombre, luego por inicio de palabra y por último por coincidencia en medio del nombre, dando más peso a los archivos recientes y a las carpetas.

| Escribe | Encuentra |
|---|---|
| `informe` | Nombres que contienen "informe" (también "Informe", "INFORMÉ"…) |
| `informe final` | Nombres que contienen ambas palabras |
| `"informe final"` | Nombres que contienen la frase exacta |
| `-borrador` | Excluye nombres que contienen "borrador" |
| `*.pdf`, `foto_??.jpg` | Comodines: `*` cualquier texto, `?` un carácter |
| `ext:pdf`, `ext:jpg,png` | Por extensión |
| `type:imagen` | Por tipo: imagen, video, audio, documento, código, comprimido, carpeta |
| `size:>10MB`, `size:<500KB`, `size:1GB..4GB` | Por tamaño |
| `size:grande` | Por categoría de tamaño: vacío, diminuto, pequeño, mediano, grande, enorme, gigantesco |
| `modified:today`, `modified:week`, `modified:month` | Modificados hoy, esta semana o este mes |
| `modified:2026-12`, `modified:2026-12-01..2026-12-15` | Modificados en un mes o en un intervalo |
| `modified:>2026-11` | Modificados después de noviembre de 2026 |
| `in:"C:\Proyectos"` | Solo dentro de esa carpeta |
| `re:^IMG_\d{4}\.jpg$` | Expresión regular sobre el nombre |

Los filtros también aceptan sus nombres en español: `tipo:`, `tamaño:`, `modificado:`, `en:`.

## Estructura del proyecto

```
lendroexplorer\
├── LendroExplorer.sln
├── Directory.Build.props
├── build.bat
├── README_COMPILACION.md
├── src\
│   ├── LendroExplorer\              Aplicación WPF
│   │   ├── App\                     Arranque, composición de servicios y ventanas
│   │   ├── Assets\                  Logotipo e icono
│   │   ├── FileOps\                 Copiar, mover, eliminar y deshacer con IFileOperation
│   │   ├── Localization\            Textos en español e inglés (resx)
│   │   ├── Search\                  Índice SQLite y motor de búsqueda
│   │   ├── Services\                Registro, instancia única, bandeja del sistema
│   │   ├── Settings\                Configuración, sesión y vistas por carpeta
│   │   ├── Setup\                   Instalación, reparación, desinstalación e integración
│   │   ├── Shell\                   Interoperabilidad con el shell de Windows
│   │   ├── Themes\                  Temas, estilos de controles e iconos
│   │   ├── ViewModels\              Lógica de presentación (MVVM)
│   │   └── Views\                   Ventanas y controles
│   └── LendroExplorer.Core\         Lógica sin dependencias de Windows: búsqueda, rutas, agrupación, configuración
├── tests\
│   └── LendroExplorer.Core.Tests\   Pruebas xUnit
├── tools\
│   └── IconForge\                   Generador del icono .ico
└── dist\                            Resultado de la compilación (no se incluye en el zip)
```

## Solución de problemas

**SmartScreen dice "Windows protegió su PC".** El ejecutable no está firmado digitalmente, así que Windows no lo reconoce. Pulsa "Más información" y luego "Ejecutar de todas formas". Solo ocurre la primera vez.

**El antivirus bloquea o pone en cuarentena el ejecutable.** Los ejecutables únicos autocontenidos se extraen parcialmente al arrancar y algunos antivirus desconfían de ellos. Restaura el archivo desde la cuarentena y añade una exclusión para `dist\LendroExplorer.exe` y `%LOCALAPPDATA%\Programs\LendroExplorer`. El código fuente completo está en este proyecto para que puedas revisarlo.

**build.bat dice que no encuentra el SDK.** Instálalo con `winget install --id Microsoft.DotNet.SDK.10 -e`, cierra todas las terminales y vuelve a abrir. Si `dotnet --list-sdks` no muestra ninguna versión 10, comprueba que `C:\Program Files\dotnet` está en la variable PATH.

**Rutas con espacios.** El proyecto vive en `E:\Python proyectos\lendroexplorer`, que contiene un espacio. `build.bat` ya pone comillas en todas las rutas; si escribes tus propios comandos, encierra siempre las rutas entre comillas, por ejemplo `dotnet build "E:\Python proyectos\lendroexplorer\LendroExplorer.sln"`.

**No se puede reemplazar `dist\LendroExplorer.exe`.** Cierra LendroExplorer si lo abriste desde `dist`. Si está activado "Iniciar con Windows", ciérralo desde el icono de la bandeja del sistema.

**Las carpetas ya no se abren después de borrar el programa a mano.** Si tenías activado el explorador predeterminado y borraste la carpeta del programa sin desinstalarlo, Windows sigue intentando abrir las carpetas con él. Desinstala con `dist\LendroExplorer.exe --uninstall` o ejecuta en PowerShell:

```powershell
Remove-ItemProperty -Path 'HKCU:\Software\Classes\Directory\shell','HKCU:\Software\Classes\Drive\shell' -Name '(default)' -ErrorAction SilentlyContinue; Remove-Item -Path 'HKCU:\Software\Classes\Directory\shell\LendroExplorer.Open','HKCU:\Software\Classes\Drive\shell\LendroExplorer.Open','HKCU:\Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}' -Recurse -ErrorAction SilentlyContinue
```

**Algo salió mal.** Revisa los registros en `%LOCALAPPDATA%\LendroExplorer\logs` (o en `%TEMP%\LendroExplorer\logs` si aún no está instalado). Ante cualquier error inesperado, LendroExplorer guarda tus pestañas y muestra un aviso en lugar de cerrarse.

## Licencia

MIT. Copyright (c) 2026 Lendro.

Se concede permiso, de forma gratuita, a cualquier persona que obtenga una copia de este software y de los archivos de documentación asociados, para utilizar el software sin restricción, incluidos sin limitación los derechos de usar, copiar, modificar, fusionar, publicar, distribuir, sublicenciar y vender copias del software, y para permitir lo mismo a las personas a las que se les proporcione, con la condición de incluir el aviso de copyright anterior y este aviso de permiso en todas las copias o partes sustanciales del software.

EL SOFTWARE SE PROPORCIONA "TAL CUAL", SIN GARANTÍA DE NINGÚN TIPO, EXPRESA O IMPLÍCITA, INCLUIDAS, ENTRE OTRAS, LAS GARANTÍAS DE COMERCIABILIDAD, IDONEIDAD PARA UN FIN DETERMINADO Y NO INFRACCIÓN. EN NINGÚN CASO LOS AUTORES O TITULARES DEL COPYRIGHT SERÁN RESPONSABLES DE NINGUNA RECLAMACIÓN, DAÑO U OTRA RESPONSABILIDAD, YA SEA EN UNA ACCIÓN CONTRACTUAL, EXTRACONTRACTUAL O DE OTRO TIPO, QUE SURJA DE O EN RELACIÓN CON EL SOFTWARE O CON SU USO U OTRAS OPERACIONES CON EL SOFTWARE.
