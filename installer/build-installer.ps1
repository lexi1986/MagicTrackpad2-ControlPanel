# Builds installer\output\MagicTrackpad2-Setup-<version>-x64.exe:
# publishes the control panel, unpacks the driver from install\driver-v2.3 and runs Inno Setup.
#
#   .\installer\build-installer.ps1 -Version 1.0.0
#
# Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).

param(
    [string]$Version = '1.0.0',
    [string]$DriverZip = "$PSScriptRoot\..\install\driver-v2.3\MT2FW11-amd64-20261111-MSSigned.zip",
    [string]$DriverSha256 = 'CBCC67302E03B83733A3C4E42B1667E6AE3BFE333B33879CDE2F4115A6608121'
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
$obj = Join-Path $PSScriptRoot 'obj'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }

if (Test-Path $obj) { Remove-Item $obj -Recurse -Force }
New-Item -ItemType Directory $obj | Out-Null

# 1. Driver: check the release hash, then take the AMD64 package.
Write-Host 'Driver...' -ForegroundColor Cyan
$hash = (Get-FileHash $DriverZip -Algorithm SHA256).Hash
if ($hash -ne $DriverSha256) { throw "Driver zip hash $hash does not match $DriverSha256" }
Expand-Archive $DriverZip "$obj\driver-zip"
$inf = Get-ChildItem "$obj\driver-zip" -Recurse -Filter AmtPtpDevice.inf | Where-Object { $_.Directory.Name -eq 'AMD64' } | Select-Object -First 1
if (-not $inf) { throw 'AMD64\AmtPtpDevice.inf not found in the driver zip' }
$driverDir = $inf.Directory.FullName

# 2. Control panel: self-contained publish with the version stamped in.
Write-Host 'Control panel...' -ForegroundColor Cyan
$appDir = "$obj\app"
dotnet publish "$root\AmtPtpControlPanel.WinUI3\AmtPtpControlPanel.WinUI3.csproj" `
    -p:PublishProfile=win-x64-folder -p:PublishDir="$appDir\" -p:Version=$Version -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Get-ChildItem $appDir -Filter *.pdb -Recurse | Remove-Item

# 3. Small wizard image, in the sizes Inno Setup picks from per DPI.
Add-Type -AssemblyName System.Drawing
$png = [Drawing.Image]::FromFile("$root\AmtPtpControlPanel.WinUI3\Resources\Trackpad.png")
foreach ($size in 55, 64, 69, 83, 92, 110, 119, 138) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::White)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.DrawImage($png, 0, 0, $size, $size)
    $g.Dispose()
    $bmp.Save("$obj\small-$size.bmp", [Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}
$png.Dispose()

# 4. Installer.
Write-Host 'Installer...' -ForegroundColor Cyan
& $iscc /Q "/DAppVersion=$Version" "/DAppDir=$appDir" "/DDriverDir=$driverDir" "$PSScriptRoot\setup.iss"
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

$out = Get-Item "$PSScriptRoot\output\MagicTrackpad2-Setup-$Version-x64.exe"
$sha = (Get-FileHash $out.FullName -Algorithm SHA256).Hash
Set-Content "$($out.FullName).sha256" "$sha  $($out.Name)"
Write-Host ("Klaar: {0} ({1:N1} MB)`nSHA-256: {2}" -f $out.FullName, ($out.Length / 1MB), $sha) -ForegroundColor Green
