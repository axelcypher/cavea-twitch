# Laedt libmpv-2.dll aus dem mpv-dev-Paket von shinchiro/mpv-winbuild-cmake nach lib\.
# Standard ist der geprueft eingesetzte Stand; seine SHA-256 steht hier fest und wird zusaetzlich zur
# Pruefsumme der GitHub-Release-API verglichen. Fuer ein anderes Release -Release und -Sha256 angeben.
param(
    [string]$Ziel = (Join-Path $PSScriptRoot '..\lib'),
    [string]$Release = '20261021',
    [string]$Sha256 = 'efc719eff3dc5954b4a5efc800632808bcec01cc9034940dd14e5eb7fe9ea633'
)

$ErrorActionPreference = 'Stop'
$api = if ($Release -eq 'latest') {
    'https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest'
} else {
    "https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/tags/$Release"
}

$info = Invoke-RestMethod $api -Headers @{ 'User-Agent' = 'cavea-setup' }
$paket = $info.assets | Where-Object { $_.name -match '^mpv-dev-x86_64-\d{8}-git-[0-9a-f]+\.7z$' } | Select-Object -First 1
if (-not $paket) { throw "Kein mpv-dev-x86_64-Paket im Release $($info.tag_name) gefunden." }
if (-not $paket.digest -or $paket.digest -notmatch '^sha256:([0-9a-f]{64})$') {
    throw "Release $($info.tag_name) liefert keine SHA-256-Pruefsumme fuer $($paket.name)."
}
$erwartet = $Matches[1]
if ($Sha256 -and $Release -ne 'latest' -and $erwartet -ne $Sha256.ToLowerInvariant()) {
    throw "Die Release-API meldet fuer $($paket.name) eine andere Pruefsumme ($erwartet) als hinterlegt ($Sha256)."
}

$arbeit = Join-Path ([IO.Path]::GetTempPath()) ("cavea-libmpv-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $arbeit | Out-Null
try {
    $archiv = Join-Path $arbeit $paket.name
    Write-Host "Lade $($paket.name) ($([math]::Round($paket.size / 1MB, 1)) MB) ..."
    Invoke-WebRequest $paket.browser_download_url -OutFile $archiv -Headers @{ 'User-Agent' = 'cavea-setup' }

    $ist = (Get-FileHash $archiv -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($ist -ne $erwartet) { throw "Pruefsumme stimmt nicht: erwartet $erwartet, erhalten $ist." }

    $entpackt = Join-Path $arbeit 'entpackt'
    New-Item -ItemType Directory -Path $entpackt | Out-Null
    # Das tar von Windows (bsdtar) entpackt 7z; ersatzweise 7-Zip, falls installiert.
    tar -xf $archiv -C $entpackt
    if ($LASTEXITCODE -ne 0) {
        $siebenZip = Get-Command 7z -ErrorAction SilentlyContinue
        if (-not $siebenZip) { throw "Entpacken mit tar fehlgeschlagen (Code $LASTEXITCODE) und 7-Zip ist nicht installiert." }
        & $siebenZip.Source x $archiv "-o$entpackt" -y | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Entpacken mit 7-Zip fehlgeschlagen (Code $LASTEXITCODE)." }
    }

    $dll = Get-ChildItem $entpackt -Recurse -Filter 'libmpv-2.dll' | Select-Object -First 1
    if (-not $dll) { throw "libmpv-2.dll nicht im Paket gefunden." }

    New-Item -ItemType Directory -Path $Ziel -Force | Out-Null
    Copy-Item $dll.FullName (Join-Path $Ziel 'libmpv-2.dll') -Force
    @(
        "release=$($info.tag_name)"
        "paket=$($paket.name)"
        "sha256=$erwartet"
        "quelle=$($paket.browser_download_url)"
    ) | Set-Content (Join-Path $Ziel 'libmpv-quelle.txt') -Encoding utf8
    Write-Host "libmpv-2.dll aus $($info.tag_name) liegt in $((Resolve-Path $Ziel).Path)."
}
finally {
    Remove-Item $arbeit -Recurse -Force -ErrorAction SilentlyContinue
}
