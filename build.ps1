$ErrorActionPreference = "Stop"
param([switch]$BuildController)
$root = $PSScriptRoot
$out  = Join-Path $root "artifacts"

Write-Host "==> Building relay (net8.0)"
dotnet publish "$root/src/ZWCollab.Relay" -c Release -o "$out/relay"

Write-Host "==> Building ZWCAD plugin (net48)"
dotnet build "$root/src/ZWCollab.Plugin" -c Release -o "$out/plugin"

if ($BuildController) {
    Write-Host "==> Building COM controller (net8.0-windows)"
    dotnet build "$root/src/ZWCollab.Controller" -c Release -o "$out/controller" -p:EnableWindowsTargeting=true
}

Write-Host ""
Write-Host "Relay:    $out/relay/ZWCollab.Relay.exe   (LAN host, set ZWCOLLAB_TOKEN env var)"
Write-Host "Plugin:   $out/plugin/ZWCollab.Plugin.dll  (ZWCAD: NETLOAD -> select this DLL)"
Write-Host "Config:   copy config/relay.example.json to config/relay.json and fill url+token"
