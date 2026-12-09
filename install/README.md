# Installatie op deze pc

## Driver

`driver-v2.3/MT2FW11-amd64-20261111-MSSigned.zip` is de release v2.3 (AMD64, door Microsoft ondertekend) van het originele project. Geïnstalleerd op 2026-12-08 als beheerder:

```powershell
pnputil /add-driver AmtPtpDevice.inf /install
```

Uitkomst staat in `driver-v2.3/pnputil-install.log` (gepubliceerd als `oem149.inf`).

SHA-256 van de zip: `CBCC67302E03B83733A3C4E42B1667E6AE3BFE333B33879CDE2F4115A6608121`

## Patches

`patches/` bevat de twee patches die met `git am` op het originele project zijn toegepast (commits `f512f11` en `75201a6`):

- 0001: configuratiescherm zonder beheerdersrechten, Nederlands, bouwen bij elke push
- 0002: .NET 10 in plaats van .NET 8

## Configuratiescherm bouwen

```powershell
cd AmtPtpControlPanel.WinUI3
dotnet publish -p:PublishProfile=win-x64-folder
```

Resultaat: `bin\publish\win-x64-folder\AmtPtpControlPanel.WinUI3.exe`
