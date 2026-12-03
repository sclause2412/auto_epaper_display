$ErrorActionPreference = 'Stop'
$architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
switch ($architecture) {
    'X64' { $runtime = 'win-x64' }
    'Arm64' { $runtime = 'win-arm64' }
    default { throw "Unsupported Windows architecture: $architecture" }
}

$workDir = Join-Path $PSScriptRoot 'build'
try {
    New-Item -ItemType Directory -Force -Path $workDir | Out-Null
    $env:TEMP = Join-Path $workDir 'temp'
    $env:TMP = $env:TEMP
    New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
    $sdkDir = Join-Path $workDir "dotnet\$runtime"
    $cachedDotnet = Join-Path $sdkDir 'dotnet.exe'
    $dotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $dotnetPath = $null
    if ($dotnet) {
        $sdks = & $dotnet.Source --list-sdks
        if ($LASTEXITCODE -eq 0 -and @($sdks | Where-Object { $_ -match '^10\.' }).Count -gt 0) {
            $dotnetPath = $dotnet.Source
        }
    }
    if (-not $dotnetPath -and (Test-Path -LiteralPath $cachedDotnet)) {
        $sdks = & $cachedDotnet --list-sdks
        if ($LASTEXITCODE -eq 0 -and @($sdks | Where-Object { $_ -match '^10\.' }).Count -gt 0) {
            $dotnetPath = $cachedDotnet
        }
    }
    if (-not $dotnetPath) {
        Write-Host 'Downloading .NET 10 SDK into the build directory...'
        $installer = Join-Path $workDir 'dotnet-install.ps1'
        Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
        & $installer -Channel 10.0 -InstallDir $sdkDir -NoPath
        $dotnetPath = $cachedDotnet
        if (-not (Test-Path -LiteralPath $dotnetPath)) { throw 'The .NET SDK installation failed.' }
    }

    $publishDir = Join-Path $workDir "publish\$runtime"
    $artifactsDir = Join-Path $workDir 'artifacts'
    & $dotnetPath publish (Join-Path $PSScriptRoot 'DisplaySimulator.csproj') -c Release -r $runtime -o $publishDir --artifacts-path $artifactsDir --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the simulator failed.' }

    $outputDir = Join-Path $PSScriptRoot "bin\Release\$runtime"
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
    $output = Join-Path $outputDir 'DisplaySimulator.exe'
    Copy-Item (Join-Path $publishDir 'DisplaySimulator.exe') $output -Force
    Write-Host "Build complete: $output"
} catch {
    [Console]::Error.WriteLine($_)
    exit 1
}
