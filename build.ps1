<#
.SYNOPSIS
    Chino Repo Manager build script. Uses the .NET SDK installed on this machine and the
    machine's NuGet cache (NUGET_PACKAGES); nothing is downloaded into the project.

.EXAMPLE
    ./build.ps1                    # restore + build (Debug)
    ./build.ps1 test               # run unit / integration tests
    ./build.ps1 run                # build and start the app
    ./build.ps1 publish            # dist/ChinoRepoManager/ChinoRepoManager.exe (needs .NET 10 Desktop Runtime)
    ./build.ps1 publish -SelfContained   # dist/ChinoRepoManager-sc/ChinoRepoManager.exe (no runtime needed, larger)
    ./build.ps1 clean
    ./build.ps1 env                # show the SDK and NuGet cache folders in use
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
$Root = $PSScriptRoot
$Sdk = (Get-Content (Join-Path $Root 'global.json') -Raw | ConvertFrom-Json).sdk
$SdkVersion = $Sdk.version

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO               = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

# The NuGet cache location is a user-level setting of this machine. A shell started
# before it was set does not see it yet, so fall back to the User-scope value.
foreach ($name in 'NUGET_PACKAGES', 'NUGET_HTTP_CACHE_PATH', 'NUGET_PLUGINS_CACHE_PATH') {
    if (-not [Environment]::GetEnvironmentVariable($name)) {
        $value = [Environment]::GetEnvironmentVariable($name, 'User')
        if ($value) { [Environment]::SetEnvironmentVariable($name, $value) }
    }
}
if (-not $env:NUGET_PACKAGES) {
    Write-Warning 'NUGET_PACKAGES is not set: packages will go to %USERPROFILE%\.nuget\packages.'
}

# Use the machine-wide SDK: dotnet on PATH, else the default install folder.
function Find-Dotnet {
    $cmd = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    $default = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (Test-Path $default) { return $default }
    throw ".NET SDK not found. Install the .NET 10 SDK ($SdkVersion or later), e.g. 'winget install Microsoft.DotNet.SDK.10', then open a new shell."
}

# global.json is resolved from the current folder, so call this inside $Root.
function Assert-Sdk {
    $version = & $Dotnet --version 2>&1
    if ($LASTEXITCODE) {
        throw "No .NET SDK matching global.json ($SdkVersion, rollForward $($Sdk.rollForward)) found for $Dotnet. Installed SDKs:`n$(& $Dotnet --list-sdks | Out-String)Install the .NET 10 SDK, e.g. 'winget install Microsoft.DotNet.SDK.10'."
    }
    Write-Host "Using .NET SDK $version ($Dotnet)" -ForegroundColor DarkGray
}

function Invoke-Dotnet {
    & $Dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $($args -join ' ') failed ($LASTEXITCODE)" }
}

$Dotnet = Find-Dotnet
Push-Location $Root
try {
    Assert-Sdk
    $App = 'src/ChinoRepoManager/ChinoRepoManager.csproj'
    switch ($Task) {
        'env' {
            & $Dotnet --info | Select-Object -First 12
            & $Dotnet nuget locals all --list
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
            if (Test-Path $out) { Get-ChildItem $out -Exclude 'config.yaml', 'config.json', 'config.yaml.multitag*.bak', 'config.json.bak', 'cache.json' | Remove-Item -Recurse -Force }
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
