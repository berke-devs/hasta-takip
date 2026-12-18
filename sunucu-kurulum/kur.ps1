# HastaTakip'i bu sunucuya kurar ya da gunceller. Yonetici PowerShell'inde: powershell -ExecutionPolicy Bypass -File .\kur.ps1
#
# Yalniz sunlari olusturur: $Klasor klasoru, icinde yalniz kurulum dosyasi duran $KurulumKlasoru, "HastaTakip" hizmeti, "HastaTakip" guvenlik duvari kurali (iki port, yalniz ic ag).
# Baska programin dosyasina, sitesine, hizmetine, portuna dokunmaz: portlar ya da adlar doluysa hicbir sey yapmadan durur.
param(
    [string]$Klasor = 'C:\HastaTakip',
    [string]$KurulumKlasoru = 'C:\Hasta Takip',
    [int]$IndirmePortu = 5270,
    [int]$Port = 5271,
    [switch]$KuralAcma,      # guvenlik duvari kurali acilmaz
    [switch]$YalnizBak       # hicbir sey degistirmez, yalniz denetler
)
$ErrorActionPreference = 'Stop'
$ad = 'HastaTakip'; $hesap = "NT SERVICE\$ad"
$paket = $PSScriptRoot
$exe = "$Klasor\Sunucu\HastaTakip.Sunucu.exe"
$komut = "`"$exe`" --klasor `"$Klasor`" --indirme-portu $IndirmePortu --port $Port"

function Get-Durum {
    $d = @{}
    Get-CimInstance Win32_Service | Where-Object Name -ne $ad | ForEach-Object { $d["hizmet: $($_.Name)"] = "$($_.PathName) | $($_.StartName) | $($_.StartMode)" }
    Get-NetFirewallRule -PolicyStore PersistentStore | Where-Object DisplayName -ne $ad | ForEach-Object { $d["kural: $($_.Name)"] = "$($_.Enabled) $($_.Action)" }
    Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -lt 49152 -and $_.LocalPort -notin $IndirmePortu, $Port } |
        ForEach-Object { $d["port: $($_.LocalAddress):$($_.LocalPort)"] = (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName }
    # Web programlari: hizmet yeniden baslarsa islem numarasi, ayari degisirse ozeti farkli cikar.
    Get-CimInstance Win32_Service | Where-Object { $_.Name -match '^(wamp|apache|mysql|maria|w3svc|postgres|mssql)' } | ForEach-Object { $d["calisan: $($_.Name)"] = "$($_.State) $($_.ProcessId)" }
    Get-ChildItem 'C:\wamp64\bin\apache\*\conf\*.conf', 'C:\wamp64\bin\*\*\my.ini' -ErrorAction SilentlyContinue | ForEach-Object { $d["ayar: $($_.FullName)"] = (Get-FileHash $_.FullName).Hash }
    $iis = "$env:windir\System32\inetsrv\config\applicationHost.config"
    if (Test-Path $iis) { $d['IIS ayar dosyasi'] = (Get-FileHash $iis).Hash }
    $d
}
function Test-Acik([int]$p) { $c = New-Object Net.Sockets.TcpClient; try { $c.Connect('127.0.0.1', $p); $true } catch { $false } finally { $c.Dispose() } }
function Invoke-Araci([string]$program, [string[]]$degerler) { $c = & $program @degerler; if ($LASTEXITCODE -ne 0) { throw "$program $($degerler -join ' '): $c" } }
# Hizmet "durdu" dese de islem dosyalari birakana kadar bekler; yoksa klasorun adi degistirilemez.
function Stop-Hizmet {
    Stop-Service $ad
    $bekle = [Diagnostics.Stopwatch]::StartNew()
    while (Get-Process -Name 'HastaTakip.Sunucu' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Klasor\*" }) {
        if ($bekle.Elapsed.TotalSeconds -gt 30) { throw 'HastaTakip sunucu programi 30 saniyede kapanmadi.' }
        Start-Sleep -Milliseconds 500
    }
}

# ---- Denetim ----
$kimlik = New-Object Security.Principal.WindowsPrincipal ([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $kimlik.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Yonetici olarak acilmis PowerShell gerekir.' }
$hizmet = Get-CimInstance Win32_Service -Filter "Name='$ad'"
$guncelleme = $null -ne $hizmet
if ($guncelleme -and $hizmet.PathName -notlike "`"$exe`"*") { throw "Bu sunucuda baska bir '$ad' hizmeti var: $($hizmet.PathName)" }
if (-not $guncelleme) {
    if (Test-Path $Klasor) { throw "$Klasor zaten var ama HastaTakip hizmeti yok. Icine bakmadan devam edilmez." }
    $dolu = Get-NetTCPConnection -State Listen -LocalPort $IndirmePortu, $Port -ErrorAction SilentlyContinue
    if ($dolu) { throw "Port dolu: $($dolu.LocalPort -join ', ')" }
}
$disk = Get-PSDrive -Name $Klasor.Substring(0, 1)
if ($disk.Free -lt 2GB) { throw "Diskte yer az: $([int]($disk.Free / 1MB)) MB" }
$duvar = @(Get-NetFirewallProfile | Where-Object { $_.Enabled -eq 'True' } | ForEach-Object Name)
Write-Host "Windows: $((Get-CimInstance Win32_OperatingSystem).Caption)"
Write-Host "Bos disk: $([int]($disk.Free / 1GB)) GB, guvenlik duvari acik: $(if ($duvar) { $duvar -join ', ' } else { 'hayir' })"
Write-Host "Yapilacak is: $(if ($guncelleme) { 'guncelleme' } else { 'ilk kurulum' }), klasor $Klasor, portlar $IndirmePortu ve $Port"
if ($YalnizBak) {
    Write-Host 'Dinlenen portlar:'
    Get-NetTCPConnection -State Listen | Where-Object LocalPort -lt 49152 | Sort-Object LocalPort -Unique |
        ForEach-Object { Write-Host "  $($_.LocalPort)  $((Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName)" }
    Write-Host 'Yalniz bakildi, hicbir sey degistirilmedi.'
    return
}

$once = Get-Durum

# ---- Program ----
$eski = "$Klasor\Sunucu.eski"
# Onceki kurulum geri donerken yarim kaldiysa calisan tek kopya Sunucu.eski'dir: silinmez.
if ($guncelleme -and (Test-Path $eski) -and -not (Test-Path "$Klasor\Sunucu\HastaTakip.Sunucu.exe")) { throw "$Klasor\Sunucu eksik, onceki surum $eski klasorunde. Once onu Sunucu adiyla geri koyun." }
if ($guncelleme) { Stop-Hizmet }
New-Item -ItemType Directory -Force -Path $Klasor, "$Klasor\Veri", "$Klasor\Paketler" | Out-Null
try {
    if (Test-Path $eski) { Remove-Item $eski -Recurse -Force }
    if (Test-Path "$Klasor\Sunucu") { Rename-Item "$Klasor\Sunucu" 'Sunucu.eski' }
}
catch { if ($guncelleme) { Start-Service $ad }; throw }
try {
    Copy-Item "$paket\Sunucu" "$Klasor\Sunucu" -Recurse
    if (-not $guncelleme) {
        New-Service -Name $ad -DisplayName $ad -Description 'Periyodik muayene takibi (HastaTakip) sunucu programi.' -BinaryPathName $komut -StartupType Automatic | Out-Null
        # Kendi dar yetkili hesabiyla calisir: yalniz kendi klasorune ulasir.
        Invoke-Araci 'sc.exe' @('config', $ad, 'obj=', $hesap)
        Invoke-Araci 'sc.exe' @('failure', $ad, 'reset=', '86400', 'actions=', 'restart/60000/restart/60000/restart/300000')
        # Saglik bilgisi: klasoru yalniz yoneticiler ve hizmet gorur.
        Invoke-Araci 'icacls.exe' @($Klasor, '/inheritance:r', '/grant:r', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-18:(OI)(CI)F', "${hesap}:(OI)(CI)RX")
        Invoke-Araci 'icacls.exe' @("$Klasor\Veri", '/grant:r', "${hesap}:(OI)(CI)M")
    }
    if ((Test-Path "$paket\sunucu.pfx") -and -not (Test-Path "$Klasor\Veri\sunucu.pfx")) { Copy-Item "$paket\sunucu.pfx" "$Klasor\Veri\sunucu.pfx" }

    Start-Service $ad
    $bekle = [Diagnostics.Stopwatch]::StartNew()
    while (-not ((Test-Acik $IndirmePortu) -and (Test-Acik $Port))) {
        if ($bekle.Elapsed.TotalSeconds -gt 40) { throw "Hizmet acildi ama portlar yanit vermiyor. $Klasor\Veri\hata.txt dosyasina bakin." }
        Start-Sleep -Milliseconds 500
    }

    # Kullanicilarin guncellemesi yeni sunucu calistiktan sonra: geri donulurse eski sunucu yeni surumu dagitmasin.
    # Surum listesi en son: yarim kopyalanmis paketi kimse gormesin.
    Get-ChildItem "$paket\Paketler" -File | Sort-Object { $_.Name -eq 'releases.win.json' } | ForEach-Object { Copy-Item $_.FullName "$Klasor\Paketler" -Force }
}
catch {
    Write-Warning "Kurulum tamamlanamadi: $_"
    if ($guncelleme -and (Test-Path $eski)) {
        try { Stop-Hizmet } catch { Write-Warning $_ }
        if (Test-Path "$Klasor\Sunucu") { Remove-Item "$Klasor\Sunucu" -Recurse -Force }
        Rename-Item $eski 'Sunucu'; Start-Service $ad
        Write-Warning 'Onceki surume donuldu.'
    }
    throw
}
if (Test-Path $eski) { Remove-Item $eski -Recurse -Force }

New-Item -ItemType Directory -Force -Path $KurulumKlasoru | Out-Null
Copy-Item "$paket\Paketler\HastaTakip-Kurulum.exe" $KurulumKlasoru -Force

# ---- Port ----
if (-not $duvar) { Write-Host 'Guvenlik duvari zaten kapali: kural acilmadi, ayara dokunulmadi.' }
elseif (-not $KuralAcma -and -not (Get-NetFirewallRule -DisplayName $ad -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $ad -Description 'HastaTakip: kurulum sayfasi ve program baglantisi, yalniz ic ag.' -Direction Inbound -Action Allow `
        -Protocol TCP -LocalPort $IndirmePortu, $Port -Program $exe -RemoteAddress '10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16' | Out-Null
}

# ---- Baska programlara dokunulmadi mi ----
$sonra = Get-Durum
$fark = @(@($once.Keys) + @($sonra.Keys) | Sort-Object -Unique | Where-Object { $once[$_] -ne $sonra[$_] })
Write-Host ''
if ($fark) { Write-Warning 'Kurulum sirasinda sunucuda degisenler (HastaTakip disinda):'; $fark | ForEach-Object { "  $_ : $($once[$_]) -> $($sonra[$_])" } }
else { Write-Host 'HastaTakip disinda degisen hizmet, port, kural ya da IIS ayari yok.' }
Write-Host "HastaTakip calisiyor. Kurulum sayfasi: http://$((Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -like '10.*' } | Select-Object -First 1).IPAddress):$IndirmePortu"
Write-Host "Kurulum dosyasi: $KurulumKlasoru\HastaTakip-Kurulum.exe"
