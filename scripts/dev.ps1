[CmdletBinding()]
param(
    [ValidateSet('Build', 'Run', 'Test', 'Editor')]
    [string] $Task = 'Run',
    [string] $GodotPath = $env:GODOT_EXE
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$engineFolder = 'Godot_v4.7.2-stable_mono_win64'
if (-not $GodotPath) {
    $GodotPath = Join-Path $root ".tools\$engineFolder\${engineFolder}_console.exe"
}
if (-not (Test-Path -LiteralPath $GodotPath -PathType Leaf)) {
    throw 'Godot 4.7.2 .NET console executable not found. See README.md for setup or pass -GodotPath.'
}
$GodotPath = (Resolve-Path -LiteralPath $GodotPath).Path
$bundledPackages = Join-Path (Split-Path -Parent $GodotPath) 'GodotSharp\Tools\nupkgs'
if (-not (Test-Path -LiteralPath $bundledPackages -PathType Container)) {
    throw 'Keep the Godot .NET executable with its GodotSharp folder.'
}

$packageSource = Join-Path $root '.tools\godot-packages'
New-Item -ItemType Directory -Force $packageSource | Out-Null
Get-ChildItem -LiteralPath $bundledPackages -Filter '*.nupkg' -File | Copy-Item -Destination $packageSource

$previousCliHome = $env:DOTNET_CLI_HOME
$previousToolsSetting = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$previousCertificateSetting = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
Push-Location -LiteralPath $root
try {
    $env:DOTNET_CLI_HOME = Join-Path $root '.tools\dotnet'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    dotnet build ProjectActuate.csproj --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed with exit code $LASTEXITCODE."
    }

    switch ($Task) {
        'Run' {
            & $GodotPath --path $root
        }
        'Editor' {
            & $GodotPath --path $root --editor
        }
        'Test' {
            dotnet run --project tests/contract/ContractChecks.csproj
            if ($LASTEXITCODE -ne 0) {
                throw "Standalone robot contract tests failed with exit code $LASTEXITCODE."
            }
            dotnet run --project tests/avm/AvmChecks.csproj
            if ($LASTEXITCODE -ne 0) {
                throw "Standalone AVM tests failed with exit code $LASTEXITCODE."
            }
            dotnet run --project tests/actasm/ActAsmChecks.csproj
            if ($LASTEXITCODE -ne 0) {
                throw "Standalone ActASM tests failed with exit code $LASTEXITCODE."
            }
            dotnet run --project tests/actscript/ActScriptChecks.csproj
            if ($LASTEXITCODE -ne 0) {
                throw "Standalone ActScript tests failed with exit code $LASTEXITCODE."
            }
            function Invoke-SmokeScene($scene, $fps, $success) {
                Write-Output "Running $scene at $fps fixed FPS"
                $output = & $GodotPath --headless --path $root --fixed-fps $fps --quit-after 2400 "res://tests/$scene.tscn"
                $testExitCode = $LASTEXITCODE
                $output | Write-Output
                if ($testExitCode -ne 0 -or $output -notcontains $success) {
                    throw "$scene did not complete successfully at $fps fixed FPS (Godot exit $testExitCode)."
                }
            }

            Invoke-SmokeScene PhysicsSmoke 60 'Physics smoke test passed.'
            Invoke-SmokeScene SensorSmoke 30 'Sensor smoke test passed.'
            Invoke-SmokeScene SensorSmoke 120 'Sensor smoke test passed.'
            Invoke-SmokeScene FirmwareSmoke 60 'Firmware smoke test passed.'
            Invoke-SmokeScene ContractSmoke 60 'Robot contract smoke test passed.'
            Invoke-SmokeScene AvmSmoke 60 'AVM integration smoke test passed.'
            Invoke-SmokeScene ActAsmSmoke 60 'ActASM integration smoke test passed.'
        }
    }

    if ($Task -ne 'Build' -and $LASTEXITCODE -ne 0) {
        throw "Godot exited with code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
    $env:DOTNET_CLI_HOME = $previousCliHome
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previousToolsSetting
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $previousCertificateSetting
}

