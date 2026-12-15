#Requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    [Console]::InputEncoding = [System.Text.Encoding]::UTF8
}
catch {
    # Ignore console encoding errors in redirected/non-interactive hosts.
}

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$script:TestDbRoot = Join-Path $script:RepoRoot ".local\test-db"
$script:DatabasesRoot = Join-Path $script:TestDbRoot "databases"
$script:SnapshotsRoot = Join-Path $script:TestDbRoot "snapshots"
$script:ActiveDbStateFile = Join-Path $script:TestDbRoot ".active-db"
$script:CliProject = Join-Path $script:RepoRoot "tools\StockFlow.TestDbCli\StockFlow.TestDbCli.csproj"
$script:CliExe = Join-Path $script:RepoRoot "tools\StockFlow.TestDbCli\bin\Debug\net10.0\StockFlow.TestDbCli.exe"
$script:UiProject = Join-Path $script:RepoRoot "src\TiendaBodegas.UI\TiendaBodegas.UI.csproj"
$script:StockFlowExe = Join-Path $script:RepoRoot "src\TiendaBodegas.UI\bin\Debug\net10.0-windows\StockFlow.exe"

$script:ReservedNames = @(
    "CON", "PRN", "AUX", "NUL",
    "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
    "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
)

function Initialize-TestDbWorkspace {
    foreach ($dir in @($script:TestDbRoot, $script:DatabasesRoot, $script:SnapshotsRoot)) {
        if (-not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
        }
    }
}

function Test-SafeIdentifier {
    param([string]$Name)

    if ([string]::IsNullOrWhiteSpace($Name)) {
        return $false
    }

    $trimmed = $Name.Trim()
    if ($trimmed -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,47}$') {
        return $false
    }

    if ($trimmed.Contains("..") -or $trimmed.EndsWith(".")) {
        return $false
    }

    $baseName = ($trimmed -split '\.')[0].ToUpperInvariant()
    if ($script:ReservedNames -contains $baseName) {
        return $false
    }

    return $true
}

function Assert-PathInsideAuthorizedRoot {
    param(
        [Parameter(Mandatory = $true)][string]$CandidatePath,
        [Parameter(Mandatory = $true)][string]$AuthorizedRoot
    )

    if ([string]::IsNullOrWhiteSpace($CandidatePath) -or [string]::IsNullOrWhiteSpace($AuthorizedRoot)) {
        throw "La ruta proporcionada es inválida."
    }

    $fullRoot = [System.IO.Path]::GetFullPath($AuthorizedRoot).TrimEnd('\', '/')
    $fullCandidate = [System.IO.Path]::GetFullPath($CandidatePath).TrimEnd('\', '/')

    $prodDir = if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        [System.IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA "StockFlow")).TrimEnd('\', '/')
    }
    else {
        ""
    }

    if ($prodDir -and (
            $fullCandidate.Equals($prodDir, [System.StringComparison]::OrdinalIgnoreCase) -or
            $fullCandidate.StartsWith($prodDir + "\", [System.StringComparison]::OrdinalIgnoreCase))) {
        throw "Operación bloqueada: la ruta apunta al directorio habitual de producción de StockFlow."
    }

    if ($fullCandidate.Equals($fullRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Operación bloqueada: la ruta no puede apuntar a la raíz del entorno de pruebas."
    }

    if (-not $fullCandidate.StartsWith($fullRoot + "\", [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Operación bloqueada: la ruta '$fullCandidate' escapa del directorio autorizado '$fullRoot'."
    }

    # Reject symlinks / junctions along the path inside the authorized root.
    $current = $fullCandidate
    while (-not [string]::IsNullOrEmpty($current)) {
        if (Test-Path -LiteralPath $current) {
            $item = Get-Item -LiteralPath $current -Force
            if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Operación bloqueada: se detectó un enlace simbólico o punto de reanálisis en '$current'."
            }
        }

        if ($current.Equals($fullRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            break
        }

        $parent = Split-Path -Path $current -Parent
        if ([string]::IsNullOrEmpty($parent) -or $parent.Equals($current, [System.StringComparison]::OrdinalIgnoreCase)) {
            break
        }

        $current = $parent
    }

    return $fullCandidate
}

function Resolve-TestDatabaseDirectory {
    param([Parameter(Mandatory = $true)][string]$Name)

    if (-not (Test-SafeIdentifier -Name $Name)) {
        throw "Nombre inválido '$Name'. Use 1-48 caracteres: letras, números, '.', '-' o '_' (sin '..' ni rutas)."
    }

    $candidate = Join-Path $script:DatabasesRoot $Name.Trim()
    return Assert-PathInsideAuthorizedRoot -CandidatePath $candidate -AuthorizedRoot $script:DatabasesRoot
}

function Test-BuildRequired {
    param(
        [Parameter(Mandatory = $true)][string]$OutputExe,
        [Parameter(Mandatory = $true)][string[]]$WatchRoots
    )

    if (-not (Test-Path -LiteralPath $OutputExe)) {
        return $true
    }

    $outputTime = (Get-Item -LiteralPath $OutputExe).LastWriteTimeUtc
    foreach ($root in $WatchRoots) {
        if (-not (Test-Path -LiteralPath $root)) {
            continue
        }

        $newer = Get-ChildItem -Path $root -Recurse -File -Include *.cs, *.csproj, *.xaml -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.LastWriteTimeUtc -gt $outputTime } |
        Select-Object -First 1

        if ($newer) {
            return $true
        }
    }

    return $false
}

function Ensure-TestDbCli {
    $watchRoots = @(
        (Join-Path $script:RepoRoot "tools\StockFlow.TestDbCli"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Domain"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Application"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Infrastructure")
    )

    if (Test-BuildRequired -OutputExe $script:CliExe -WatchRoots $watchRoots) {
        Write-Host "Compilando auxiliar StockFlow.TestDbCli..." -ForegroundColor DarkCyan
        & dotnet build $script:CliProject -m:1 -nr:false --nologo -v quiet
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $script:CliExe)) {
            throw "No se pudo compilar tools/StockFlow.TestDbCli (código $LASTEXITCODE)."
        }
    }
}

function Ensure-StockFlowApp {
    $watchRoots = @(
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Domain"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Application"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.Infrastructure"),
        (Join-Path $script:RepoRoot "src\TiendaBodegas.UI")
    )

    if (Test-BuildRequired -OutputExe $script:StockFlowExe -WatchRoots $watchRoots) {
        Write-Host "Compilando StockFlow..." -ForegroundColor DarkCyan
        & dotnet build $script:UiProject -m:1 -nr:false --nologo -v quiet
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $script:StockFlowExe)) {
            throw "No se pudo compilar StockFlow (código $LASTEXITCODE)."
        }
    }
}

function Format-ProcessArguments {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    $escapedArgs = foreach ($arg in $Arguments) {
        if ($arg -eq "" -or $arg -match '[\s"]') {
            '"' + ($arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
        }
        else {
            $arg
        }
    }

    return ($escapedArgs -join ' ')
}

function Invoke-TestDbCli {
    param(
        [Parameter(Mandatory = $true)][string]$Command,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    Ensure-TestDbCli

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:CliExe
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.Arguments = Format-ProcessArguments -Arguments (@($Command) + $Arguments)

    $process = [System.Diagnostics.Process]::Start($psi)
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()

    if ($process.ExitCode -ne 0) {
        $errorText = if (-not [string]::IsNullOrWhiteSpace($stderr)) { $stderr.Trim() } else { "Error al ejecutar '$Command' (código $($process.ExitCode))." }
        throw $errorText
    }

    if ([string]::IsNullOrWhiteSpace($stdout)) {
        return $null
    }

    return ($stdout | ConvertFrom-Json)
}

function Get-TestDatabases {
    Initialize-TestDbWorkspace
    $dirs = Get-ChildItem -LiteralPath $script:DatabasesRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object {
        (($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) -and
        (Test-Path -LiteralPath (Join-Path $_.FullName "tiendabodegas.db"))
    } |
    Sort-Object Name

    return @($dirs)
}

function Get-ActiveDatabaseName {
    if (-not (Test-Path -LiteralPath $script:ActiveDbStateFile)) {
        return $null
    }

    $raw = (Get-Content -LiteralPath $script:ActiveDbStateFile -Raw -ErrorAction SilentlyContinue)
    if ([string]::IsNullOrWhiteSpace($raw)) {
        return $null
    }

    $name = $raw.Trim()
    if (-not (Test-SafeIdentifier -Name $name)) {
        return $null
    }

    $dbPath = Join-Path (Join-Path $script:DatabasesRoot $name) "tiendabodegas.db"
    if (-not (Test-Path -LiteralPath $dbPath)) {
        return $null
    }

    return $name
}

function Set-ActiveDatabaseName {
    param([string]$Name)

    Initialize-TestDbWorkspace
    if ([string]::IsNullOrWhiteSpace($Name)) {
        if (Test-Path -LiteralPath $script:ActiveDbStateFile) {
            Remove-Item -LiteralPath $script:ActiveDbStateFile -Force -ErrorAction SilentlyContinue
        }
        return
    }

    [System.IO.File]::WriteAllText($script:ActiveDbStateFile, $Name.Trim(), [System.Text.UTF8Encoding]::new($false))
}

function Format-FileSize {
    param([long]$Bytes)

    if ($Bytes -ge 1MB) { return "{0:N2} MB" -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return "{0:N1} KB" -f ($Bytes / 1KB) }
    return "$Bytes B"
}

function Select-TestDatabase {
    param(
        [string]$Prompt = "Seleccione una base de prueba",
        [switch]$DefaultToActive
    )

    $databases = @(Get-TestDatabases)
    if ($databases.Count -eq 0) {
        Write-Host "No hay bases de prueba disponibles en $script:DatabasesRoot." -ForegroundColor Yellow
        return $null
    }

    $activeName = Get-ActiveDatabaseName
    Write-Host ""
    Write-Host "${Prompt}:" -ForegroundColor Cyan
    for ($i = 0; $i -lt $databases.Count; $i++) {
        $marker = if ($databases[$i].Name -eq $activeName) { " (activa)" } else { "" }
        Write-Host ("  [{0}] {1}{2}" -f ($i + 1), $databases[$i].Name, $marker)
    }
    Write-Host "  [0] Cancelar"

    $hint = if ($DefaultToActive -and $activeName) { " [Enter = $activeName]" } else { "" }
    $inputVal = (Read-Host "Opción$hint").Trim()

    if ([string]::IsNullOrEmpty($inputVal) -and $DefaultToActive -and $activeName) {
        return $databases | Where-Object { $_.Name -eq $activeName } | Select-Object -First 1
    }

    if ($inputVal -eq "0" -or [string]::IsNullOrEmpty($inputVal)) {
        return $null
    }

    $index = 0
    if ([int]::TryParse($inputVal, [ref]$index) -and $index -ge 1 -and $index -le $databases.Count) {
        return $databases[$index - 1]
    }

    Write-Host "Selección no válida." -ForegroundColor Yellow
    return $null
}

function Show-Header {
    Clear-Host
    $activeName = Get-ActiveDatabaseName
    $schemaLabel = "N/A"
    $statusLabel = "Sin seleccionar"
    $statusColor = "DarkGray"

    if ($activeName) {
        $dbDir = Join-Path $script:DatabasesRoot $activeName
        try {
            $info = Invoke-TestDbCli -Command "inspect" -Arguments @("--db-dir", $dbDir)
            $schemaLabel = if ($null -ne $info.SchemaVersion) { "v$($info.SchemaVersion)" } else { "Desconocido" }
            if ($info.IsInUse) {
                $statusLabel = "En uso"
                $statusColor = "Yellow"
            }
            else {
                $statusLabel = "Disponible"
                $statusColor = "Green"
            }
        }
        catch {
            $schemaLabel = "Error"
            $statusLabel = "No accesible"
            $statusColor = "Red"
        }
    }

    Write-Host "============================================" -ForegroundColor Cyan
    Write-Host "     STOCKFLOW - DATABASE TEST MANAGER" -ForegroundColor Cyan
    Write-Host "============================================" -ForegroundColor Cyan
    Write-Host ""
    Write-Host (" Base activa: {0}" -f $(if ($activeName) { $activeName } else { "Ninguna" }))
    Write-Host (" Esquema: {0}" -f $schemaLabel)
    Write-Host " Estado: " -NoNewline
    Write-Host $statusLabel -ForegroundColor $statusColor
    Write-Host ""
    Write-Host " [1] Crear base de datos vacía"
    Write-Host " [2] Crear base con datos de prueba"
    Write-Host " [3] Crear copia de una base existente"
    Write-Host " [4] Iniciar StockFlow con base de prueba"
    Write-Host " [5] Crear snapshot de una base de prueba"
    Write-Host " [6] Restaurar snapshot"
    Write-Host " [7] Listar bases de prueba"
    Write-Host " [8] Consultar información e integridad"
    Write-Host " [9] Eliminar base de prueba"
    Write-Host ""
    Write-Host " [0] Salir"
    Write-Host ""
}

function Pause-Menu {
    Write-Host ""
    Read-Host "Presione Enter para continuar" | Out-Null
}

function Invoke-CreateEmptyAction {
    $name = (Read-Host "Nombre de la nueva base vacía (ej. stockflow-vacia-01)").Trim()
    if ([string]::IsNullOrWhiteSpace($name)) {
        Write-Host "Operación cancelada." -ForegroundColor Yellow
        return
    }

    $targetDir = Resolve-TestDatabaseDirectory -Name $name
    if (Test-Path -LiteralPath $targetDir) {
        throw "Ya existe una base de prueba llamada '$name'."
    }

    $result = Invoke-TestDbCli -Command "create-empty" -Arguments @("--dir", $targetDir, "--authorized-root", $script:DatabasesRoot)
    Set-ActiveDatabaseName -Name $name

    Write-Host ""
    Write-Host "Base vacía creada correctamente." -ForegroundColor Green
    Write-Host "  Nombre  : $name"
    Write-Host "  Ruta    : $($result.DatabasePath)"
    Write-Host "  Esquema : v$($result.SchemaVersion)"
    Write-Host "  Estado  : 0 usuarios, 0 proveedores, 0 productos (lista para configuración inicial)."
}

function Invoke-CreatePopulatedAction {
    $name = (Read-Host "Nombre de la base con datos de prueba (ej. stockflow-demo-01)").Trim()
    if ([string]::IsNullOrWhiteSpace($name)) {
        Write-Host "Operación cancelada." -ForegroundColor Yellow
        return
    }

    $targetDir = Resolve-TestDatabaseDirectory -Name $name
    if (Test-Path -LiteralPath $targetDir) {
        throw "Ya existe una base de prueba llamada '$name'."
    }

    Write-Host "Generando datos ficticios coherentes mediante servicios de StockFlow..." -ForegroundColor DarkCyan
    $result = Invoke-TestDbCli -Command "create-populated" -Arguments @("--dir", $targetDir, "--authorized-root", $script:DatabasesRoot)
    Set-ActiveDatabaseName -Name $name

    Write-Host ""
    Write-Host "Base poblada creada correctamente." -ForegroundColor Green
    Write-Host "  Nombre       : $name"
    Write-Host "  Ruta         : $($result.DatabasePath)"
    Write-Host "  Esquema      : v$($result.SchemaVersion)"
    Write-Host "  Integridad   : $($result.IntegrityCheck) | FK violaciones: $($result.ForeignKeyViolations)"
    Write-Host ""
    Write-Host "Credenciales ficticias de prueba:" -ForegroundColor Cyan
    foreach ($cred in $result.Credentials) {
        Write-Host ("  - {0,-13} | Usuario: {1,-14} | Clave: {2}" -f $cred.Role, $cred.Username, $cred.Password)
    }
}

function Invoke-CopyExistingAction {
    $defaultProdDb = if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        Join-Path $env:LOCALAPPDATA "StockFlow\tiendabodegas.db"
    }
    else {
        ""
    }

    Write-Host ""
    Write-Host "Indique la ruta completa de la base SQLite (.db) a copiar." -ForegroundColor Cyan
    if ($defaultProdDb -and (Test-Path -LiteralPath $defaultProdDb)) {
        Write-Host "  (Escriba 'P' para copiar en modo solo lectura la base habitual: $defaultProdDb)" -ForegroundColor DarkYellow
    }

    $sourceInput = (Read-Host "Ruta origen").Trim().Trim('"')
    if ([string]::IsNullOrWhiteSpace($sourceInput)) {
        Write-Host "Operación cancelada." -ForegroundColor Yellow
        return
    }

    $isProdSource = $false
    if ($sourceInput -ieq "P" -and $defaultProdDb) {
        $sourcePath = $defaultProdDb
        $isProdSource = $true
    }
    else {
        $sourcePath = [System.IO.Path]::GetFullPath($sourceInput)
        if ($defaultProdDb -and $sourcePath.Equals([System.IO.Path]::GetFullPath($defaultProdDb), [System.StringComparison]::OrdinalIgnoreCase)) {
            $isProdSource = $true
        }
    }

    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        throw "No se encontró el archivo SQLite origen: '$sourcePath'."
    }

    if ($isProdSource) {
        Write-Host ""
        Write-Host "ADVERTENCIA DE PRIVACIDAD: Está copiando la base habitual de producción." -ForegroundColor Yellow
        Write-Host "La copia puede contener información sensible (usuarios, clientes y claves de seguridad)." -ForegroundColor Yellow
        Write-Host "La base original NO será modificada y no se copiarán logs ni comprobantes." -ForegroundColor Yellow
        $confirm = (Read-Host "¿Desea continuar? (S/N)").Trim()
        if ($confirm -notmatch '^(S|SI|SÍ)$') {
            Write-Host "Copia cancelada." -ForegroundColor Yellow
            return
        }
    }

    $name = (Read-Host "Nombre para la nueva base de prueba").Trim()
    if ([string]::IsNullOrWhiteSpace($name)) {
        Write-Host "Operación cancelada." -ForegroundColor Yellow
        return
    }

    $destDir = Resolve-TestDatabaseDirectory -Name $name
    if (Test-Path -LiteralPath $destDir) {
        throw "Ya existe una base de prueba llamada '$name'."
    }

    Write-Host "Ejecutando respaldo consistente con SQLite Backup API..." -ForegroundColor DarkCyan
    $result = Invoke-TestDbCli -Command "copy-existing" -Arguments @(
        "--source", $sourcePath,
        "--dest-dir", $destDir,
        "--authorized-root", $script:DatabasesRoot)

    Set-ActiveDatabaseName -Name $name

    Write-Host ""
    Write-Host "Copia creada correctamente sin modificar la base origen." -ForegroundColor Green
    Write-Host "  Destino      : $($result.DatabasePath)"
    Write-Host ("  Esquema      : {0}" -f $(if ($null -ne $result.SchemaVersion) { "v$($result.SchemaVersion)" } else { "Sin SchemaVersions" }))
    Write-Host "  Integridad   : $($result.IntegrityCheck) | FK violaciones: $($result.ForeignKeyViolations)"
    if ($result.ContainsSensitiveData) {
        Write-Host "  Aviso        : Esta copia contiene usuarios o claves de seguridad; trátela como información sensible." -ForegroundColor Yellow
    }
}

function Invoke-LaunchStockFlowAction {
    $selected = Select-TestDatabase -Prompt "Seleccione la base con la que desea iniciar StockFlow" -DefaultToActive
    if (-not $selected) {
        return
    }

    $dbDir = Assert-PathInsideAuthorizedRoot -CandidatePath $selected.FullName -AuthorizedRoot $script:DatabasesRoot
    $dbFile = Join-Path $dbDir "tiendabodegas.db"
    if (-not (Test-Path -LiteralPath $dbFile -PathType Leaf)) {
        throw "No se encontró el archivo tiendabodegas.db en '$dbDir'. Se canceló el inicio por seguridad."
    }

    $lockStatus = Invoke-TestDbCli -Command "check-lock" -Arguments @("--db-dir", $dbDir)
    if ($lockStatus.IsInUse) {
        throw "La base '$($selected.Name)' ya está siendo utilizada por una instancia activa de StockFlow."
    }

    Ensure-StockFlowApp
    if (-not (Test-Path -LiteralPath $script:StockFlowExe -PathType Leaf)) {
        throw "No se encontró StockFlow.exe. Se canceló el inicio para evitar usar la base habitual."
    }

    Set-ActiveDatabaseName -Name $selected.Name

    Write-Host ""
    Write-Host "Iniciando StockFlow en modo aislado:" -ForegroundColor Green
    Write-Host "  Base seleccionada : $($selected.Name)"
    Write-Host "  Ruta exacta BD    : $dbFile"
    Write-Host "  Directorio aislado: $dbDir"
    Write-Host "  (La base habitual en %LOCALAPPDATA%\StockFlow no será utilizada)." -ForegroundColor DarkGray

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:StockFlowExe
    $psi.WorkingDirectory = Split-Path -Path $script:StockFlowExe -Parent
    $psi.UseShellExecute = $false
    $psi.Arguments = Format-ProcessArguments -Arguments @("--data-dir", $dbDir)

    $launched = [System.Diagnostics.Process]::Start($psi)
    if (-not $launched) {
        throw "No se pudo iniciar el proceso de StockFlow."
    }

    Write-Host "StockFlow iniciado correctamente (PID $($launched.Id))." -ForegroundColor Green
}

function Invoke-CreateSnapshotAction {
    $selected = Select-TestDatabase -Prompt "Seleccione la base para crear un snapshot" -DefaultToActive
    if (-not $selected) {
        return
    }

    $dbDir = Assert-PathInsideAuthorizedRoot -CandidatePath $selected.FullName -AuthorizedRoot $script:DatabasesRoot
    $label = (Read-Host "Etiqueta opcional para el snapshot (Enter para omitir)").Trim()
    if (-not [string]::IsNullOrEmpty($label) -and -not (Test-SafeIdentifier -Name $label)) {
        throw "Etiqueta inválida '$label'. Use solo letras, números, '.', '-' o '_'."
    }

    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $fileName = if ([string]::IsNullOrEmpty($label)) {
        "$($selected.Name)_$stamp.db"
    }
    else {
        "$($selected.Name)_${stamp}_$label.db"
    }

    $snapPath = Assert-PathInsideAuthorizedRoot -CandidatePath (Join-Path $script:SnapshotsRoot $fileName) -AuthorizedRoot $script:SnapshotsRoot
    $result = Invoke-TestDbCli -Command "snapshot-create" -Arguments @(
        "--db-dir", $dbDir,
        "--snapshot-file", $snapPath,
        "--authorized-root", $script:DatabasesRoot,
        "--snapshots-root", $script:SnapshotsRoot)

    Write-Host ""
    Write-Host "Snapshot creado correctamente." -ForegroundColor Green
    Write-Host "  Archivo : $($result.SnapshotPath)"
}

function Invoke-RestoreSnapshotAction {
    $selected = Select-TestDatabase -Prompt "Seleccione la base de prueba destino a restaurar" -DefaultToActive
    if (-not $selected) {
        return
    }

    $dbDir = Assert-PathInsideAuthorizedRoot -CandidatePath $selected.FullName -AuthorizedRoot $script:DatabasesRoot

    $lockStatus = Invoke-TestDbCli -Command "check-lock" -Arguments @("--db-dir", $dbDir)
    if ($lockStatus.IsInUse) {
        throw "La base '$($selected.Name)' está abierta en StockFlow. Ciérrela antes de restaurar."
    }

    Initialize-TestDbWorkspace
    $snapshots = @(Get-ChildItem -LiteralPath $script:SnapshotsRoot -File -Filter "*.db" -ErrorAction SilentlyContinue |
        Where-Object { ($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0 } |
        Sort-Object LastWriteTime -Descending)

    if ($snapshots.Count -eq 0) {
        Write-Host "No hay snapshots disponibles en $script:SnapshotsRoot." -ForegroundColor Yellow
        return
    }

    Write-Host ""
    Write-Host "Snapshots disponibles:" -ForegroundColor Cyan
    for ($i = 0; $i -lt $snapshots.Count; $i++) {
        $s = $snapshots[$i]
        Write-Host ("  [{0}] {1}  ({2}, {3})" -f ($i + 1), $s.Name, $s.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"), (Format-FileSize $s.Length))
    }
    Write-Host "  [0] Cancelar"

    $choice = (Read-Host "Seleccione el snapshot a restaurar").Trim()
    $idx = 0
    if ($choice -eq "0" -or -not [int]::TryParse($choice, [ref]$idx) -or $idx -lt 1 -or $idx -gt $snapshots.Count) {
        Write-Host "Restauración cancelada." -ForegroundColor Yellow
        return
    }

    $chosenSnap = $snapshots[$idx - 1]
    $snapPath = Assert-PathInsideAuthorizedRoot -CandidatePath $chosenSnap.FullName -AuthorizedRoot $script:SnapshotsRoot

    Write-Host ""
    Write-Host "Se reemplazará la base '$($selected.Name)' ($dbDir)" -ForegroundColor Yellow
    Write-Host "con el snapshot '$($chosenSnap.Name)'." -ForegroundColor Yellow
    $confirm = (Read-Host "Escriba 'SI' para confirmar la restauración").Trim()
    if ($confirm -ne "SI") {
        Write-Host "Restauración cancelada." -ForegroundColor Yellow
        return
    }

    $result = Invoke-TestDbCli -Command "snapshot-restore" -Arguments @(
        "--db-dir", $dbDir,
        "--snapshot-file", $snapPath,
        "--authorized-root", $script:DatabasesRoot,
        "--snapshots-root", $script:SnapshotsRoot)

    Set-ActiveDatabaseName -Name $selected.Name
    Write-Host ""
    Write-Host "Snapshot restaurado correctamente." -ForegroundColor Green
    Write-Host "  Base       : $($selected.Name)"
    Write-Host "  Esquema    : v$($result.SchemaVersion)"
    Write-Host "  Integridad : $($result.IntegrityCheck) | FK violaciones: $($result.ForeignKeyViolations)"
}

function Invoke-ListDatabasesAction {
    $databases = @(Get-TestDatabases)
    if ($databases.Count -eq 0) {
        Write-Host "No hay bases de prueba creadas todavía." -ForegroundColor Yellow
        return
    }

    $activeName = Get-ActiveDatabaseName
    Write-Host ""
    Write-Host "Bases de prueba en ${script:DatabasesRoot}:" -ForegroundColor Cyan
    Write-Host ("  {0,-2} {1,-24} {2,-8} {3,-11} {4,-12} {5}" -f "#", "Nombre", "Esquema", "Tamaño", "Estado", "Modificada")
    Write-Host ("  " + ("-" * 78))

    for ($i = 0; $i -lt $databases.Count; $i++) {
        $dir = $databases[$i]
        $prefix = if ($dir.Name -eq $activeName) { "*" } else { " " }
        try {
            $info = Invoke-TestDbCli -Command "inspect" -Arguments @("--db-dir", $dir.FullName)
            $ver = if ($null -ne $info.SchemaVersion) { "v$($info.SchemaVersion)" } else { "N/A" }
            $state = if ($info.IsInUse) { "En uso" } else { "Disponible" }
            $size = Format-FileSize -Bytes ([long]$info.SizeBytes)
            $mod = ([DateTime]$info.ModifiedAtLocal).ToString("yyyy-MM-dd HH:mm")
            Write-Host ("{0} {1,-2} {2,-24} {3,-8} {4,-11} {5,-12} {6}" -f $prefix, ($i + 1), $dir.Name, $ver, $size, $state, $mod)
        }
        catch {
            Write-Host ("{0} {1,-2} {2,-24} {3,-8} {4,-11} {5,-12} {6}" -f $prefix, ($i + 1), $dir.Name, "Error", "-", "No accesible", "-") -ForegroundColor Red
        }
    }

    Write-Host ""
    $pick = (Read-Host "Ingrese un número para marcar como base activa (o Enter para volver)").Trim()
    $idx = 0
    if ([int]::TryParse($pick, [ref]$idx) -and $idx -ge 1 -and $idx -le $databases.Count) {
        Set-ActiveDatabaseName -Name $databases[$idx - 1].Name
        Write-Host "Base activa cambiada a '$($databases[$idx - 1].Name)'." -ForegroundColor Green
    }
}

function Invoke-InspectAction {
    $selected = Select-TestDatabase -Prompt "Seleccione la base a inspeccionar" -DefaultToActive
    if (-not $selected) {
        return
    }

    $dbDir = Assert-PathInsideAuthorizedRoot -CandidatePath $selected.FullName -AuthorizedRoot $script:DatabasesRoot
    $info = Invoke-TestDbCli -Command "inspect" -Arguments @("--db-dir", $dbDir)

    Write-Host ""
    Write-Host "Información e integridad de '$($info.Name)':" -ForegroundColor Cyan
    Write-Host "  Ruta archivo  : $($info.DatabasePath)"
    Write-Host "  Tamaño        : $(Format-FileSize -Bytes ([long]$info.SizeBytes)) ($($info.SizeBytes) bytes)"
    Write-Host "  Creación      : $(([DateTime]$info.CreatedAtLocal).ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "  Modificación  : $(([DateTime]$info.ModifiedAtLocal).ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host ("  Esquema       : {0}" -f $(if ($null -ne $info.SchemaVersion) { "v$($info.SchemaVersion)" } else { "Sin tabla SchemaVersions" }))
    Write-Host ("  Migraciones   : {0}" -f $(if ($info.AppliedMigrations.Count -gt 0) { ($info.AppliedMigrations -join ", ") } else { "Ninguna" }))
    Write-Host ("  Estado lock   : {0}" -f $(if ($info.IsInUse) { "En uso por StockFlow" } else { "Disponible" }))
    Write-Host ("  integrity_chk : {0}" -f $info.IntegrityCheck) -ForegroundColor $(if ($info.IntegrityCheck -eq "ok") { "Green" } else { "Red" })
    Write-Host ("  fk_check      : {0}" -f $(if ($info.ForeignKeyViolations -eq 0) { "OK (0 violaciones)" } else { "$($info.ForeignKeyViolations) violación(es)" })) -ForegroundColor $(if ($info.ForeignKeyViolations -eq 0) { "Green" } else { "Red" })

    Write-Host ""
    Write-Host "  Registros por tabla:" -ForegroundColor Cyan
    foreach ($prop in $info.TableCounts.PSObject.Properties) {
        Write-Host ("    - {0,-28}: {1}" -f $prop.Name, $prop.Value)
    }
}

function Invoke-DeleteDatabaseAction {
    $selected = Select-TestDatabase -Prompt "Seleccione la base de prueba que desea eliminar"
    if (-not $selected) {
        return
    }

    $dbDir = Assert-PathInsideAuthorizedRoot -CandidatePath $selected.FullName -AuthorizedRoot $script:DatabasesRoot
    $lockStatus = Invoke-TestDbCli -Command "check-lock" -Arguments @("--db-dir", $dbDir)
    if ($lockStatus.IsInUse) {
        throw "La base '$($selected.Name)' está activa en StockFlow. Ciérrela antes de eliminarla."
    }

    Write-Host ""
    Write-Host "Eliminación permanente de base de prueba" -ForegroundColor Red
    Write-Host "  Nombre : $($selected.Name)"
    Write-Host "  Ruta   : $dbDir"
    Write-Host ""
    $typed = (Read-Host "Escriba el nombre exacto '$($selected.Name)' para confirmar").Trim()
    if (-not $typed.Equals($selected.Name, [System.StringComparison]::Ordinal)) {
        Write-Host "Confirmación no coincidente. Eliminación cancelada." -ForegroundColor Yellow
        return
    }

    Invoke-TestDbCli -Command "delete-db" -Arguments @("--db-dir", $dbDir, "--authorized-root", $script:DatabasesRoot) | Out-Null

    if ((Get-ActiveDatabaseName) -eq $selected.Name) {
        Set-ActiveDatabaseName -Name ""
    }

    Write-Host "Base de prueba '$($selected.Name)' eliminada correctamente." -ForegroundColor Green
}

function Start-TestDbManager {
    Initialize-TestDbWorkspace
    Ensure-TestDbCli

    while ($true) {
        Show-Header
        $option = (Read-Host " Seleccione una opción").Trim()

        if ($option -eq "0") {
            Write-Host "Saliendo de StockFlow Database Test Manager." -ForegroundColor DarkGray
            return
        }

        try {
            switch ($option) {
                "1" { Invoke-CreateEmptyAction }
                "2" { Invoke-CreatePopulatedAction }
                "3" { Invoke-CopyExistingAction }
                "4" { Invoke-LaunchStockFlowAction }
                "5" { Invoke-CreateSnapshotAction }
                "6" { Invoke-RestoreSnapshotAction }
                "7" { Invoke-ListDatabasesAction }
                "8" { Invoke-InspectAction }
                "9" { Invoke-DeleteDatabaseAction }
                default { Write-Host "Opción no reconocida. Seleccione un número del 0 al 9." -ForegroundColor Yellow }
            }
        }
        catch {
            Write-Host ""
            Write-Host "Error: $($_.Exception.Message)" -ForegroundColor Red
        }

        Pause-Menu
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    Start-TestDbManager
}
