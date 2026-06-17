# AlmProbe — spike de escritura en el Test Lab de ALM

Proyecto **independiente** (no está en `QAHub.sln`, no afecta el build ni el CI de QAHub).
Sirve para responder **una sola pregunta**, antes de invertir más en la integración:

> ¿Puede una app local **adjuntar un archivo de evidencia a una corrida (Run) del
> Test Lab** de ALM, usando el cliente ALM ya instalado, **sin guardar credenciales**?

Usa **OTA** (Open Test Architecture), la API COM clásica de Quality Center / ALM
(`ProgID: TDApiOle80.TDConnection`), que ya viene registrada cuando está instalado el
cliente ALM (vos tenés 12.50 / 16.01 / 19.00).

## Qué hace (6 pasos, cada uno con ✓/✗)

1. Verifica que OTA esté registrado como COM en este bitness.
2. `InitConnectionEx(url)` — alcanza el servidor `qcbin`.
3. `Login(user, pass)` — **acá pega la política del banco** si OTA está bloqueado.
4. `Connect(domain, project)`.
5. Ubica la `Run` por ID en el Test Lab.
6. Adjunta el archivo a la Run y hace `Post()`.

El paso donde corta es el diagnóstico: te dice si la pared es de red, de
autenticación/política o de permisos.

## Requisitos para una prueba real

- Correrlo en la **VDI** (donde está el cliente ALM y el acceso a la red de ALM).
- Un **Run ID** de prueba existente en Test Lab (ALM → Test Lab → columna *Run ID*).
- Un archivo cualquiera para adjuntar (una captura `.png`, por ejemplo).
- Tu usuario/contraseña de ALM (la contraseña se pide en runtime, **no se guarda**).

## Cómo correrlo

OTA es COM in-proc de **32 bits**, así que el proceso debe ser x86 (ya fijado en el `.csproj`).

### Opción A — `dotnet run` (necesita el runtime .NET Desktop **x86** instalado)

```powershell
dotnet run --project tools/AlmProbe -- --run 123456 --file C:\ruta\evidencia.png
```

### Opción B — exe self-contained x86 (no necesita runtime instalado; ideal para la VDI)

```powershell
dotnet publish tools/AlmProbe -c Release -r win-x86 --self-contained `
  -p:PublishSingleFile=true -o tools/AlmProbe/dist
tools\AlmProbe\dist\AlmProbe.exe --run 123456 --file C:\ruta\evidencia.png
```

Si el paso 1 falla con *class not registered*, OTA puede estar registrado en 64 bits:
recompilá con `-p:PlatformTarget=x64` (Opción A) o `-r win-x64` (Opción B).

## Cómo leer el resultado

- **✓ los 6 pasos** → se puede automatizar la carga a ALM. Camino verde para QAHub.
- **✗ en paso 3 (Login)** → la pared real: el banco bloquea auth por OTA o exige SSO.
  Siguiente intento: REST con token, o pedir un wrapper `attach_evidence.exe` a ALM.
- **✗ en paso 5/6** → conexión OK, pero falta permiso de adjunto o el Run ID es inválido.

## Seguridad

- No persiste credenciales: la contraseña vive solo en memoria durante la corrida.
- No se acepta contraseña por argumento (no queda en el historial ni en la lista de procesos).
- Solo lee el archivo a adjuntar y escribe en la Run indicada por vos. No toca QAHub.
