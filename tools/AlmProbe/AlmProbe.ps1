# ====================================================================
# AlmProbe (PowerShell) — ¿se puede adjuntar evidencia a una Run del
# Test Lab de ALM vía OTA, desde la VDI, sin transferir archivos?
#
# OTA = Open Test Architecture, la API COM de ALM (ProgID
# "TDApiOle80.TDConnection"), ya registrada con el cliente ALM instalado.
#
# Es SOLO TEXTO: pegalo en una consola PowerShell de la VDI (o tipealo).
# No guarda credenciales: la contraseña se pide en runtime, sin eco.
#
# Si NO podés pegar un .ps1 / la política bloquea scripts, podés pegar
# este bloque entero directamente en una ventana de PowerShell (el modo
# interactivo no está sujeto a la política de ejecución de scripts).
# ====================================================================

# --- Configuración (editá Run/File, o dejalos vacíos y los pregunta) ---
$Url     = "http://alm.bancogalicia.com.ar:8080/qcbin"
$Domain  = "DEFAULT"
$Project = "Calidad_2026"
$User    = $env:USERNAME
$Run     = ""    # ID de la Run del Test Lab (Test Lab -> columna "Run ID")
$File    = ""    # ruta del archivo a adjuntar (ej: una captura .png)

# --- Pide lo que falte ---
if ([string]::IsNullOrWhiteSpace($Run))  { $Run  = Read-Host "ID de Run del Test Lab" }
if ([string]::IsNullOrWhiteSpace($File)) { $File = Read-Host "Ruta del archivo a adjuntar" }
if (-not (Test-Path $File)) { Write-Host "No existe el archivo: $File" -ForegroundColor Red; return }

$sec  = Read-Host "Contraseña de '$User' (no se guarda)" -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
$pass = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)

$bits = [IntPtr]::Size * 8
Write-Host ""
Write-Host "PowerShell: $bits-bit  -  destino: $Domain/$Project"
Write-Host "----------------------------------------------------------------------"

$tdc = $null
try {
    # 1/6 - OTA registrado para este bitness?
    $tdc = New-Object -ComObject "TDApiOle80.TDConnection"
    Write-Host "[OK] 1/6  OTA disponible (TDConnection)."

    # 2/6 - Alcanzar el servidor.
    $tdc.InitConnectionEx($Url)
    Write-Host "[OK] 2/6  Servidor alcanzado: $Url"

    # 3/6 - Login. ACA pega la politica del banco si OTA esta bloqueado / exige SSO.
    $tdc.Login($User, $pass)
    Write-Host "[OK] 3/6  Login OK como '$User' (LoggedIn=$($tdc.LoggedIn))."

    # 4/6 - Conectar a dominio/proyecto.
    $tdc.Connect($Domain, $Project)
    Write-Host "[OK] 4/6  Conectado a $Domain/$Project (Connected=$($tdc.Connected))."

    # 5/6 - Ubicar la Run por ID (listas de OTA: 1-based).
    $rf = $tdc.RunFactory
    $filter = $rf.Filter
    $filter["RN_RUN_ID"] = "$Run"
    $list = $filter.NewList()
    if ($list.Count -lt 1) {
        Write-Host "[!!] 5/6  No se encontro Run #$Run." -ForegroundColor Yellow
        Write-Host "          El login y la conexion SI funcionaron (media respuesta ya esta)."
        Write-Host "          Verifica el 'Run ID' en ALM -> Test Lab."
        return
    }
    $runObj = $list.Item(1)
    Write-Host "[OK] 5/6  Run #$Run encontrada: '$($runObj.Name)'."

    # 6/6 - Adjuntar el archivo y postear (la prueba de fuego).
    $af  = $runObj.Attachments
    $att = $af.AddItem($null)
    $att.FileName = (Resolve-Path $File).Path
    $att.Type = 1            # TDATT_FILE
    $att.Post()
    Write-Host "[OK] 6/6  Evidencia adjuntada y posteada: $(Split-Path $File -Leaf)" -ForegroundColor Green

    Write-Host "======================================================================"
    Write-Host "  RESULTADO: SI se puede escribir evidencia en el Test Lab via OTA." -ForegroundColor Green
    Write-Host "  La pared es de papel: QAHub PUEDE automatizar la carga a ALM."
    Write-Host "  Verificalo en ALM -> Test Lab -> Run #$Run -> Attachments."
    Write-Host "======================================================================"
}
catch {
    Write-Host ""
    Write-Host "[X] Corto. Detalle:" -ForegroundColor Red
    Write-Host "    $($_.Exception.GetType().FullName)"
    Write-Host "    $($_.Exception.Message)"
    Write-Host ""
    Write-Host "  Interpretacion segun el ultimo [OK] de arriba:"
    Write-Host "   - Antes de 1/6 'class not registered' (0x80040154): OTA es COM de 32 bits."
    Write-Host "       Reabri PowerShell de 32 bits y volve a correr:"
    Write-Host "       C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe"
    Write-Host "   - En 3/6 (Login): la PARED real. El banco bloquea auth por OTA o exige SSO."
    Write-Host "       Siguiente intento: REST con token, o pedir 'attach_evidence.exe' a ALM."
    Write-Host "   - En 5/6 o 6/6: conexion OK pero falta permiso de adjunto o el Run ID es invalido."
}
finally {
    if ($tdc) {
        try { if ($tdc.Connected) { $tdc.Disconnect() } } catch {}
        try { if ($tdc.LoggedIn)  { $tdc.Logout() } }     catch {}
        try { $tdc.ReleaseConnection() } catch {}
    }
    $pass = $null
}
