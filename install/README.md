# Driver release and patches

The installer in the [Releases](../../../releases) installs all of this for you. This folder keeps the pieces it is built from.

## Driver

`driver-v2.3/MT2FW11-amd64-20261111-MSSigned.zip` is release v2.3 (AMD64, signed by Microsoft) of the original project. Manual install, as administrator, from the unzipped `AMD64` folder:

```powershell
pnputil /add-driver AmtPtpDevice.inf /install
```

`driver-v2.3/pnputil-install.log` is the output of that command on the test PC.

SHA-256 of the zip: `CBCC67302E03B83733A3C4E42B1667E6AE3BFE333B33879CDE2F4115A6608121` (checked by `installer/build-installer.ps1`).

## Patches

`patches/` holds the two patches applied with `git am` to the original project (commits `f512f11` and `75201a6`):

- 0001: control panel runs without administrator rights, adds Dutch, builds on every push
- 0002: .NET 10 instead of .NET 8

## Build the control panel

```powershell
cd AmtPtpControlPanel.WinUI3
dotnet publish -p:PublishProfile=win-x64-folder
```

Output: `bin\publish\win-x64-folder\AmtPtpControlPanel.WinUI3.exe`
