# HastaTakip'i bu sunucudan kaldirir. Kayitlar ($Klasor\Veri) SILINMEZ, yerinde kalir. Baska programa dokunmaz.
param([string]$Klasor = 'C:\HastaTakip')
$ErrorActionPreference = 'Stop'
$ad = 'HastaTakip'
$hizmet = Get-CimInstance Win32_Service -Filter "Name='$ad'"
if ($hizmet) {
    if ($hizmet.PathName -notlike "`"$Klasor\Sunucu\*") { throw "'$ad' hizmeti bu klasorun degil: $($hizmet.PathName)" }
    Stop-Service $ad
    sc.exe delete $ad | Out-Null
}
Get-NetFirewallRule -DisplayName $ad -ErrorAction SilentlyContinue | Remove-NetFirewallRule
foreach ($k in 'Sunucu', 'Sunucu.eski', 'Paketler') { if (Test-Path "$Klasor\$k") { Remove-Item "$Klasor\$k" -Recurse -Force } }
Write-Host "HastaTakip kaldirildi. Kayitlar duruyor: $Klasor\Veri"
