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
| Navegador de Casos | Panel izquierdo con un arbol **Caso (CPM) → Pasos** (resultado, conteo). **Clic en un caso = entrar a el** (vista enfocada). **Doble clic o clic derecho -> `Renombrar`** edita el nombre inline (Enter confirma —tambien al hacer clic afuera—, Esc cancela). Bajo cada caso, un nodo **`➕ Agregar paso`** crea otro paso. El boton **`◀` (dentro del panel)** lo oculta; reaparece un `☰ Casos` para mostrarlo. `+ Caso` crea uno; `Lote` crea varios pegando una lista |
| Tablero de sesion | La barra de estado muestra el progreso ISTQB: desglose con color **✓ Pass · ✗ Fail · ⛔ Blocked · ⏭ Skipped · ⏳ Pending** y una barra `casos evaluados / total` |
| Crear casos en lote | `Lote` (header del navegador): pega una lista donde **cada linea sin sangria es un caso** y **con sangria o vineta (`-`, `*`) es un paso**; crea todos los CPM y pasos de una. Quita prefijos tipo `Paso 3:` |
| Importar casos de ALM | En `Lote`, dos vías: **`📄 Importar de Excel (ALM)…`** (lee un `.xlsx` exportado de ALM) o **`🔌 Importar de ALM (Test ID)…`** (lee directo de ALM por Test ID llamando a la utilidad `fetch_test`). Ambas traen pasos + **resultado esperado** y arman la **HU / Referencia** del caso. Vuelca al cuadro para revisar y **Crear**. La carpeta de las utilidades de ALM se configura en `Configuración`; las utilidades resuelven red+sesión, así QAHub no guarda credenciales |
| Caso "Sin CPM" (generales) | Las evidencias sin caso aparecen como un caso mas ("Sin CPM"). Renombrarlo (doble clic o clic derecho) lo **convierte en un CPM real** y arrastra ahi las evidencias generales |
| Vista enfocada de un caso | Al **entrar a un caso** (clic en el navegador) la zona central muestra **solo ese caso**, con un encabezado: `← Volver a todos`, nombre + resultado, `●  Capturando aqui`, y acciones `+ Captura` / `+ Paso` / `⋮`. Asi queda claro a que CPM va cada captura. `← Volver a todos` regresa al overview (todos los casos) |
| Navegador de Captura Rapida | Ícono 📷 del **riel izquierdo**: abre una **píldora flotante** (siempre encima, arrastrable, **reducible** con el botón expandir/reducir). Compacta: cámara + `‹`/`›` para recorrer pasos (ida y vuelta) + cerrar. Expandida: selector de caso, **Pegar / + Paso / Renombrar / Word / PDF** y miniaturas (clic = ver grande; `⋮` al pasar el mouse = Ver grande / Copiar / Anotar / Eliminar). Espeja el caso/paso con la ventana grande y se actualiza solo |
| Acciones del caso (⋮) | En el encabezado del caso enfocado, el menu `⋮` reune: **Resultado** (Pass/Fail/Blocked/Skipped/Sin evaluar), **HU / Referencia**, **Renombrar**, **+ Captura**, **+ Paso**, **Exportar Word/PDF** y **Abrir carpeta** |
| Breadcrumb (drill-in) | La barra de captura muestra `Todos los casos › Caso › Paso`: indica donde estas y a que nivel se asignan las nuevas capturas. Los segmentos anteriores son **clickeables** para subir de nivel |
| Barra de estado | Pie de ventana: `Listo · C# · WPF · Integridad: HMAC+DPAPI · CPM activo · N casos · M evidencias` + tablero ISTQB |
| Resultado del caso (ISTQB) | Cada CPM tiene un resultado **Pass / Fail / Blocked / Skipped / Sin evaluar** (pastilla en el header; menu `⋮` -> `Resultado`). Sale en el reporte. Es un eje **distinto** de la integridad del archivo/registro, que usa `Pendiente`/`OK`/… (por eso el resultado dice "Sin evaluar", para no confundir los dos "pendientes") |
| HU / Referencia por caso | Menu `⋮` -> `HU / Referencia…`: vincula cada CPM a su historia/requerimiento; sale en el reporte |
| Detalle tecnico (automatizacion) | Campo monoespaciado en la vista previa para pegar el locator (XPath/CSS) o el codigo que fallo; sale en el reporte |
| Censurar datos sensibles | En `Anotar`, herramienta `Censurar`: caja negra opaca irreversible. Con `Anotar al capturar`, el dato sensible nunca se guarda ni se hashea |
| Trabajar con varios CPM | `+ Caso` crea uno y `Lote` crea varios (navegador izquierdo). **Entrar a un caso** (clic) lo deja activo y enfocado: las proximas capturas van ahi. **Doble clic o clic derecho -> `Renombrar`** |
| Pasos dentro del CPM | Se crean con el nodo **`➕ Agregar paso`** del caso o con **`+ Paso`** del encabezado del caso enfocado; al entrar a un paso, las capturas van ahi. El reporte secciona cada CPM por paso. **Doble clic en el nombre del paso** (en el navegador) lo renombra |
| Ver grande (lightbox) | Clic derecho -> `Ver grande` abre la imagen a tamano completo dentro de la app. **Rueda del mouse = acercar/alejar**; clic alterna 100%/ajustar; Esc cierra. Doble clic en la miniatura abre el editor de anotacion |
| Buscar / filtrar | Cuadro `🔎` en la barra superior: filtra la galeria por nota, CPM, paso, estado, tipo o # |
| Shell de la app | **Barra superior oscura** propia (sin el título nativo de Windows): `☰` muestra/oculta el navegador, título **QAHub**, y a la derecha **Exportar** (Word/PDF), **Más** (Verificar todo · Abrir carpeta · Carátula… · Mostrar eliminadas · Cerrar sesión), **⚙️ Configuración** (único) y los botones de ventana. A la izquierda, un **riel de íconos** (inicio/ver todo, captura rápida, ayuda). Esquinas de ventana redondeadas (Win11). Iconografía Segoe MDL2 |
| Tema claro/oscuro y diseño | UI **flat moderna** (bordes redondeados, hover/foco con acento, scrollbars finas, menús con sombra) via `Styles/ModernControls.xaml`. `Configuracion` -> `Tema oscuro` alterna claro/oscuro. No afecta el reporte exportado |
| Acciones sobre evidencias | **Clic derecho** sobre una fila (o varias con Ctrl/Shift, `Ctrl+A` = todas): Ver grande, Abrir, Anotar, Recapturar, Mover a CPM, Mover a paso, Eliminar/Restaurar, Copiar imagen, Copiar SHA-256, Verificar |
| Seleccion multiple | `Ctrl`+clic agrega/quita; `Shift`+clic rango; `Ctrl+A` todas. `Mover a CPM/paso`, `Eliminar` y `Verificar` aplican a toda la seleccion |
| Mover entre CPM/pasos | Clic derecho -> `Mover a CPM` / `Mover a paso`, o **arrastrar** la miniatura y soltarla sobre una evidencia del CPM/paso destino |
| Reordenar evidencias | Arrastrar la miniatura dentro de su misma seccion; se reacomoda en vivo y el orden se persiste |
| Eliminar evidencia | Clic derecho -> `Eliminar` (borrado logico: sale del reporte y de la lista, pero archivo y registro se conservan); `Mostrar eliminadas` la vuelve visible y restaurable |
| Anotar (flechas, formas, texto) | Doble clic en la miniatura o clic derecho -> `Anotar`: editor integrado con flechas, rectangulos, elipses y **texto** de varios colores y grosores, con deshacer y **zoom** (botones `−`/`%`/`+` o `Ctrl`+rueda). Al `Guardar como nueva evidencia` la imagen anotada **reemplaza** a la original (la original queda oculta y recuperable con `Mostrar eliminadas`). Tambien `Recortar y anotar (Windows)` desde el menu de captura |
| Vista previa | Panel derecho que **aparece solo al seleccionar una evidencia** (si no hay selección, la galería ocupa todo el ancho). Redimensionable arrastrando el divisor |
| Verificar | Clic derecho -> `Verificar` (la/las seleccionada/s) o boton `Verificar todo`: recalculan el SHA-256 de cada PNG y revalidan el HMAC + cadena de cada registro de la base, y muestran un resumen |
| Ver sesion/evidencias | Doble click en el icono de bandeja |
| Editar atajos | Bandeja o ventana de sesion -> `Configuracion` |
| Recapturar | Clic derecho -> `Recapturar`. Si era una region, ofrece recapturar automaticamente la misma region exacta (coordenadas guardadas) o seleccionar una nueva |
| Exportar reporte | Botón **Exportar** de la barra superior -> `Word` o `PDF`: se elige que CPMs incluir y sale un solo documento seccionado por CPM y paso |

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
    flechas, rectangulos, elipses, texto y censura de varios colores/grosores
    con deshacer y zoom (`Ctrl`+rueda o botones `−`/`%`/`+`), sin depender de
    apps externas. Al guardar, la imagen anotada **reemplaza** a la original:
    esta se oculta con borrado logico (recuperable con `Mostrar eliminadas`),
    nunca se borra el archivo fisico ni se rompe la cadena.
  - *Anotar al capturar (estilo ALM):* con la opcion `Anotar al capturar`
    activada en `Configuracion` (por defecto, on), capturar abre el editor sobre
    la imagen recien congelada: dibujas y al guardar queda la evidencia; si
    cancelas, no se guarda nada. Aplica tanto a los botones de captura de la
    ventana como al hotkey de region (`Ctrl+Shift+F10`). La captura full-screen
    por hotkey (`Ctrl+Shift+F9`) sigue siendo 100% ciega (nunca abre UI).

### Caratula del reporte

El boton `Caratula…` (junto a `Configuracion`) edita los campos nombre/valor de
la portada del Word/PDF (p. ej. Proyecto, QA, Legajo, Ambiente). Se guardan por
sesion (`session_fields`), salen en la portada de ambos formatos y quedan
trazados en el manifest. El boton muestra entre parentesis cuantos hay cargados.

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
- `Anotar` (editor integrado, Recortes de Windows o anotar-al-capturar) registra una nueva evidencia con SHA-256 propio. Desde el editor integrado, al guardar la anotada **reemplaza** a la original: esta se oculta con borrado logico (`is_deleted`, recuperable con `Mostrar eliminadas`); el archivo y el registro originales se conservan y la cadena no se rompe.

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
- campos de sesion (QA/Legajo) en caratula del docx y en el manifest;
- parser de casos en lote (separa casos/pasos por sangria y vineta, quita prefijos `Paso N:`);
- importador de ALM (lee un `.xlsx` con shared strings y mapea Nombre Test/Description a casos/pasos).

El runner devuelve exit code `1` si falla algun test. **CI** (`.github/workflows/ci.yml`)
corre build + esta suite en `windows-latest` en cada push/PR a `main`. El
`.editorconfig` fija el estilo (Allman, namespaces file-scoped, `_camelCase` privado).

## Checklist de aceptacion del Pilar 1

1. [ ] La app arranca abriendo la ventana de sesion (y deja el icono en la bandeja); cerrar la ventana no mata el proceso.
2. [ ] Con foco en otra aplicacion, `Ctrl+Shift+F9` captura sin robar foco.
3. [ ] `Ctrl+Shift+F10` congela pantalla; el overlay no aparece en la captura.
4. [ ] En multi-monitor con escalado mixto, la region seleccionada coincide.
5. [ ] La marca de agua muestra usuario, maquina y timestamp correcto.
6. [ ] El hash registrado coincide con `Get-FileHash <png> -Algorithm SHA256`.
7. [ ] `Verificar todo` detecta archivos faltantes o modificados.
8. [ ] Una evidencia eliminada no sale en el Word, pero queda trazada en SQLite/manifest y se puede restaurar.
9. [ ] Recapturar crea una nueva evidencia vinculada a la original.
10. [ ] `Anotar` y guardar crea una copia anotada con hash propio y oculta la original (reemplazo por borrado logico); `Mostrar eliminadas` recupera la original y la cadena sigue intacta.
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
29. [ ] Doble clic **o clic derecho -> `Renombrar`** en el nombre de un caso o paso lo renombra inline (Enter confirma, Esc cancela) y el cambio persiste.
30. [ ] Seleccionar un caso/paso en el navegador lo deja activo (las proximas capturas caen ahi), lo expande y el breadcrumb refleja `Todos los casos › Caso › Paso`; clic en un segmento anterior sube de nivel.
31. [ ] La rueda del mouse acerca/aleja en `Ver grande`; en el editor de `Anotar`, `Ctrl`+rueda o los botones `−`/`%`/`+` hacen zoom y el guardado conserva la resolucion 1:1.
32. [ ] Renombrar el caso "Sin CPM (generales)" lo convierte en un CPM real y mueve ahi las evidencias generales, sin romper la cadena.
33. [ ] El boton `◀` (dentro del navegador) lo oculta y aparece `☰ Casos` para volver a mostrarlo, conservando el ancho.
34. [ ] La barra de estado muestra el desglose ISTQB con color y la barra de progreso `evaluados/total`, y se actualiza al cambiar un resultado.
35. [ ] `Lote` crea varios casos y pasos desde una lista pegada (sangria/vineta = paso) y muestra el preview de cuantos se crearan antes de confirmar.
36. [ ] `Caratula…` edita los campos de portada, los persiste por sesion y salen en Word/PDF; el boton muestra el conteo.
37. [ ] El workflow de CI corre build + las pruebas en cada push/PR a `main` y falla si algun test falla.
38. [ ] Entrar a un caso muestra solo ese caso con su encabezado (`← Volver`, `●  Capturando aqui`, `+ Captura/+ Paso/⋮`); `← Volver a todos` regresa al overview y permite re-entrar al mismo caso.
39. [ ] El menu `⋮` del caso enfocado incluye Resultado, HU/Referencia, Renombrar, + Captura, + Paso y **Exportar Word/PDF**.
40. [ ] Bajo cada caso aparece `➕ Agregar paso` al final; al usarlo se crea un paso y se entra a el. Mover la ultima evidencia de un paso NO borra el paso.
41. [ ] El resultado del caso usa "Sin evaluar" (no "Pending"), distinto del estado de integridad "Pendiente".
42. [ ] Los divisores (navegador y vista previa) tienen topes: ningun panel se puede arrastrar hasta colapsar a 0.
43. [ ] `⚡ Captura rapida` abre un panel flotante (Topmost) que elige caso, navega pasos con `‹`/`›`, agrega/renombra paso, captura/pega en el paso actual y exporta Word/PDF; el panel no aparece en la captura de region y el conteo/miniaturas se actualizan al instante.
44. [ ] En el panel flotante, cada miniatura abre en grande al hacer clic y muestra un `⋮` al pasar el mouse con Ver grande / Copiar imagen / Anotar / Eliminar; al exportar/anotar/abrir, los dialogos quedan por delante del panel.
45. [ ] La UI se ve moderna y plana (botones/inputs/combos redondeados, hover con acento, scrollbars finas, menús/tooltips con sombra) tanto en claro como en oscuro.
46. [ ] La ventana tiene barra superior oscura propia (☰, QAHub, 🔔/⚙️ y botones min/max/cerrar) y un riel de íconos a la izquierda; se puede arrastrar, maximizar (sin tapar la barra de tareas) y cerrar.

- Firma de codigo e instalador per-user corporativo.
- Icono `.ico` corporativo embebido.
- Migracion de captura GDI a `Windows.Graphics.Capture` si las apps bajo prueba lo requieren.
- Historial avanzado de sesiones con busqueda/filtros.
- CI ya corre build + pruebas (`.github/workflows/ci.yml`); falta sumar publicacion reproducible/firmada.
- Seguir descomponiendo `SessionWindow` (god-class): ya se separaron el navegador (`SessionWindow.Navigator.cs`) y la vista enfocada (`SessionWindow.Focus.cs`); quedan captura, export y galeria como candidatos a partials/VM.
- Importar casos en lote desde Excel/CSV o directamente desde ALM (hoy se pegan como texto).
- Proteger tambien la tabla `sessions` y detectar el borrado del ultimo registro de una sesion (p. ej. cabeza de cadena firmada por sesion).
- Integraciones futuras: ServiceNow (buscador de tarjetas + generacion de casos con IA), ALM (insertar casos), CI/Jenkins.
- Carpeta fisica por CPM (hoy todo vive en la carpeta de sesion; NO se hace porque el `FilePath` esta dentro del HMAC y mover archivos romperia la cadena). El resultado del CPM (Passed/Failed/Blocked/Skipped) ya esta implementado.
- Virtualizacion de la galeria si una sesion llega a cientos de evidencias (hoy sin virtualizar por la agrupacion).
