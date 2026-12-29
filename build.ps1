# Builds DdoddoPDF into %LOCALAPPDATA%\DdoddoPDF.build (outside OneDrive).
#   powershell -ExecutionPolicy Bypass -File build.ps1            # app, framework-dependent (needs .NET 10 Desktop Runtime)
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Test      # also run the tests
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Package   # (alias -Installer) release files: portable zip + setup .exe (Inno Setup 6)
# (Messages are in English: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.)
param([switch]$Test, [Alias('Installer')][switch]$Package)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$base = Join-Path $env:LOCALAPPDATA 'DdoddoPDF.build'
$out = Join-Path $base 'out'

dotnet publish "$root\src\DdoddoPDF.App\DdoddoPDF.App.csproj" -c Release -r win-x64 --self-contained false -o $out -nologo -v q -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'App build failed' }
"Build done: $out"

if ($Test) {
    dotnet test "$root\tests\DdoddoPDF.Tests\DdoddoPDF.Tests.csproj" -nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
    dotnet test "$root\tests\DdoddoPDF.App.Tests\DdoddoPDF.App.Tests.csproj" -nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'App tests failed' }
}

if ($Package) {
    $ver = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version
    $pkg = Join-Path $base 'package\DdoddoPDF'
    if (Test-Path $pkg) { Remove-Item -Recurse -Force $pkg }
    dotnet publish "$root\src\DdoddoPDF.App\DdoddoPDF.App.csproj" -c Release -r win-x64 --self-contained true `
        -p:PublishReadyToRun=true -p:UseSharedCompilation=false -o $pkg -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Package build failed' }
    # Make sure the required files are in the release folder.
    foreach ($f in 'THIRD-PARTY-NOTICES.txt', 'LICENSE.txt') { Copy-Item "$root\$f" $pkg -Force }
    foreach ($f in 'DdoddoPDF.exe', 'pdfium.dll', 'THIRD-PARTY-NOTICES.txt', 'LICENSE.txt') {
        if (-not (Test-Path (Join-Path $pkg $f))) { throw "Missing in package: $f" }
    }
    Get-ChildItem $pkg -Filter *.pdb | Remove-Item
    $zip = Join-Path $base "DdoddoPDF-$ver-win-x64.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path $pkg -DestinationPath $zip
    "Package: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"

    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") |
            Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 not found (winget install JRSoftware.InnoSetup).' }
    $fileVer = ($ver -split '-')[0]
    & $iscc /Q "/DAppVersion=$ver" "/DFileVersion=$fileVer" "/DSourceDir=$pkg" "/DOutputDir=$base" "$root\installer\DdoddoPDF.iss"
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
    $setup = Join-Path $base "DdoddoPDF-$ver-setup.exe"
    "Installer: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
}
