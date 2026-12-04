param(
    [string]$PythonVersion = "3.15.2",
    [string]$DestinationPath
)

$ErrorActionPreference = "Stop"
Write-Host "[Python-Build] Using PowerShell $($PSVersionTable.PSVersion)."
$version = [version]$PythonVersion
$runtimeName = "python$($version.Major)$($version.Minor)"
$pythonExe = Join-Path $DestinationPath "python.exe"
$pthPath = Join-Path $DestinationPath "$runtimeName._pth"
$runtimeFiles = "python.exe", "$runtimeName.dll", "$runtimeName.zip", "$runtimeName._pth"
$zipUrl = "https://www.python.org/ftp/python/$PythonVersion/python-$PythonVersion-embed-win32.zip"

$missingFiles = $runtimeFiles | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $DestinationPath $_) -PathType Leaf)
}
if (-not $missingFiles -and (Get-Item -LiteralPath $pythonExe).VersionInfo.ProductVersion -eq $PythonVersion) {
    Write-Host "[Python-Build] Python $PythonVersion already installed at $DestinationPath"
} else {
    Write-Host "[Python-Build] Installing Python $PythonVersion to $DestinationPath..."
    $temporaryPath = Join-Path ([System.IO.Path]::GetTempPath()) ("rsbot-python-" + [guid]::NewGuid())
    $zipPath = Join-Path $temporaryPath "python.zip"
    $extractPath = Join-Path $temporaryPath "runtime"

    try {
        [System.IO.Directory]::CreateDirectory($temporaryPath) | Out-Null
        Write-Host "[Python-Build] Downloading from $zipUrl..."
        Invoke-WebRequest -UseBasicParsing -Uri $zipUrl -OutFile $zipPath

        Write-Host "[Python-Build] Extracting..."
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $extractPath)
        $missingFiles = $runtimeFiles | Where-Object {
            -not (Test-Path -LiteralPath (Join-Path $extractPath $_) -PathType Leaf)
        }
        if ($missingFiles) {
            throw "Python archive is missing $($missingFiles -join ', ')."
        }

        [System.IO.Directory]::CreateDirectory($DestinationPath) | Out-Null
        $files = Get-ChildItem -LiteralPath $extractPath -Force | Where-Object Name -ne "python.exe"
        foreach ($file in $files) {
            Copy-Item -LiteralPath $file.FullName -Destination $DestinationPath -Recurse -Force
        }

        $obsoleteFiles = Get-ChildItem -LiteralPath $DestinationPath -File | Where-Object {
            $_.BaseName -match '^python3[0-9]+$' -and $_.BaseName -ne $runtimeName -and
                $_.Extension -in '.dll', '.zip', '._pth'
        }
        foreach ($file in $obsoleteFiles) {
            Remove-Item -LiteralPath $file.FullName -Force
        }

        # The executable version is the installation check, so copy it last.
        Copy-Item -LiteralPath (Join-Path $extractPath "python.exe") -Destination $DestinationPath -Force
        Write-Host "[Python-Build] Extraction complete."
    } catch {
        Write-Warning "[Python-Build] Failed to install Python runtime: $($_.Exception.Message)"
        throw
    } finally {
        if (Test-Path -LiteralPath $temporaryPath -PathType Container) {
            Remove-Item -LiteralPath $temporaryPath -Recurse -Force
        }
    }
}

Write-Host "[Python-Build] Enabling site-packages in $runtimeName._pth..."
(Get-Content -LiteralPath $pthPath) -replace '#import site', 'import site' | Set-Content -LiteralPath $pthPath
