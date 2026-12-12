param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [bool]$SelfContained = $true,
    [string]$Version = "1.1.0",
    [string]$SignCertPath = "",
    [string]$SignCertPassword = "",
    [string]$SignCertThumbprint = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$RequireSignature
)

$ErrorActionPreference = "Stop"

if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
    throw "La versión '$Version' debe tener formato numérico (por ejemplo 1.1.0)."
}

$assemblyVersion = if ($Version.Split('.').Count -eq 3) { "$Version.0" } else { $Version }

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$uiProject = Join-Path $repoRoot "src\TiendaBodegas.UI\TiendaBodegas.UI.csproj"
$publishDir = Join-Path $repoRoot "artifacts\publish\$Runtime"
$releaseDir = Join-Path $repoRoot "artifacts\release"
$zipPath = Join-Path $releaseDir "StockFlow-$Version-$Runtime-portable.zip"
$issPath = Join-Path $repoRoot "installer\StockFlow.iss"
$checksumsPath = Join-Path $releaseDir "SHA256SUMS.txt"

function Resolve-SignTool {
    $fromPath = Get-Command "signtool.exe" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue
    if ($fromPath) {
        return $fromPath
    }

    $kitsRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $candidate = Get-ChildItem -Path $kitsRoot -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($candidate) {
            return $candidate.FullName
        }
    }

    return $null
}

function Invoke-CodeSign {
    param(
        [string]$SignToolPath,
        [string]$FilePath
    )

    $signArgs = @("sign", "/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256")
    if (-not [string]::IsNullOrWhiteSpace($SignCertPath)) {
        $signArgs += @("/f", $SignCertPath)
        if (-not [string]::IsNullOrWhiteSpace($SignCertPassword)) {
            $signArgs += @("/p", $SignCertPassword)
        }
    } elseif (-not [string]::IsNullOrWhiteSpace($SignCertThumbprint)) {
        $signArgs += @("/sha1", $SignCertThumbprint)
    }

    $signArgs += $FilePath
    Write-Host "Firmando con Authenticode: $FilePath"
    & $SignToolPath @signArgs
    if ($LASTEXITCODE -ne 0) {
        throw "La firma Authenticode falló para '$FilePath' con código $LASTEXITCODE."
    }
}

$signingRequested = (-not [string]::IsNullOrWhiteSpace($SignCertPath)) -or (-not [string]::IsNullOrWhiteSpace($SignCertThumbprint))
if ($RequireSignature -and -not $signingRequested) {
    throw "Se especificó -RequireSignature pero no se proporcionó -SignCertPath ni -SignCertThumbprint."
}

$signToolExe = $null
if ($signingRequested) {
    if (-not [string]::IsNullOrWhiteSpace($SignCertPath) -and -not (Test-Path $SignCertPath)) {
        throw "El certificado de firma '$SignCertPath' no existe."
    }

    $signToolExe = Resolve-SignTool
    if (-not $signToolExe) {
        throw "No se encontró signtool.exe (Windows SDK) para ejecutar la firma Authenticode."
    }
}

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

$selfContainedFlag = if ($SelfContained) { "true" } else { "false" }

Write-Host "Publicando StockFlow v$Version ($Configuration | $Runtime | SelfContained=$selfContainedFlag | SingleFile=true)..."
dotnet publish $uiProject `
    -c $Configuration `
    -r $Runtime `
    --self-contained $selfContainedFlag `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:Version=$Version `
    -p:AssemblyVersion=$assemblyVersion `
    -p:FileVersion=$assemblyVersion `
    -m:1 -nr:false `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "La publicación de dotnet publish falló con código $LASTEXITCODE."
}

$publishedExe = Join-Path $publishDir "StockFlow.exe"
if ($signingRequested -and (Test-Path $publishedExe)) {
    Invoke-CodeSign -SignToolPath $signToolExe -FilePath $publishedExe
}

$standaloneExe = Join-Path $releaseDir "StockFlow-$Version-$Runtime.exe"
if (Test-Path $publishedExe) {
    Copy-Item $publishedExe $standaloneExe -Force
}

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Write-Host "Empaquetando archivo portable ZIP en $zipPath..."
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal

$isccCandidates = @(
    (Get-Command "iscc" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$installerExe = Join-Path $releaseDir "StockFlow-Setup-$Version-$Runtime.exe"
$isccExe = $isccCandidates | Select-Object -First 1
if ($isccExe) {
    Write-Host "Compilando instalador de Windows v$Version con Inno Setup ($isccExe)..."
    $isccArgs = @("/DMyAppVersion=$Version")
    if ($signingRequested) {
        $signCmd = "`"$signToolExe`" sign /fd SHA256 /tr $TimestampUrl /td SHA256"
        if (-not [string]::IsNullOrWhiteSpace($SignCertPath)) {
            $signCmd += " /f `"$SignCertPath`""
            if (-not [string]::IsNullOrWhiteSpace($SignCertPassword)) {
                $signCmd += " /p `"$SignCertPassword`""
            }
        } elseif (-not [string]::IsNullOrWhiteSpace($SignCertThumbprint)) {
            $signCmd += " /sha1 $SignCertThumbprint"
        }
        $signCmd += " `$f"
        $isccArgs += @("/DEnableSigning", "/Ssigntool=$signCmd")
    }
    $isccArgs += $issPath

    & $isccExe @isccArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup falló con código $LASTEXITCODE."
    }
} else {
    Write-Host "ISCC.exe (Inno Setup 6) no detectado. Se omitió la compilación del instalador .exe; el script está listo en $issPath."
}

$releaseArtifacts = @($standaloneExe, $zipPath, $installerExe) | Where-Object { Test-Path $_ }
$checksumLines = foreach ($artifact in $releaseArtifacts) {
    $hash = (Get-FileHash -Path $artifact -Algorithm SHA256).Hash.ToLowerInvariant()
    $fileName = Split-Path -Path $artifact -Leaf
    "$hash  $fileName"
}
[System.IO.File]::WriteAllLines($checksumsPath, $checksumLines, [System.Text.UTF8Encoding]::new($false))
Write-Host "Sumas SHA-256 generadas en $checksumsPath"

Write-Host "Release v$Version generado en $releaseDir"
