# Magic Trackpad 2 voor Windows, met een configuratiescherm zoals op de Mac

Een fork van [vitoplantamura/MagicTrackpad2ForWindows](https://github.com/vitoplantamura/MagicTrackpad2ForWindows): de door Microsoft ondertekende driver voor de Apple Magic Trackpad 2, met een **volledig opnieuw ontworpen configuratiescherm**. Je beheert de trackpad ermee zoals op een Mac: vergelijkbare pagina's, geanimeerde voorbeelden van elk gebaar, en een pop-up als je de trackpad aanzet, net als bij Surface-accessoires.

De driver zelf is ongewijzigd (release v2.3). Al het werk in deze fork zit in het configuratiescherm (`AmtPtpControlPanel.WinUI3`).

![Overzicht](assets/screenshots/overzicht.png)

## Wat het configuratiescherm doet

### Indeling zoals de trackpad-instellingen van macOS

| Pagina | Inhoud |
|---|---|
| **Overzicht** | Status (USB of Bluetooth, driver actief), batterijniveau, snelle instellingen als tegels, snelkoppelingen |
| **Aanwijzen en klikken** | Snelheid aanwijzer, klikgedrag van de Force Touch-knop, klikkracht, stil klikken, tik om te klikken, secundaire klik, twee keer tikken om te slepen, precisie-opties |
| **Scrollen en zoomen** | Natuurlijk scrollen, scrollen met twee vingers, knijpen om te zoomen |
| **Meer gebaren** | De Windows-gebaren met drie en vier vingers, met de Mac-tegenhanger erbij (Taakweergave is Mission Control, Zoeken is Spotlight) |
| **Live weergave** | Wat de trackpad op dit moment registreert: vingers, druk, handpalm |
| **Algemeen** | Starten met Windows, taal, thema, gevoeligheid na typen, geavanceerde driver-opties |

Op elke pagina staat een getekende trackpad die het gebaar voordoet. Wijs je een instelling aan (of ga je er met Tab naartoe), dan laat hij precies dat gebaar zien.

![Aanwijzen en klikken](assets/screenshots/aanwijzen-en-klikken.png)

![Scrollen en zoomen](assets/screenshots/scrollen-en-zoomen.png)

### Twee soorten instellingen, duidelijk gescheiden

- **Windows-touchpadinstellingen** (snelheid, tikken, scrollen, zoomen, gevoeligheid) werken **direct en zonder beheerdersrechten**. Ze gaan via de officiële Windows-API (`SPI_GETTOUCHPADPARAMETERS` / `SPI_SETTOUCHPADPARAMETERS`, Windows 11 24H2 en nieuwer). Wijzig je ze in Windows-instellingen, dan ziet de app dat meteen. Ze gelden voor alle touchpads op de pc, ook die van een laptop; de app zegt dat er ook bij.
- **Driver-instellingen** (klikgedrag, klikkracht, stil klikken, precisie) hebben een **schildje**. Wijzig je er een, dan verschijnt onderin een balk met *Terugzetten* en *Toepassen*. Toepassen vraagt Windows om toestemming (UAC) en schrijft de instelling voor zowel de USB- als de Bluetooth-driver.

![Toepassen-balk](assets/screenshots/toepassen-balk.png)

De app zelf draait gewoon zonder beheerdersrechten. Alleen het opslaan van driver-instellingen gebeurt via een apart verhoogd hulpproces.

### Trackpad vinden en koppelen, zoals Swift Pair

De Magic Trackpad ondersteunt geen Swift Pair, dus de app zoekt zelf. Zolang er nog geen Magic Trackpad gekoppeld is, zoekt hij op de achtergrond naar ongekoppelde Bluetooth-apparaten (15 seconden zoeken, 15 seconden pauze, omdat zoeken de Bluetooth-radio bezet houdt). Zet je de trackpad aan, dan verschijnt rechtsonder een kaart:

![Gevonden](assets/screenshots/kaart-gevonden.png)

*Koppelen* koppelt direct, zonder code. Vraagt de trackpad om een code te vergelijken, of mislukt het koppelen, dan opent het Windows-venster *Apparaat toevoegen*. Is hij gekoppeld en verbonden, dan volgt de verbonden-kaart. Klik je daarop, dan opent het configuratiescherm.

![Verbonden](assets/screenshots/kaart-verbonden.png)

### Systeemvak

- Een eigen icoon (een zilveren Magic Trackpad, per formaat apart getekend zodat hij ook op 16 px scherp is).
- Tooltip en menu tonen de status en het batterijniveau, bijvoorbeeld *Verbonden via Bluetooth - 80%*.
- Snelle schakelaars in het menu: *Tik om te klikken* en *Natuurlijk scrollen*.
- Een melding als de batterij onder 20% komt (één keer per ontlading).
- Minimaliseren en sluiten verbergen het venster in het systeemvak; *Afsluiten* staat in het menu.
- *Starten met Windows* start de app verborgen in het systeemvak.
- Er draait altijd maar één exemplaar; nog een keer starten haalt het bestaande venster naar voren.

### Verder

- Nederlands en Engels, licht en donker thema (of volgens Windows), Mica-achtergrond zoals Windows 11.
- De status reageert binnen enkele seconden op verbinden en loskoppelen.
- Schermlezers krijgen bij elke schakelaar de naam en de omschrijving.

## Wat we gedaan hebben

1. **Driver v2.3 geïnstalleerd** (AMD64, door Microsoft ondertekend) met `pnputil`. Release, installatielog en de SHA-256 staan in [`install/`](install/README.md).
2. **Twee patches toegepast** op het origineel (commits `f512f11` en `75201a6`): het configuratiescherm draait zonder beheerdersrechten en kent Nederlands (0001), en het gebruikt .NET 10 in plaats van .NET 8, waarvan de ondersteuning is gestopt (0002).
3. **Het configuratiescherm opnieuw opgebouwd**:

| Commit | Wat |
|---|---|
| `07f8d4a` | Nieuw ontwerp in macOS-stijl, Windows-touchpadinstellingen, gebaren-animaties, Toepassen-balk, systeemvak met status en schakelaars, thema |
| `d2a22dd`, `e900db9` | Zilveren trackpad-icoon voor systeemvak, venster, taakbalk en exe |
| `7c21514` | Kaart bij de eerste keer verbinden |
| `175ac51` | Nieuwe trackpad vinden en koppelen vanuit een kaart |
| `7504167` | Uitgezette trackpad gold nog als verbonden: opgelost |
| `ff55a54` | Uitzetten binnen enkele seconden zien in plaats van na een minuut |
| `3bd29f1` | Driver-release, installatielog en patches in `install/` |
| `08e19e8` | Via USB stond de driver ten onrechte als niet actief |
| `8605c1e` | Installer |

## Getest

Op 2026-12-09 met een echte Magic Trackpad 2 (USB-C-model, PID 0324) via Bluetooth en USB, op Windows 11 25H2:

| Test | Resultaat |
|---|---|
| Nieuwe trackpad aanzetten | Gevonden als *Magic Trackpad*, kaart verschenen |
| Koppelen vanuit de kaart | Gekoppeld en verbonden; driver `AmtPtpHidFilter` actief op de trackpad |
| Status en batterij | Verbonden via Bluetooth, 80% |
| Toepassen, UAC goedgekeurd | Opgeslagen voor beide drivers, blijft bewaard na herstart |
| Toepassen, UAC geweigerd | Niets gewijzigd, geen foutmelding, balk blijft staan |
| Trackpad uit en weer aan | Status volgt binnen enkele seconden |
| Windows-instellingen uit de app | Direct actief, oorspronkelijke waarden exact teruggezet na de test |
| USB-kabel erin | Bluetooth laat los, USB-driver `AmtPtpDeviceUsbUm` actief, trackpad werkt |
| Batterij via USB | 84%, na het aanzetten van *Drivertoegang zonder beheerdersrechten* en de kabel opnieuw insteken |
| Kabel eruit en erin | Status en batterij binnen 3 seconden terug |
| Gebaren met drie en vier vingers | Werken |

**Nog niet getest:** de snelle schakelaars in het systeemvakmenu. Via USB geeft één onderdeel van de trackpad (`MI_00`, *USB Input Device*) foutcode 10; de trackpad zelf (`MI_01`) werkt gewoon.

### Wat we onderweg ontdekten

- **Na uitzetten blijft de trackpad lang "aanwezig".** Windows laat de Bluetooth-apparaten van een gekoppelde trackpad altijd staan, en haalt het HID-apparaat pas weg als de verbinding officieel verbroken is: gemeten **51 seconden** na het uitzetten. De Bluetooth-verbinding zelf meldt het binnen enkele seconden. De app kijkt daarom naar allebei.
- **USB-instellingen leeg na de eerste keer via USB.** Toen de trackpad voor het eerst via USB werd aangesloten, waren de driver-instellingen voor USB leeg: via USB werkte de trackpad dus met de standaardwaarden (stil klikken uit). De app ziet dat en vraagt om *Toepassen*, dat de instellingen naar beide drivers schrijft.
- **Batterij via USB alleen met drivertoegang.** De USB-driver geeft het batterijniveau via een named pipe die standaard alleen beheerders mogen openen. Met *Drivertoegang zonder beheerdersrechten* (Algemeen) aan mag de app het wel; de driver leest die instelling pas na opnieuw insteken. Zonder die instelling toont de app nu *Driver actief* met uitleg, in plaats van ten onrechte *Driver niet actief*.
- **Batterij via Bluetooth zonder beheerdersrechten.** De Bluetooth-driver geeft het batterijniveau alleen aan beheerders. De app gebruikt dan het niveau dat Windows zelf bijhoudt (dat bleek te werken). Volgorde: Bluetooth-driver, USB-driver, Windows.

## Installeren

Download `MagicTrackpad2-Setup-<versie>-x64.exe` bij de releases en start hem. De installer:

- installeert de driver (v2.3, door Microsoft ondertekend) en het configuratiescherm in één keer;
- zet een snelkoppeling in Start en optioneel op het bureaublad, en start de app desgewenst met Windows;
- staat in *Apps > Geïnstalleerde apps* om te verwijderen; daarbij vraagt hij of de driver ook weg moet.

Vereist Windows 11 x64; de Windows-touchpadinstellingen in de app vereisen 24H2 of nieuwer. De installer is (nog) niet ondertekend: SmartScreen toont *Onbekende uitgever*, kies *Meer info > Toch uitvoeren*. Controleer eventueel de SHA-256 uit het `.sha256`-bestand bij de release.

Verwijder eerst andere trackpad-drivers of -tools (imbushuo, de Apple-driver uit 2021, Magic Utilities, Trackpad++).

**Stil installeren**, bijvoorbeeld als Win32-app in Intune:

```powershell
MagicTrackpad2-Setup-1.0.0-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS="autostart"
```

| | |
|---|---|
| Verwijderen | `"C:\Program Files\Magic Trackpad 2 Control Panel\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES` (laat de driver staan) |
| Detection rule | Bestand `C:\Program Files\Magic Trackpad 2 Control Panel\AmtPtpControlPanel.WinUI3.exe`, versie 1.0.0.0 of hoger |

*Starten met Windows* is een instelling per gebruiker. Bij installatie als SYSTEM komt die niet bij de gebruiker terecht; die zet hem dan in de app aan.

## Zelf bouwen

**Driver:** zie [`install/README.md`](install/README.md). Kort gezegd: zip uitpakken en als beheerder:

```powershell
pnputil /add-driver AmtPtpDevice.inf /install
```

**Installer bouwen** (vereist de .NET 10 SDK en Inno Setup 6: `winget install JRSoftware.InnoSetup`):

```powershell
.\installer\build-installer.ps1 -Version 1.0.0
```

Resultaat: `installer\output\MagicTrackpad2-Setup-1.0.0-x64.exe` plus een `.sha256`. Het script controleert de hash van de driver-zip, publiceert de app met het versienummer erin en draait Inno Setup. De afbeelding in de wizard komt uit `installer/make-wizard-image.py` (Pillow).

**Alleen het configuratiescherm bouwen** (vereist de .NET 10 SDK):

```powershell
cd AmtPtpControlPanel.WinUI3
dotnet publish -p:PublishProfile=win-x64-folder
```

Resultaat: `AmtPtpControlPanel.WinUI3\bin\publish\win-x64-folder\AmtPtpControlPanel.WinUI3.exe`. Die map is zelfstandig (Windows App SDK en .NET zitten erin) en kan zo worden gekopieerd.

### Opstartopties

| Optie | Doel |
|---|---|
| `--tray` | Verborgen starten in het systeemvak (gebruikt door *Starten met Windows*) |
| `--preview-connect-popup` | De verbonden-kaart tonen zonder trackpad |
| `--preview-found-popup` | De gevonden-kaart tonen; *Koppelen* slaagt na 2 seconden |
| `--scan-log` | Zoeken, Bluetooth-verbinding en statuscontroles loggen naar `%TEMP%\amtptp-scan.txt` |

### Waar staat wat

| Bestand | Inhoud |
|---|---|
| `MainWindow.xaml(.cs)` | Alle pagina's en de logica erachter |
| `WindowsTouchpad.cs` | Lezen en schrijven van de Windows-touchpadinstellingen |
| `GesturePreview.cs` | De geanimeerde trackpad met vingers |
| `SettingsCard.cs` | Instellingenkaart in Windows 11-stijl, met schildje voor driver-instellingen |
| `ConnectPopup.cs` | De gevonden- en verbonden-kaart |
| `TrackpadFinder.cs` | Zoeken naar en koppelen van een nieuwe trackpad |
| `TrackpadLink.cs` | De Bluetooth-verbinding volgen voor een snelle status |
| `DeviceStatus.cs` | Verbinding, driver en batterij bepalen |
| `TrayIcon.cs` | Systeemvak-icoon, menu en meldingen (eigen P/Invoke, geen extra pakketten) |
| `AppLifetime.cs` | Eén exemplaar, starten met Windows |
| `Resources/make-icon.py` | Tekent het trackpad-icoon en de afbeelding voor de kaarten |

App-voorkeuren staan in `HKCU\Software\AmtPtpControlPanel`. Driver-instellingen staan onder de `Parameters`-sleutels van `AmtPtpHidFilter` (Bluetooth) en `AmtPtpDeviceUsbUm` (USB) in `HKLM`.

## Licentie en credits

GPLv2, zie [`LICENSE`](LICENSE). De driver en het oorspronkelijke configuratiescherm zijn van [Vito Plantamura](https://github.com/vitoplantamura/MagicTrackpad2ForWindows), gebaseerd op het werk van [imbushuo](https://github.com/imbushuo/mac-precision-touchpad) en anderen. Het originele README met alle credits staat in [`README.upstream.md`](README.upstream.md).

Apple en Magic Trackpad zijn merken van Apple Inc. Dit is een onafhankelijk project en wordt niet door Apple gemaakt, ondersteund of goedgekeurd.
