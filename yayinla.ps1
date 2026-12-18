# Yeni surum hazirlar: denetimler, sunucu programi, kullanicilarin kurulum ve guncelleme paketi.
#   .\yayinla.ps1 -Surum 3.0.1               (guncelleme)
#   .\yayinla.ps1 -Surum 3.0.0 -IlkKurulum   (yeni sunucu: sertifikanin gizli anahtari da pakete girer)
# Cikti: Yayin\HastaTakip-Sunucu-<surum>.zip. Sunucuda acilip kur.ps1 calistirilir; kullanicilarin programi acilista kendini yeniler.
# Yayin klasoru silinmemeli: sunucu.json (adres ve sertifikanin parmak izi) ve onceki paketler orada durur.
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Surum,
    [string]$Adres = 'https://sunucu:5271',
    [string]$Yayin,
    [switch]$IlkKurulum
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Yayin) { $Yayin = "$root\Yayin" } # param icinde $PSScriptRoot bos gelebiliyor
$ara = Join-Path $env:TEMP 'HastaTakip-Yayin'
function Test-Son([string]$is) { if ($LASTEXITCODE -ne 0) { throw "$is olmadi." } }

dotnet run --project "$root\HastaTakip.Tests"
Test-Son 'Denetimler gecmedi; yayin'
if (Test-Path $ara) { Remove-Item $ara -Recurse -Force }
New-Item -ItemType Directory -Force -Path "$Yayin\Paketler", "$ara\paket" | Out-Null

$ortak = '-c', 'Release', '-r', 'win-x64', '--self-contained', '-p:RuntimeFrameworkVersion=10.0.15', '-p:DebugType=none', "-p:Version=$Surum", '-v', 'q', '--nologo'
dotnet publish "$root\HastaTakip.Server" @ortak -o "$ara\paket\Sunucu"
Test-Son 'Sunucu derlemesi'

# Sertifika bir kez uretilir. Gizli anahtari yalniz ilk kurulum paketine girer; istemciye parmak izi yeter.
$sunucu = "$Yayin\sunucu.json"
if (-not (Test-Path $sunucu)) {
    # Yeni sertifikali guncelleme kurulan programlarin sunucuya baglanmasini keser: yalniz ilk kurulumda uretilir.
    if (-not $IlkKurulum) { throw "$sunucu yok. Guncelleme sunucunun sertifikasiyla yapilmali: Yayin klasorunu geri getirin (ilk kurulumsa -IlkKurulum)." }
    $iz = & "$ara\paket\Sunucu\HastaTakip.Sunucu.exe" --sertifika $Yayin
    Test-Son 'Sertifika'
    [IO.File]::WriteAllText($sunucu, (@{ url = $Adres; fingerprint = "$iz".Trim() } | ConvertTo-Json))
}
if ($IlkKurulum) { Copy-Item "$Yayin\sunucu.pfx" "$ara\paket" }

dotnet publish "$root\HastaTakip.Desktop" @ortak -o "$ara\istemci"
Test-Son 'Program derlemesi'
Copy-Item $sunucu "$ara\istemci\sunucu.json"
vpk pack --packId Ornek.HastaTakip --packTitle HastaTakip --packAuthors 'Örnek Ambalaj' --packVersion $Surum --packDir "$ara\istemci" `
    --mainExe HastaTakip.exe --icon "$root\HastaTakip.Desktop\Assets\hastatakip.ico" --outputDir "$Yayin\Paketler"
Test-Son 'Kurulum paketi'

New-Item -ItemType Directory -Force -Path "$ara\paket\Paketler" | Out-Null
Copy-Item "$Yayin\Paketler\*-$Surum-*.nupkg", "$Yayin\Paketler\releases.win.json" "$ara\paket\Paketler"
Copy-Item "$Yayin\Paketler\Ornek.HastaTakip-win-Setup.exe" "$ara\paket\Paketler\HastaTakip-Kurulum.exe"
Copy-Item "$root\sunucu-kurulum\*.ps1" "$ara\paket"
$zip = "$Yayin\HastaTakip-Sunucu-$Surum.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$ara\paket\*" -DestinationPath $zip -CompressionLevel Fastest
Remove-Item $ara -Recurse -Force
Write-Host "Hazir: $zip ($([int]((Get-Item $zip).Length / 1MB)) MB)"
