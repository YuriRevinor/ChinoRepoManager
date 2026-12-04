<#
.SYNOPSIS
    Chino Repo Manager build script. Every tool it needs lives under .tool/ in this folder.

.EXAMPLE
    ./build.ps1                    # restore + build (Debug)
    ./build.ps1 test               # run unit / integration tests
    ./build.ps1 run                # build and start the app
    ./build.ps1 publish            # dist/ChinoRepoManager/ChinoRepoManager.exe (needs .NET 10 Desktop Runtime)
    ./build.ps1 publish -SelfContained   # dist/ChinoRepoManager-sc/ChinoRepoManager.exe (no runtime needed, larger)
    ./build.ps1 clean
#>
[CmdletBinding()]
param(
    [ValidateSet('build', 'test', 'run', 'publish', 'clean', 'env')]
    [string]$Task = 'build',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration,
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$Root      = $PSScriptRoot
$Tool      = Join-Path $Root '.tool'
$DotnetDir = Join-Path $Tool 'dotnet'
$Dotnet    = Join-Path $DotnetDir 'dotnet.exe'
$SdkVersion = (Get-Content (Join-Path $Root 'global.json') -Raw | ConvertFrom-Json).sdk.version

# ---- Keep the whole toolchain (SDK, NuGet caches, CLI home) inside .tool -----
$env:DOTNET_ROOT                 = $DotnetDir
$env:DOTNET_CLI_HOME             = Join-Path $Tool 'dotnet-home'
$env:NUGET_PACKAGES              = Join-Path $Tool 'nuget\packages'
$env:NUGET_HTTP_CACHE_PATH       = Join-Path $Tool 'nuget\http-cache'
$env:NUGET_PLUGINS_CACHE_PATH    = Join-Path $Tool 'nuget\plugins-cache'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO               = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_MULTILEVEL_LOOKUP    = '0'
$env:PATH = "$DotnetDir;$env:PATH"

function Install-Sdk {
    if ((Test-Path $Dotnet) -and (& $Dotnet --list-sdks | Select-String -SimpleMatch $SdkVersion)) { return }
    Write-Host "Installing .NET SDK $SdkVersion into $DotnetDir ..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Force $Tool | Out-Null
    $installer = Join-Path $Tool 'dotnet-install.ps1'
    if (-not (Test-Path $installer)) {
        Invoke-WebRequest -UseBasicParsing 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
    }
    & $installer -Version $SdkVersion -InstallDir $DotnetDir -NoPath
    if ($LASTEXITCODE) { throw "dotnet-install failed ($LASTEXITCODE)" }
}

function Invoke-Dotnet {
    & $Dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $($args -join ' ') failed ($LASTEXITCODE)" }
}

Install-Sdk
Push-Location $Root
try {
    $App = 'src/ChinoRepoManager/ChinoRepoManager.csproj'
    switch ($Task) {
        'env' {
            Write-Host "Toolchain environment set for this PowerShell session only if dot-sourced: . ./build.ps1 env"
            & $Dotnet --info | Select-Object -First 12
        }
        'build' {
            Invoke-Dotnet build ChinoRepoManager.slnx -c ($Configuration ? $Configuration : 'Debug')
        }
        'test' {
            Invoke-Dotnet test ChinoRepoManager.slnx -c ($Configuration ? $Configuration : 'Debug')
        }
        'run' {
            Invoke-Dotnet build $App -c ($Configuration ? $Configuration : 'Debug')
            $cfg = ($Configuration ? $Configuration : 'Debug')
            Start-Process (Join-Path $Root "src/ChinoRepoManager/bin/$cfg/net10.0-windows/ChinoRepoManager.exe")
        }
        'publish' {
            $cfg = ($Configuration ? $Configuration : 'Release')
            $out = Join-Path $Root ($SelfContained ? 'dist/ChinoRepoManager-sc' : 'dist/ChinoRepoManager')
            if (Test-Path $out) { Get-ChildItem $out -Exclude 'config.yaml', 'config.json', 'config.json.bak', 'cache.json' | Remove-Item -Recurse -Force }
            $publishArgs = @(
                'publish', $App, '-c', $cfg, '-r', 'win-x64', '-o', $out,
                '-p:PublishSingleFile=true', '-p:PublishReadyToRun=true',
                '-p:DebugType=none', '-p:GenerateDocumentationFile=false'
            )
            if ($SelfContained) {
                $publishArgs += @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
            } else {
                $publishArgs += @('--self-contained', 'false')
            }
            Invoke-Dotnet @publishArgs
            Get-ChildItem $out | Format-Table Name, @{ n = 'Size(MB)'; e = { [math]::Round($_.Length / 1MB, 2) } } -AutoSize
        }
        'clean' {
            Get-ChildItem -Path src, tests -Include bin, obj -Recurse -Directory -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
            if (Test-Path dist) { Remove-Item dist -Recurse -Force }
        }
    }
}
finally {
    Pop-Location
}
