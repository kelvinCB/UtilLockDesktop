# UtilLock para Windows

Bloqueador personal de sitios y palabras clave para Windows 11. Proyecto de prueba, sin servidor
y sin cuentas. Es independiente de la app Android.

## Descargar e instalar

1. Baja el instalador desde [la última versión](https://github.com/kelvinCB/UtilLockDesktop/releases/latest).
2. Ábrelo y sigue el asistente. Trae .NET incluido, no hace falta instalar nada más.
3. Si Windows dice «Windows protegió su PC» (el instalador no está firmado): **Más información › Ejecutar de todas formas**.

Es gratis. Al instalar se aceptan los [términos y condiciones](installer/terminos.txt).

## Usar

1. Abre **UtilLock** desde el acceso directo del Escritorio.
2. Edita las palabras clave y los sitios.
3. Pulsa **Activar** y acepta el permiso de administrador de Windows.

Las palabras clave se muestran ocultas (••••••); el botón del ojo las enseña. El aviso de bloqueo
tampoco las escribe. En `config.json` siguen en texto normal.

Mientras está activada, cerrar la ventana solo la esconde junto al reloj. Si cambias las listas,
pulsa **Aplicar cambios al sistema** para actualizar hosts y políticas (la vigilancia se actualiza sola).

Uli, el erizo, se anima dentro de la ventana (salta, baila, guiña, se pone gafas…); haz clic para
ver la siguiente gracia. Al bloquear algo, además de cerrar la pestaña, sale encima un cartel
«¡No esta vez!» con Uli riéndose; se quita solo o con un clic.

## Alarma de push-ups

Si caes en una palabra prohibida (o en un sitio de la lista de adultos incluida) suena una alarma
fuerte, igual que en la app de Android: sube el volumen al máximo (al 50 % con auriculares) y lo
devuelve a como estaba al apagarla. Se apaga sola a los 15 minutos. **Probar alarma** la enciende
sin necesidad de bloquear nada.

**Haz 5 push-ups** abre el contador. Necesita una cámara; sirve el móvil (*Configuración › Bluetooth y
dispositivos › Dispositivos móviles › Administrar dispositivos*, activando su uso como cámara). La
alarma calla mientras la cámara ve a una persona y se apaga al completar las 5. Las imágenes se
analizan en el equipo con MediaPipe (incluido en `Camera/vendor`), sin guardarlas ni enviarlas.

Con la protección activada, **desactivarla, salir o quitar palabras, sitios o filtros cuesta 100
flexiones**, como en el móvil. Mientras la app está en pruebas, el contador tiene un botón «solo
pruebas» que las salta (y el de la alarma la apaga), así que sin cámara no te quedas encerrado.

## Cómo bloquea

| Capa | Qué hace | Permiso |
|---|---|---|
| Vigilancia | Lee la barra de direcciones de cada navegador (UI Automation) y cierra la pestaña si la dirección o la búsqueda contiene una palabra o sitio. Si no puede leer la barra, mira el título de la ventana. | Usuario |
| Archivo hosts | Los sitios (y `www.`, `m.`) dejan de resolverse en todo el equipo. | Administrador |
| Políticas de navegador | `URLBlocklist` en Chrome, Edge y Brave (incluye subdominios e incógnito); `WebsiteFilter` en Firefox si está instalado. | Administrador |
| DNS familiar (opcional, apagado) | Cambia el DNS de los adaptadores a Cloudflare 1.1.1.3, que filtra adultos no listados. Tus consultas DNS van a Cloudflare. | Administrador |

No se usa extensión de navegador: habría que instalarla a mano en cada uno, se puede apagar y no
corre en incógnito por defecto. La vigilancia cubre las palabras sin instalar nada en el navegador.

## Qué cubre y qué no

Vigilancia probada en Chrome, Edge, Brave y Opera. Firefox está contemplado pero **no probado**
(no está instalado en este equipo).

No cubre:

- Palabras clave fuera de los navegadores (apps como Discord o Telegram, navegadores integrados
  en otras apps). Ahí solo actúan hosts y DNS.
- Contenido dentro de una página cuya dirección no contiene la palabra (imágenes, miniaturas, textos).
- Sitios para adultos que no estén en la lista ni contengan una palabra, salvo con el DNS familiar.
- VPN (incluida la de Opera), proxies y Tor evitan hosts y DNS. La vigilancia sigue leyendo la barra.
- Navegadores ejecutados como administrador.
- La página puede verse una fracción de segundo antes de cerrarse.

No es infalible contra ti mismo: eres administrador del equipo y puedes desactivarlo, terminar el
proceso, editar hosts o desinstalar la app. Las 100 flexiones son un freno, no una cerradura, y hoy
el botón «solo pruebas» las salta.

## Cuidado con las palabras amplias

Se busca la palabra en cualquier parte de la dirección. `games` bloquea, por ejemplo,
`rockstargames.com`, y también cierra pestañas que ya estaban abiertas.

## Desactivar y desinstalar

- **Desactivar:** botón **Desactivar** (100 flexiones y permiso de administrador). Quita el bloque de hosts,
  las políticas, el DNS y el arranque automático.
- **Desinstalar:** *Configuración › Aplicaciones › UtilLock*. Primero quita el bloqueo del sistema.
  Si la instalaste desde el código, en PowerShell, desde esta carpeta:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Uninstall.ps1
```

Añade `-BorrarConfiguracion` para borrar también tus listas.

## Archivos que usa

| Ruta | Contenido |
|---|---|
| `%LOCALAPPDATA%\Programs\UtilLockDesktop` | La app |
| `%APPDATA%\UtilLockDesktop\config.json` | Tus listas |
| `%APPDATA%\UtilLockDesktop\stats.json` | Cuántos bloqueos hubo hoy (solo el número) |
| `%ProgramData%\UtilLockDesktop` | Registro de cambios para revertirlos y copia del hosts original |

## Desarrollo

C# / .NET 9 (WPF; Windows Forms solo para el icono junto al reloj), sin paquetes externos. La marca
(colores y Uli, el erizo) es la de la app Android.

`UtilLockDesktop.exe --ui-preview <carpeta>` recorre todas las pantallas con acciones simuladas, sin
tocar Windows, y guarda una captura de cada una y el resultado de las comprobaciones.

```powershell
dotnet run --project tests\UtilLockDesktop.Tests
```

Para instalar desde el código (necesita el SDK de .NET 9):

```powershell
powershell -ExecutionPolicy Bypass -File tools\Install.ps1
```

El instalador lo genera GitHub Actions; al subir una etiqueta `vX.Y.Z` publica la descarga.
