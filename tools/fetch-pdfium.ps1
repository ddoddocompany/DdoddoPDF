# pdfium 미리 빌드본(bblanchon/pdfium-binaries)을 받아 third_party\pdfium 에 푼다.
# 정해 둔 SHA256 과 다르면 중단한다.
param([string]$Root = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$tag = 'chromium/8193'
$name = 'pdfium-win-x64.tgz'
$sha256 = '7af887b8d1644395b5b2f536c67e58c8901e6cd5d3ae78b6d1aa94e6cb92017f'
$url = "https://github.com/bblanchon/pdfium-binaries/releases/download/$tag/$name"
$dest = Join-Path $Root 'third_party\pdfium'
$tmp = Join-Path $env:TEMP "ddoddopdf-fetch-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $tmp, $dest | Out-Null
try {
    $file = Join-Path $tmp $name
    Invoke-WebRequest -Uri $url -OutFile $file -UseBasicParsing
    $actual = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $sha256) { throw "SHA256 불일치: $actual" }
    & "$env:SystemRoot\System32\tar.exe" -xzf $file -C $tmp
    if ($LASTEXITCODE -ne 0) { throw 'tar 실패' }
    Copy-Item (Join-Path $tmp 'bin\pdfium.dll') $dest -Force
    Copy-Item (Join-Path $tmp 'LICENSE') $dest -Force
    if (Test-Path (Join-Path $tmp 'licenses')) { Copy-Item (Join-Path $tmp 'licenses') $dest -Recurse -Force }
    if (Test-Path (Join-Path $tmp 'VERSION')) { Copy-Item (Join-Path $tmp 'VERSION') $dest -Force }
    "받음: $tag $name"
    "dll SHA256: " + (Get-FileHash (Join-Path $dest 'pdfium.dll') -Algorithm SHA256).Hash
} finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
