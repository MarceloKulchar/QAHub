# Pedido de habilitación: integración QAHub ↔ ALM Test Lab (ejecución + evidencia)

**Para:** Equipo de administración de ALM / Quality Center — Banco Galicia
**De:** [Nombre / Legajo] — QA / Calidad
**Fecha:** 2026-06-16
**Entorno:** `http://alm.bancogalicia.com.ar:8080/qcbin` · Dominio **DEFAULT** · Proyecto **Calidad_2026**

---

## 1. Contexto y qué ya está funcionando

QAHub es una herramienta local de captura de evidencia de pruebas con **integridad criptográfica** (SHA-256 por archivo + cadena HMAC) y registro de resultado por caso y por paso. Ya integra con ALM usando las utilidades que ustedes **ya validaron**:

| Utilidad | Qué hace | Auth |
|---|---|---|
| `fetch_test_v*.exe <test_id>` | Lee los **design steps** de un test (Test Plan) | sesión local, **sin credenciales** |
| `update_test_v*.exe <json>` | Crea / modifica / borra design steps | sesión local, **sin credenciales** |
| `validate_alm_v*.exe` | Valida conectividad / sesión | sesión local |

Salida JSON por stdout, exit `0`=ok / `1`=error. **Estas utilidades ya demuestran que existe un mecanismo de ESCRITURA sancionado hacia ALM en este entorno** (de hecho `update_test` modificó design steps reales sin admin y sin credenciales).

## 2. Qué falta (el pedido concreto)

La evidencia de ejecución y los resultados Pass/Fail **no viven en Test Plan, sino en Test Lab**, en esta jerarquía:

```
Test Set  →  Test Instance (TSTest)  →  Run  →  Run Step
                                         └─────→ Attachments  ← acá va la evidencia
```

Las utilidades actuales **no cubren Test Lab**. Necesito poder, desde QAHub, **registrar el resultado de una corrida y adjuntarle la evidencia**.

Solicito que se extienda el toolchain con utilidades **gemelas** (mismo patrón: sesión local, sin credenciales, JSON por stdout, exit 0/1) **— OPCIÓN A —**, o bien acceso **REST con token — OPCIÓN B —**, lo que al equipo le resulte más simple de aprobar.

---

## 3. OPCIÓN A — Utilidades CLI (preferida: mismo patrón que las actuales)

> **Mínimo indispensable:** A.2 + A.3 (o A.2 + A.4). El resto es deseable.

### A.1 — `fetch_testsets` *(deseable)* — descubrir dónde ejecutar
- **Entrada:** sin argumentos, o `<ruta_de_carpeta>`
- **Salida:**
```json
{ "success": true, "test_sets": [ { "id": "1001", "name": "Regresión Junio", "folder": "Root\\Sprint 12" } ], "message": "" }
```

### A.2 — `fetch_testset <test_set_id>` — instancias ejecutables del set
Permite que QAHub matchee el **Test ID** que ya importa con su **Test Instance** ejecutable.
- **Salida:**
```json
{
  "success": true,
  "test_set_id": "1001",
  "instances": [
    { "test_instance_id": "55001", "test_id": "651356", "test_name": "Login válido", "status": "No Run" }
  ],
  "message": ""
}
```
> `test_instance_id` = `TC_TESTCYCL_ID`. Es la clave que une el caso (Test Plan) con su ejecución (Test Lab).

### A.3 — `create_run <json>` — **núcleo**: crear corrida con resultado, pasos y evidencia
- **Entrada (stdin o archivo):**
```json
{
  "test_instance_id": "55001",
  "run_name": "QAHub 2026-06-16 10:30",
  "status": "Passed",
  "tester": "l1001438",
  "exec_date": "2026-06-16",
  "exec_time": "10:30:00",
  "steps": [
    { "step_order": 1, "name": "Abrir login", "status": "Passed", "expected": "Se ve el formulario", "actual": "OK" },
    { "step_order": 2, "name": "Ingresar credenciales", "status": "Passed", "expected": "Acceso", "actual": "Acceso correcto" }
  ],
  "attachments": [
    { "path": "C:\\...\\paso1.png", "description": "Paso 1 - formulario" },
    { "path": "C:\\...\\paso2.png", "description": "Paso 2 - acceso", "run_step_order": 2 }
  ]
}
```
- **Salida:**
```json
{ "success": true, "run_id": "67890", "step_ids": ["s1","s2"], "attachment_ids": ["a1","a2"], "message": "" }
```

### A.4 — `attach_evidence <json>` — adjuntar a una Run / Run Step existente
Útil si se prefiere desacoplar la creación de la corrida del adjunto.
- **Entrada:**
```json
{ "run_id": "67890", "run_step_id": null, "path": "C:\\...\\evidencia.png", "description": "Evidencia general" }
```
- **Salida:**
```json
{ "success": true, "attachment_id": "a3", "message": "" }
```

### A.5 — `fetch_run <run_id>` *(deseable, verificación)*
Devuelve la corrida con su estado, pasos y adjuntos (para que QAHub confirme lo subido).

---

## 4. OPCIÓN B — REST con token (si prefieren no entregar un .exe)

Misma funcionalidad vía la **REST API de ALM**, siempre que la sesión sea alcanzable desde la VDI con **token / API key** (no cookies de navegador — ya probamos que no se reasignan a un cliente HTTP):

| Acción | Endpoint (sobre `…/qcbin/rest/domains/DEFAULT/projects/Calidad_2026`) |
|---|---|
| Listar test sets | `GET /test-sets` |
| Instancias del set | `GET /test-instances?query={cycle-id[<set_id>]}` |
| Crear corrida | `POST /runs` |
| Actualizar estado/pasos | `PUT /runs/{id}` · `PUT /runs/{id}/run-steps/{stepId}` |
| **Adjuntar evidencia** | `POST /runs/{id}/attachments` (multipart o `Slug` + octet-stream) |
| Adjuntar a un paso | `POST /runs/{id}/run-steps/{stepId}/attachments` |

Lo único que necesito del equipo: **un método de autenticación no interactivo** (API key / Bearer) habilitado para la VDI, y confirmación de que el adjunto por REST está permitido.

---

## 5. Permisos requeridos

La sesión / cuenta técnica que usen las utilidades (o el token) debe tener, en el proyecto **Calidad_2026**, permiso de:

- **Test Lab:** Crear/Modificar **Run** y **Run Step**.
- **Adjuntar archivos** (Add Attachment) a Run / Run Step.
- Lectura de Test Sets y Test Instances.

> Confirmar también la **lista exacta de estados** configurada en el proyecto (es personalizable). QAHub maneja `Passed / Failed / Blocked / Not Completed / No Run`; si difieren, indíquennos los valores válidos y armamos el mapeo.

## 6. Seguridad y cumplimiento (por qué es seguro habilitarlo)

- **Sin credenciales nuevas:** reutiliza el mismo mecanismo de sesión ya sancionado (igual que `fetch_test`/`update_test`). QAHub **no almacena ni transmite credenciales**.
- **Sin elevación:** todo corre con permisos de usuario en la VDI.
- **PII:** la evidencia se **censura (redacción irreversible) antes** de sellarse y de subirse; los datos sensibles no se cargan.
- **Integridad / auditoría:** cada archivo lleva SHA-256 y queda encadenado por HMAC; el objetivo del adjunto es **trazabilidad auditable** de la evidencia de prueba.
- Las utilidades nuevas se **firmarían y validarían** igual que las tres existentes.

## 7. Criterio de aceptación (cómo se prueba que quedó bien)

Desde la VDI, sin admin, poder:
1. Localizar la **Test Instance** de un Test ID dentro de un Test Set.
2. Crear una **Run** con estado y pasos.
3. **Adjuntarle un archivo** y verlo en **ALM → Test Lab → (la Run) → pestaña Attachments**.

## 8. Nota técnica (diagnóstico ya hecho de nuestro lado)

Evaluamos la API COM **OTA** (`TDApiOle80.TDConnection`) como alternativa local. El `OTAClient.dll` está desplegado en la VDI (`%LOCALAPPDATA%\HP\ALM-Client\{12.50, 16.01, 19.00}`) **pero no está registrado como COM**, y **no soporta registro por-usuario** (no implementa `DllInstall`; `regsvr32 /i:user` falla). Registrarlo requiere **admin**, y además OTA exige `Login(usuario, contraseña)`, lo que contradice la política de no manejar credenciales. Por eso **descartamos OTA** y pedimos la vía de wrapper / REST descrita arriba.

---

**Resumen de una línea:** necesito una utilidad (o endpoint REST con token) que, con la sesión ya sancionada y sin credenciales, permita **crear una Run en Test Lab con su resultado por paso y adjuntarle los archivos de evidencia**, para project `Calidad_2026`.
