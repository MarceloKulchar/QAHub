# QA Hub - MVP Pilar 1: El Motor Ciego

Aplicacion de escritorio residente en la bandeja del sistema para recolectar
evidencia de pruebas con cadena de integridad auditada. Esta pensada para
entornos bancarios de alta seguridad: sin elevacion, sin trafico de red y con
estado local bajo el perfil del usuario.

## Requisitos

- Windows 10 1809+ o Windows 11
- .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
- Acceso a NuGet o paquetes ya restaurados en el entorno corporativo

## Compilar, probar y ejecutar

```powershell
cd QAHub
dotnet restore
dotnet build -c Release
dotnet run --project tests\QAHub.Tests -c Release
dotnet run --project src\QAHub.Shell -c Release
```

Para generar un ejecutable auto-contenido:

```powershell
dotnet publish src\QAHub.Shell -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

El binario queda en:

```text
src\QAHub.Shell\bin\Release\net8.0-windows\win-x64\publish\QAHub.exe
```

## Uso

| Accion | Como |
|---|---|
| Capturar / importar | Boton `Capturar region` (accion principal) + un menu `▾` con: pantalla completa, region, recortar y anotar con Windows, pegar del portapapeles e importar imagen. La ventana se oculta sola durante la captura. Por hotkey: `Ctrl+Shift+F9` (pantalla) y `Ctrl+Shift+F10` (region) |
| Recortar y anotar con Windows | En el menu de captura: abre la Herramienta de Recortes (seleccion + flechas/lapiz/formas); al copiar (Ctrl+C) y Aceptar, QA Hub registra el recorte como evidencia (watermark + hash + cadena) |
| Pegar del portapapeles | En el menu de captura: registra como evidencia la imagen del portapapeles (p. ej. tras `Win+Shift+S`) |
| Importar imagenes como evidencia | En el menu de captura: `Importar imagen...` (pasan por watermark + hash + cadena HMAC) |
| Vista en tarjetas | La galeria central muestra cada CPM como una tarjeta colapsable con miniaturas; dentro, sub-secciones por paso. Las pastillas de cada miniatura indican estado de archivo y de registro (gris = "Pendiente" hasta verificar) |
| Trabajar con varios CPM | `+ CPM` crea un caso de prueba y lo deja activo; el combo `CPM activo` define a que CPM van las proximas capturas. Clic derecho en el encabezado de una tarjeta -> `Activar este CPM` o `Renombrar CPM` |
| Pasos dentro del CPM | `+ Paso` crea un paso dentro del CPM activo y lo deja activo; el combo `Paso activo` define a que paso van las proximas capturas. El reporte secciona cada CPM por paso. Clic derecho en el sub-encabezado del paso -> `Renombrar paso` |
| Ver grande (lightbox) | Clic derecho -> `Ver grande` abre la imagen a tamano completo dentro de la app (clic alterna 100%/ajustar, Esc cierra). Doble clic en la miniatura abre el editor de anotacion |
| Buscar / filtrar | Cuadro `🔎` en la barra superior: filtra la galeria por nota, CPM, paso, estado, tipo o # |
| Tema claro/oscuro | `Configuracion` -> `Tema oscuro`. No afecta el reporte exportado |
| Acciones sobre evidencias | **Clic derecho** sobre una fila (o varias con Ctrl/Shift, `Ctrl+A` = todas): Ver grande, Abrir, Anotar, Recapturar, Mover a CPM, Mover a paso, Eliminar/Restaurar, Copiar imagen, Copiar SHA-256, Verificar |
| Seleccion multiple | `Ctrl`+clic agrega/quita; `Shift`+clic rango; `Ctrl+A` todas. `Mover a CPM/paso`, `Eliminar` y `Verificar` aplican a toda la seleccion |
| Mover entre CPM/pasos | Clic derecho -> `Mover a CPM` / `Mover a paso`, o **arrastrar** la miniatura y soltarla sobre una evidencia del CPM/paso destino |
| Reordenar evidencias | Arrastrar la miniatura dentro de su misma seccion; se reacomoda en vivo y el orden se persiste |
| Eliminar evidencia | Clic derecho -> `Eliminar` (borrado logico: sale del reporte y de la lista, pero archivo y registro se conservan); `Mostrar eliminadas` la vuelve visible y restaurable |
| Anotar (flechas, formas, texto) | Doble clic en la miniatura o clic derecho -> `Anotar`: editor integrado con flechas, rectangulos, elipses y **texto** de varios colores y grosores, con deshacer. Tambien `Recortar y anotar (Windows)` desde el menu de captura |
| Vista previa | Panel derecho redimensionable: arrastrar el divisor entre la galeria y la vista previa para agrandar la imagen |
| Verificar | Clic derecho -> `Verificar` (la/las seleccionada/s) o boton `Verificar todo`: recalculan el SHA-256 de cada PNG y revalidan el HMAC + cadena de cada registro de la base, y muestran un resumen |
| Ver sesion/evidencias | Doble click en el icono de bandeja |
| Editar atajos | Bandeja o ventana de sesion -> `Configuracion` |
| Recapturar | Clic derecho -> `Recapturar`. Si era una region, ofrece recapturar automaticamente la misma region exacta (coordenadas guardadas) o seleccionar una nueva |
| Exportar reporte | Botones `Exportar Word` o `Exportar PDF`: se elige que CPMs incluir y sale un solo documento seccionado por CPM y paso |

Los datos viven en `%LOCALAPPDATA%\QAHub\`:

- `qahub.db`: SQLite con sesiones y registros de evidencia
- `sessions\session_NNNNNN\`: PNGs marcados y reportes exportados
- `config.json`: atajos configurables
- `integrity.key`: clave HMAC de la cadena de registros, protegida con DPAPI (usuario actual)
- `logs\qahub-yyyyMMdd.log`: eventos y errores locales

Para pruebas automatizadas se puede aislar la raiz con `QAHUB_HOME`.

## CPMs: varios casos de prueba por sesion

Una sesion puede contener varios CPM (casos de prueba). El combo `CPM activo`
de la ventana de sesion define a que CPM se asignan las capturas siguientes,
tanto por hotkey como por boton; recapturas y anotaciones heredan el CPM de su
evidencia origen. Las evidencias sin CPM quedan como "generales".

Al exportar (Word o PDF) sale UN solo documento con toda la sesion, con una
seccion por CPM en orden de creacion y los CPM sin evidencia visibles como
"(Sin evidencias incluidas en este CPM)". La asignacion de CPM es reasignable
por el tester, por eso queda fuera del HMAC del registro (igual que la nota y
la exclusion) y trazada en el manifest.

## Organizar y editar evidencias

- **Reordenar:** se arrastra la fila desde la manija `⠿` a la posicion deseada.
  El orden de presentacion (`sort_order`) se persiste y manda en el reporte.
  Como la cadena HMAC se firma en orden de insercion (`id`), reordenar nunca la
  rompe.
- **Eliminar:** es un borrado logico reversible. La evidencia sale del reporte y
  de la lista, pero el archivo y el registro se conservan: la cadena de
  integridad sigue intacta y el manifest la sigue trazando (`is_deleted`). La
  app nunca hace `DELETE` fisico. `Mostrar eliminadas` las vuelve visibles
  (atenuadas) y permite restaurarlas.
- **Anotar:** hay dos caminos, ambos terminan en el mismo pipeline
  (watermark + SHA-256 + cadena HMAC):
  - *Herramienta de Recortes de Windows* (boton `Recortar y anotar (Windows)`):
    usa la app nativa para seleccionar y dibujar; su salida va al portapapeles
    y QA Hub la registra al volver. Tambien sirve `Win+Shift+S` + `Pegar del
    portapapeles`. La marca de agua y el hash se aplican sobre la imagen YA
    anotada, asi que la evidencia oficial incluye los bocetos.
  - *Editor integrado* (boton `Anotar` sobre una evidencia ya capturada):
    flechas, rectangulos y elipses de varios colores/grosores con deshacer,
    sin depender de apps externas.
  - *Anotar al capturar (estilo ALM):* con la opcion `Anotar al capturar`
    activada en `Configuracion` (por defecto, on), capturar abre el editor sobre
    la imagen recien congelada: dibujas y al guardar queda la evidencia; si
    cancelas, no se guarda nada. Aplica tanto a los botones de captura de la
    ventana como al hotkey de region (`Ctrl+Shift+F10`). La captura full-screen
    por hotkey (`Ctrl+Shift+F9`) sigue siendo 100% ciega (nunca abre UI).

> Nota: "Datos de caratula" (campos nombre/valor de la portada, p. ej. QA/Legajo)
> esta sin interfaz por ahora a pedido del usuario. El modelo de datos
> (`session_fields`) y su salida en Word/PDF/manifest siguen implementados para
> reactivar la UI cuando se decida.

## Exportacion PDF

`Exportar PDF` genera un PDF 1.4 escrito por el propio QA Hub, sin librerias
de terceros (nada nuevo que evaluar por licencia o cadena de suministro). Las
imagenes se embeben SIN perdida (RGB comprimido con Flate), usa las fuentes
base-14 de cualquier visor y comparte estructura y manifest con el Word.

## Cadena de integridad y trazabilidad

Cada captura pasa por este flujo:

```text
PNG crudo -> marca de agua de auditoria -> SHA-256 del PNG final -> archivo -> registro SQLite
```

La marca de agua queda escrita sobre el pixel e incluye usuario/dominio,
maquina y timestamp con zona horaria. La ventana de sesion permite recalcular
el SHA-256 actual del archivo y mostrar estado `OK`, `Alterada`, `Sin archivo`
o `Error`.

Ademas del hash de los archivos, la propia base SQLite queda protegida con una
cadena de HMAC por registro:

- Cada registro de evidencia se firma con HMAC-SHA256 sobre sus campos
  inmutables (archivo, hash, timestamp, usuario, maquina, tipo, origen,
  region) y se encadena al HMAC del registro anterior de su sesion.
- La clave de 256 bits se genera localmente y se guarda protegida con DPAPI
  en alcance de usuario actual (`integrity.key`); nunca hay secretos en texto
  plano ni se requiere elevacion.
- Editar un registro con un editor de SQLite invalida su HMAC (`Alterado`);
  borrar un registro intermedio rompe la cadena del siguiente (`Cadena rota`);
  los registros previos a esta version se reportan como `Sin firma`.
- Limitacion documentada: borrar el ultimo registro de una sesion no es
  detectable solo con la cadena (no hay registro posterior que lo referencie).

La columna `Registro` de la ventana de sesion muestra ese estado por evidencia
y se recalcula con `Verificar todo`.

Las capturas de region guardan ademas sus coordenadas (pixeles fisicos del
escritorio virtual congelado), lo que permite que `Recapturar` repita la misma
region exacta sin volver a seleccionarla. Si cambia la disposicion de
monitores entre capturas, las coordenadas se ajustan por clamp al escritorio
actual.

Las acciones potencialmente destructivas quedan trazadas:

- `Eliminar` es un borrado logico: no borra el archivo ni el registro; solo marca la evidencia como eliminada (`is_deleted`) y la saca del reporte. Reversible con `Mostrar eliminadas`.
- `Recapturar` crea una nueva evidencia vinculada a la original.
- `Anotar` (editor integrado, Recortes de Windows o anotar-al-capturar) registra una nueva evidencia con SHA-256 propio; el original queda intacto.

Al exportar a Word tambien se genera un manifest JSON junto al `.docx`:

```text
Evidencias_<sesion>_<timestamp>.manifest.json
```

Ese manifest (`QAHub.EvidenceManifest.v4`) contiene metadata de sesion, los
campos configurables (`session_fields`), la estructura de CPMs, hashes
esperados, hashes actuales, estado de integridad, exclusiones, eliminaciones
logicas (`is_deleted`), orden de presentacion (`sort_order`), origen de
recapturas/anotaciones, coordenadas de region y los HMAC de la cadena de
registros (un auditor con acceso a la clave puede re-verificarlos fuera de
linea). El export PDF genera el mismo manifest junto al `.pdf`.

## Arquitectura

```text
QAHub.Shell  (WPF)    -> bandeja, settings, hotkeys, overlay, ventana de sesion
QAHub.Engine          -> captura GDI, watermark, exportacion Word y PDF + manifest
QAHub.Core            -> entidades (sesion/CPM/evidencia), interfaces, rutas, SQLite, verificadores
QAHub.Tests           -> runner liviano de pruebas sin framework externo
```

Decisiones relevantes:

- Hotkeys via `RegisterHotKey`, sin hooks de teclado de bajo nivel.
- `asInvoker` en el manifiesto: nunca solicita elevacion.
- Instancia unica con mutex local.
- SQLite con `foreign_keys = ON`, `busy_timeout` y `journal_mode = WAL`.
- Escritura de evidencia con archivo temporal y limpieza si falla el registro.
- Anotacion sobre una copia (editor integrado o Recortes de Windows), nunca sobre el original.
- Open XML SDK para generar Word sin automatizar Office; PDF propio sin dependencias.
- Reorden y eliminacion son mutables (fuera del HMAC); el borrado es logico, sin DELETE fisico.

## Pruebas incluidas

El runner `QAHub.Tests` cubre:

- round-trip de sesiones/evidencias en SQLite;
- exclusion y evidencias derivadas;
- rechazo de evidencia huerfana por foreign keys;
- deteccion de hash OK, alterado y archivo faltante;
- limpieza del PNG final si falla el registro de evidencia;
- generacion de manifest junto al Word (con HMACs, region y CPMs);
- firma y verificacion de la cadena HMAC de registros;
- deteccion de registro editado y de registro borrado en la base;
- registros legados sin firma reportados como tales;
- round-trip de coordenadas de region por el pipeline;
- estabilidad de la clave DPAPI y proteccion en reposo;
- round-trip de CPMs, CPM activo y reasignacion sin romper la cadena;
- Word agrupado por CPM (inspeccion del document.xml);
- estructura valida del PDF generado (header, paginas, imagen, manifest);
- reorden persistente sin romper la cadena;
- borrado logico (oculto por defecto, visible con flag, trazado en manifest) sin romper la cadena;
- campos de sesion (QA/Legajo) en caratula del docx y en el manifest.

## Checklist de aceptacion del Pilar 1

1. [ ] La app arranca solo en bandeja, sin ventana ni entrada en barra de tareas.
2. [ ] Con foco en otra aplicacion, `Ctrl+Shift+F9` captura sin robar foco.
3. [ ] `Ctrl+Shift+F10` congela pantalla; el overlay no aparece en la captura.
4. [ ] En multi-monitor con escalado mixto, la region seleccionada coincide.
5. [ ] La marca de agua muestra usuario, maquina y timestamp correcto.
6. [ ] El hash registrado coincide con `Get-FileHash <png> -Algorithm SHA256`.
7. [ ] `Verificar todo` detecta archivos faltantes o modificados.
8. [ ] Una evidencia eliminada no sale en el Word, pero queda trazada en SQLite/manifest y se puede restaurar.
9. [ ] Recapturar crea una nueva evidencia vinculada a la original.
10. [ ] `Anotar` crea una copia anotada con hash propio, sin tocar el original.
11. [ ] El `.docx` abre en Word sin reparacion y mantiene proporciones.
12. [ ] Se genera manifest JSON junto al Word.
13. [ ] Si otro programa posee el hotkey, la app avisa y sigue operable por bandeja.
14. [ ] Bloquear/desbloquear Windows no mata la app ni los hotkeys.
15. [ ] Editar un registro de `qahub.db` con un editor de SQLite se refleja como `Alterado` en la columna `Registro`; borrar un registro intermedio se refleja como `Cadena rota` en el siguiente.
16. [ ] `Recapturar` sobre una evidencia de region ofrece reusar la region exacta y la nueva evidencia conserva las coordenadas.
17. [ ] Con dos CPM en la sesion, las capturas caen en el CPM activo y el Word/PDF sale en un solo documento seccionado por CPM.
18. [ ] `Capturar pantalla` desde la ventana no incluye la propia ventana en la evidencia.
19. [ ] Una imagen importada queda con watermark, hash propio y revision `Importada`.
20. [ ] El PDF exportado abre en Edge/Acrobat sin reparacion y las imagenes se ven nitidas.
21. [ ] Arrastrar una evidencia por la manija la reordena y el orden persiste y manda en el reporte.
22. [ ] `Eliminar` saca la evidencia del reporte y de la lista; `Mostrar eliminadas` la recupera; el registro no se borra.
23. [ ] `Anotar` permite dibujar flechas/formas de colores y crea una evidencia anotada con hash propio.
24. [ ] `Recortar y anotar (Windows)` abre Recortes; tras copiar, la evidencia registrada incluye los bocetos, con watermark y hash propios.
25. [ ] `Pegar del portapapeles` registra una imagen copiada con `Win+Shift+S`.
26. [ ] Con `Anotar al capturar` activo, `Ctrl+Shift+F10` y los botones de captura abren el editor sobre la imagen congelada; al guardar queda con bocetos; al cancelar no se guarda. `Ctrl+Shift+F9` no abre editor.
27. [ ] Clic derecho sobre una evidencia ofrece todas las acciones; con Ctrl/Shift/Ctrl+A se seleccionan varias y `Mover a CPM`/`Eliminar`/`Verificar` aplican a todas.
28. [ ] El divisor entre la lista y la vista previa permite agrandar la imagen de la vista previa.

## Backlog de endurecimiento

- Firma de codigo e instalador per-user corporativo.
- Icono `.ico` corporativo embebido.
- Migracion de captura GDI a `Windows.Graphics.Capture` si las apps bajo prueba lo requieren.
- Historial avanzado de sesiones con busqueda/filtros.
- CI corporativo con build, runner de pruebas y publicacion reproducible.
- Proteger tambien la tabla `sessions` y detectar el borrado del ultimo registro de una sesion (p. ej. cabeza de cadena firmada por sesion).
- Integraciones futuras: ServiceNow (buscador de tarjetas + generacion de casos con IA), ALM (insertar casos), CI/Jenkins.
- Resultado del CPM (Passed/Failed/Blocked) y carpeta fisica por CPM (hoy todo vive en la carpeta de sesion).
- Virtualizacion de la galeria si una sesion llega a cientos de evidencias (hoy sin virtualizar por la agrupacion).
