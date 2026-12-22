# Usage:
# `scripts\build.ps1
# -Clean[False, optional]
# -DoNotStart[False, optional]
# -Configuration[Debug, optional]`

param(
    [string]$Configuration = "Debug",
    [switch]$Clean,
    [switch]$DoNotStart
)

$runningManagers = Get-Process -Name OasisBot-Manager -ErrorAction SilentlyContinue
foreach ($manager in $runningManagers) {
    try {
        Invoke-RestMethod `
            -Method Post `
            -Uri "http://127.0.0.1:1337/v1/shutdown" `
            -ContentType "application/json" `
            -Body "{}" `
            -TimeoutSec 5 | Out-Null
        Wait-Process -Id $manager.Id -Timeout 15 -ErrorAction Stop
    }
    catch {
        $stillRunning = Get-Process -Id $manager.Id -ErrorAction SilentlyContinue
        if ($stillRunning) {
            Stop-Process -Id $manager.Id -Force
        }
    }
}

taskkill /F /IM OasisBot.exe
taskkill /F /IM sro_client.exe

if ($Clean) {
    Write-Output "Performing a clean build..."
    New-Item  -ItemType Directory ".\temp" -ErrorAction SilentlyContinue > $null
    Move-Item ".\Build\User" ".\temp" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\Build" -ErrorAction SilentlyContinue > $null
}

Write-Output "Building with '$Configuration' configuration..."
$vsPath = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -property installationPath
$msBuildPath = Join-Path $vsPath "MSBuild\Current\Bin\MSBuild.exe"
& $msBuildPath /p:Configuration=$Configuration /p:Platform=x86 OasisBot.sln | Tee-Object -FilePath build.log
$buildExitCode = $LASTEXITCODE

if ($Clean) {
    Move-Item ".\temp\User" ".\Build\User" -ErrorAction SilentlyContinue > $null
    Remove-Item -Recurse -Force ".\temp" -ErrorAction SilentlyContinue > $null
}

if ($buildExitCode -eq 0) {
    & $msBuildPath /p:Configuration=Release /p:Platform=Win32 Library\RSBot.XigncodeHost\XigncodeHost.vcxproj
    if ($LASTEXITCODE -ne 0) {
        Write-Output 'XigncodeHost build failed.'
        exit $LASTEXITCODE
    }

    try {
        $dashboardSource = Join-Path $PSScriptRoot "..\Application\Manager\wwwroot"
        $dashboardDirectory = Join-Path $PSScriptRoot "..\Build\wwwroot"
        if (Test-Path $dashboardDirectory) {
            $existingDashboard = Get-Item -Force $dashboardDirectory
            if ($existingDashboard.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                cmd /c rmdir "$dashboardDirectory" | Out-Null
            }
            else {
                Remove-Item -Recurse -Force $dashboardDirectory
            }
        }

        $lucideDirectory = Join-Path $dashboardSource "assets"
        $lucidePath = Join-Path $lucideDirectory "lucide.min.js"
        if (!(Test-Path $lucidePath)) {
            New-Item -ItemType Directory -Path $lucideDirectory -Force | Out-Null
            Invoke-WebRequest `
                -Uri "https://unpkg.com/lucide@1.94.0/dist/umd/lucide.min.js" `
                -OutFile $lucidePath `
                -UseBasicParsing `
                -TimeoutSec 30 `
                -ErrorAction Stop
        }

        if ($Configuration -ieq "Debug") {
            New-Item -ItemType Junction -Path $dashboardDirectory -Target $dashboardSource -ErrorAction Stop | Out-Null
            Write-Output "Linked dashboard: $dashboardDirectory -> $dashboardSource"
        }
        else {
            New-Item -ItemType Directory -Path $dashboardDirectory -Force | Out-Null
            Copy-Item -Path (Join-Path $dashboardSource "*") -Destination $dashboardDirectory -Recurse -Force -ErrorAction Stop
        }
    }
    catch {
        Write-Output "Dashboard deployment failed: $($_.Exception.Message)"
        exit 1
    }

    if (!$DoNotStart) {
        Write-Output "Starting OasisBot Manager..."
        Start-Process `
            -FilePath (Join-Path $PSScriptRoot "..\Build\OasisBot-Manager.exe") `
            -WorkingDirectory (Join-Path $PSScriptRoot "..\Build")
    }
}
else {
    Write-Output "Build failed. Check build.log for details."
    exit $buildExitCode
}
