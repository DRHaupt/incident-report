<p align="center"><img src="assets/logo-512.png" width="112" alt="Incident Report Manager logo">&nbsp;&nbsp;&nbsp;&nbsp;<img src="assets/fieldtoolkit/toolkit-512.png" width="112" alt="Field Toolkit logo">&nbsp;&nbsp;&nbsp;&nbsp;<img src="assets/fieldmap/fieldmap-512.png" width="112" alt="Field Map logo"></p>

# Incident Report Manager, Field Toolkit & Field Map

This repository holds three native Windows desktop applications (C# / WinForms, .NET 8), which work fully
offline and store their data locally, and a web version for phones and tablets:

* **[Incident Report Manager](#incident-report-manager)** records, tracks and prints incident reports.
* **[Field Toolkit](#field-toolkit)** is a multi-window toolkit for rugged in-vehicle laptops: first aid
  guide, CPR helper, hazmat lookup, GPS location, timers, checklists, kit expiry tracker, and a radio &
  comms reference.
* **[Field Map](#field-map)** is an offline, CAD-style map for emergency response in British Columbia and
  Alberta: search, "What's here?", nearest facilities by drive time, turn-by-turn directions, incident
  drawing tools and offline-safe map updates.
* **[Field Toolkit on the web](#field-toolkit-on-the-web-phones-and-tablets)** puts the toolkit and the map on
  phones and tablets: a home screen of tools (Map, Hazmat, First aid, CPR, Incident report, Timers, Checklists, Kit
  tracker, Radio & comms, Location, Team), hosted on your own Ubuntu server with the same map data as Field Map (a
  separate Linux download on each release). The same screens are also packaged as an
  **[installed app for iOS and Android](docs/FIELDMAP-MOBILE.md)** (`mobile/`).

The apps share branding, the switchable **Touch Mode** (Ctrl+T), the high-contrast **Daylight** theme
(Ctrl+D) and the **Night** theme (Ctrl+N) through `src/Shared`, and coordinate/GPS code through
`src/Shared.Core` and `src/Shared.Location`. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the design.

## Installing (all three apps)

The **Field Suite installer** (`FieldSuite-x.y.z-x64.msi`, built by the CI workflow and published on the repository's
**Releases** page) installs Incident Report Manager, Field Toolkit and Field Map for all users of the
PC, with Start menu and desktop shortcuts, the quick-reference cards and the licence notices. The programs are
self-contained: no .NET or other download is needed, and they work offline. Pick the apps on the feature page;
*MapBuilder* (for preparing map data on a connected PC) is optional and off by default. A newer MSI upgrades in place;
uninstalling (Settings → Apps) removes the programs but keeps each user's reports, drawings, settings and map data.

For fleet deployment (Intune, Group Policy, SCCM) the MSI installs silently:

```
msiexec /i FieldSuite-0.1.42-x64.msi /qn                                   (everything)
msiexec /i FieldSuite-0.1.42-x64.msi /qn REMOVE=IrmDesktop,ToolkitDesktop,MapDesktop   (no desktop shortcuts)
msiexec /i FieldSuite-0.1.42-x64.msi /qn ADDLOCAL=FieldMap,MapDesktop,Documents        (Field Map only)
msiexec /x FieldSuite-0.1.42-x64.msi /qn                                   (uninstall)
```

To build it yourself on Windows: `powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1 -Version 0.1.0`.
The installer is made with the WiX Toolset v5 (see `docs/LEGAL-NOTES.md` on why v5). It is **not code-signed** yet, so
Windows SmartScreen warns on first run; sign the MSI and the three .exe files with your organisation's certificate
before rolling out. Quick-reference cards for crews: [docs/quick-reference](docs/quick-reference/FieldSuite-Quick-Reference.pdf).

### Updates (no reinstalling)

Install the MSI once; after that the apps update themselves. Every green build of the main branch is published as
a GitHub release (`v0.1.N`, the MSI plus `fieldsuite-update.json`). Shortly after an app starts (at most once a day) it
checks quietly and shows an amber **"Field Suite 0.1.N is ready to install"** banner; tap it, or open *Settings →
Check for Field Suite updates* (Incident Report Manager: *Help → Check for updates*). The app downloads the
installer, checks its SHA-256 (and signature), asks the other Field Suite apps to close, then Windows asks for
administrator permission, upgrades in place and reopens the app. Reports, maps, drawings and settings are kept.

Where it looks (*Where to look* in the same window; shared by all three apps):

* **USB stick / SD card** – a `FieldSuite-Updates` folder holding the two files from a release. No internet needed.
* **Folder or network share** – same two files.
* **Web address** – any `https://…/fieldsuite-update.json`, with the MSI next to it.
* **GitHub** – the latest release of `DRHaupt/incident-report`. While the repository is **private**, each laptop
  needs a GitHub *fine-grained access token* with read-only *Contents* access to this repository (*Access token…*;
  stored encrypted for the Windows user). Without one, use a USB stick or share.

IT can preset the sources for every user in `%ProgramData%\Field Suite\update-settings.json` (same format as the
per-user `%LOCALAPPDATA%\FieldSuite\update-settings.json`) and update without anyone at the laptop:
`FieldToolkit.exe --update-from "\\server\share\FieldSuite" --unattended` (any of the three programs; log in
`%LOCALAPPDATA%\FieldSuite\updates`). Users who aren't local administrators can't approve the Windows prompt; push the
MSI with Intune/Group Policy for them instead.

**Signed updates.** Run `installer\new-update-key.ps1` once and save the key it copies as the repository's Actions
secret `UPDATE_SIGNING_KEY`. From then on every release is signed and installed copies accept **only** updates signed
with that key (a USB stick with a tampered installer is refused). Until the secret exists, releases are unsigned: the
apps still verify the checksum but warn that the update isn't signed. CI tests every build by installing an older
copy and updating it from inside the installed Field Toolkit.

### Touch

Drag any list or page with a finger (or pen) – also when the drag starts on a button; flick to glide; tap still
presses, and press-and-hold hands the touch to the control (e.g. to select text). The map keeps its own pan, pinch and
rotate gestures.

---

# Field Toolkit

<p><img src="src/FieldToolkit/Resources/firstaid-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/cpr-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/hazmat-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/location-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/timers-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/checklists-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/kit-128.png" width="48" alt=""> <img src="src/FieldToolkit/Resources/radio-128.png" width="48" alt=""></p>

The Field Toolkit is built for touchscreen Toughbook-class laptops. It is designed for gloves, direct
sunlight and no network connection, for use at events and in general emergency response work.

## Windows and layout

* **Launcher** with large tiles for each tool (eight tools), the list of active timers, the open windows (tap to jump to
  one), and the Touch Mode, Daylight and Settings buttons.
* Every tool opens in its **own top-level window**, with its own taskbar entry, resizable and movable.
  You can open several windows of the same tool: **+ Window** in a First Aid or Hazmat window opens
  another one.
* **Arrange** bar on the launcher: *Side by side*, *Stacked*, *Grid* (2×2, or more for more windows),
  *Cascade*, *Minimize all*, *Close all*. Side-by-side and stacked switch to a grid when windows would get
  too small for a 10–14" screen.
* **Pin on top** button in every window header.
* **Session restore**: open windows, their positions, pin state and contents (e.g. the topic and step you
  were on) are saved on exit. On the next start you can restore them. Under Settings choose *Ask*,
  *Always* or *Never*.
* **Timers keep running** when their window is closed or minimized, and even while the app is not running,
  because they store absolute start times. Running timers appear on the launcher and in a strip at the
  bottom of every tool window. An alert flashes the taskbar, plays a sound (optional) and turns the timer
  red until someone taps it.
* **Touch Mode** and **Daylight** apply live to every open window. Daylight uses pure black and white,
  strong signal colours, heavy borders and semibold text.
* The app is single instance: launching it again brings the running launcher to the front.

## Tools

### First Aid & Emergency Guide

* 41 topics:
  * **Start here:** scene safety & primary survey (DRABC / ABCDE, always first), mass-casualty triage
    (START), and secondary survey & handover (SAMPLE, MIST).
  * **Life-threatening:** CPR for adults, children and infants; choking (adult/child and infant); severe
    bleeding & tourniquet; shock; and the unconscious casualty / recovery position.
  * **Injuries:** burns; fractures & sprains; head injury; suspected spinal injury; chest wounds; abdominal
    wounds; impaled objects; amputation; eye injuries and chemicals in the eye; nosebleeds; knocked-out
    teeth; and minor cuts, grazes & splinters.
  * **Medical:** seizures; stroke (FAST); heart attack; anaphylaxis; asthma; diabetic emergency; fainting;
    poisoning; opioid overdose & naloxone (including BC's SAVE ME steps); mental health crisis, panic &
    suicidal thoughts; and emergency childbirth.
  * **Environmental:** heat exhaustion/stroke; hypothermia; frostbite; drowning; electric shock; smoke &
    carbon monoxide; and bites & stings.
* Numbers shown in the text come from `_guide.json`: **911**, the BC (1-800-567-8911) and Alberta PADIS
  (1-800-332-1414) poison centres, and the **988** Suicide Crisis Helpline. Change them there for other
  regions.
* Each topic has a red **"call emergency services"** banner (tap it to see when to call), **one step per
  screen with large Back/Next buttons**, an **All steps** view, **Warnings · Do NOT**, and **Related ·
  Sources** (related topics can open in a new window).
* **Plain-word symptom search**, for example "not breathing", "bleeding a lot", "fitting", "can't
  breathe", "face drooping" or "low sugar". You can edit the synonym list.
* **Step actions**: *Start tourniquet timer*, *Record symptom onset time* (stroke; can be back-dated),
  *Start seizure timer* (alerts at 5 min), burn cooling and cold-pack countdowns, *Open CPR helper*.
  Timers you start here go into the shared timer system.
* A disclaimer and the content review status ("reviewed by / on") are shown on the home page. Tap them to
  see the review status of every topic and any content problems.

### CPR Helper

On-screen metronome (100–120/min), an optional click sound, a compression counter, 30:2 / 15:2 / hands-only
modes with **GIVE 2 BREATHS** prompts, and a 2-minute "swap compressors / follow AED prompts" reminder.
There are Adult, Child and Infant presets. Starting the helper records **"CPR started"** in the shared
timers. Press Space to start or stop.

### Hazmat Lookup (ERG)

The data is the **official 2024 Emergency Response Guidebook (ERG2024)**, imported from the PHMSA PDF
(`ERG2024-Eng-Web-a.pdf`). It has 2,771 ID/name entries, all 62 guides (111–174; 121 and 167 are printed
"Intentionally left blank"), 537 Table 1 rows, 108 water-reactive materials from Table 2, the General First Aid
section and the placard table. Text is kept exactly as printed. The import was checked against a second,
independent PDF reader and by hand against the printed pages; see
[docs/erg/ERG2024-verification.md](docs/erg/ERG2024-verification.md).

* Search by 4-digit UN/NA number (there is an on-screen **keypad** for gloves; "UN1203", "NA 1993" and
  partial numbers also work), by material name, or by guide ("guide 128"). The four explosives entries the
  guidebook lists without an ID number ("— —") can be found by name.
* Each material page shows the ID, guide and flags (P = may polymerize; water-reactive with the toxic gases
  it produces), then the **full guide page**: potential hazards, public safety (protective clothing,
  evacuation) and emergency response (fire, spill or leak, first aid). The guidebook's **General First Aid**
  section is shown under each guide's FIRST AID, and the **Canadian ERAP notice** is shown on the guides that
  carry it.
* Materials in **Table 1 – Initial Isolation and Protective Action Distances** are highlighted in green.
  Their page shows small and large spill distances, with isolation distance and day and night protective
  action distances, for every row (synonyms, "when spilled on land / in water", inhalation hazard zones
  A–D). Rows for the six gases in Table 3 say "Refer to Table 3"; use the printed guidebook for those large
  spills.
* **Placard picker**: tap a placard to see its **initial response guide** from the guidebook's placard table
  (pages 8–9), including DANGEROUS, oxygen, HOT, infectious substances and lithium batteries, and the
  materials that use that guide.
* To update to a future edition, re-run [`tools/ErgImport`](tools/ErgImport/README.md) on the new PDF, then
  run its verify and cross-check steps.

### Location

* Shows the current position as **latitude/longitude**, **degrees-minutes-seconds**, **degrees and decimal
  minutes**, **MGRS grid reference** and **UTM** (WGS84). Tap any line to copy it.
* **Read out on the radio**: the grid reference (or lat/long) spelled out in radio figures and the
  phonetic alphabet, e.g. "TREE ZE-RO UNIFORM / X-RAY CHARLIE / NIN-ER NIN-ER TREE WUN NIN-ER / …".
* **Copy for dispatch** puts a plain-ASCII block on the clipboard: time, lat/long, DMS, MGRS, source and
  accuracy.
* **Saved points** such as the incident site or the ambulance meeting point. Save the current position or
  type coordinates in any of the formats above. Each point shows its **live distance and bearing** (degrees
  true and compass point) with an arrow.
* **Position sources** (choose under *Position source…*):
  * the **Windows location service**, which uses the built-in GNSS on most Toughbooks;
  * a GPS receiver on a **COM port** sending NMEA (common on Panasonic and Getac models; usually 4800 or
    9600 baud);
  * a **manually entered** position, clearly labelled as not from GPS.

  The status bar shows the source, accuracy, satellites, time of fix and a warning when the fix is old.
* Windows has to allow location access: *Settings → Privacy & security → Location*, turn on *Location
  services* and *Let desktop apps access your location*. The app explains this if access is off.

### Timers

* **Named stopwatches**: tap *Tourniquet*, *CPR*, *Road closure* or *Crew on duty* to start one. Each preset
  has its own reminder interval, and you can edit the list. *Named stopwatch…* lets you type any name, so
  you can run several at once, e.g. "Tourniquet – casualty 2".
* Countdowns: presets from 1 to 30 min, or a custom length.
* You can pause, restart, rename, delete and acknowledge timers. All timers from all tools are listed
  here.

### Checklists

* Write your own checklists: one item per line, with `#` for section headings and an optional question at
  the start, such as "Vehicle / call sign". The toolkit starts with editable examples: **vehicle pre-trip
  check**, **medical kit check** and **shift handover**.
* Each run records **OK / Fault / N/A** for every item, with the time. A fault asks for a note. Runs in
  progress survive closing the window or the app.
* **Copy report** gives a text summary listing faults and unchecked items. Completed checks stay in a
  history until you delete them.

### Kit Tracker

* Record each item with its **expiry or service date**: medical kits, medication, AED pads and
  batteries, oxygen, extinguishers, PPE. Each item also has where it's kept, a serial or lot number, and
  its own warning period (30 days by default).
* Items are red when expired and amber when due soon. The **launcher shows a warning** ("KIT: 2 expired,
  1 due soon"), and it updates at midnight.
* The buttons on each item:
  * *Checked today* records today's check.
  * *Replaced…* asks for the new expiry date.
  * *Copy list* gives a status report.
* There are quick buttons for +6 months, +1, +2 and +5 years.

### Radio & Comms

* **Phonetic**: the ICAO/NATO alphabet and radio figures, with pronunciation. A live speller turns
  "XK21 ABC" into "X-ray Kilo Two One / Alfa Bravo Charlie".
* **Phrases**: standard voice-procedure words grouped by use (procedure, accuracy, signal reports,
  emergency), the **METHANE** major-incident report format, and radio practice tips. All of it comes from
  the editable file `Content\radio\reference.json`.
* **Channels** and **Call signs**: your own channel plan (channel, name, RX/TX frequency, CTCSS/DCS, use,
  notes) and call-sign list. Edit them in place; changes save as you go. You can also copy them or
  import/export CSV.
* **Log**: a quick **time-stamped notepad / radio log**. Pick From and To from your call signs, type, and
  press Enter. *+ My location* adds your current grid reference. Copy or save the log as text.
  *Start new log* archives the current log to the data folder.

## Content: editing and review

Content lives in editable data files next to the executable, not in the code:

| File | Contents |
|---|---|
| `Content\firstaid\_guide.json` | Disclaimer, review record (`reviewedBy`, `reviewedOn`), emergency and poison-centre numbers shown in the text, search synonyms |
| `Content\firstaid\<topic>.json` | One topic: when to call, steps (with optional timer/CPR/topic actions), warning signs, do-NOT items, related topics, **sources**, review record |
| `Content\firstaid\_cpr.json` | CPR helper rate range, ratios, depths and hand positions per age group, with sources |
| `Content\erg\erg.json` | Hazmat dataset produced by `tools/ErgImport` |
| `Content\checklists\templates.json` | Example checklists copied to your data folder on first run (then edited in the app) |
| `Content\radio\reference.json` | Radio phrases, report formats (METHANE) and practice tips |

A medical reviewer can change these files in any text editor; no recompiling is needed. The app checks
the files on start (missing sources, broken links between topics, invalid timers…) and lists any problems
under *About this content*. To keep reviewed content safe across program updates, copy the `Content`
folder somewhere else and select it under **Settings → Content folder**.

> **Clinical content status.** The first-aid and CPR content was drafted from published guidelines (2025
> AHA CPR & ECC Guidelines, 2024 AHA / American Red Cross First Aid Guidelines, ERC Guidelines 2025, ILCOR
> CoSTR, and the American Red Cross First Aid/CPR/AED manual for electric shock and childbirth). Every
> topic records its sources, and where the bodies differ (for example burn cooling time, initial rescue
> breaths for children, aspirin dose) the text says so. **It has not been reviewed by a clinician.** Every
> topic is marked *Draft – awaiting clinical review* until a qualified reviewer fills in `reviewedBy` /
> `reviewedOn`.

## Data location

| Item | Path |
|---|---|
| Settings, running timers, last session | `%LOCALAPPDATA%\FieldToolkit\` (`settings.json`, `timers.json`, `session.json`) |
| Saved points, checklists and check records, kit, channel plan, call signs, radio log | `%LOCALAPPDATA%\FieldToolkit\` (`points.json`, `checklist-templates.json`, `checklist-runs.json`, `kit.json`, `radio-channels.json`, `radio-callsigns.json`, `radio-log.json`; archived logs in `radio-logs\`) |
| Content | `Content\` next to `FieldToolkit.exe`, or the folder chosen under Settings |

## Adding a tool

Every tool above is built on the same framework, and new ones slot in the same way:

1. Create `src/FieldToolkit/Tools/<Name>/<Name>Window.cs` deriving from `ToolWindow`. Put the UI in
   `Body`, and override `SaveState()` and read the state in the constructor so session restore works.
2. Add logo artwork `assets/fieldtoolkit/<name>.svg` and run `python tools/render-logos.py`.
3. Add one `ToolDescriptor` to `Framework/ToolRegistry.cs`.

The launcher tile, multiple windows, arrange, pin, session restore, the timer strip and Touch/Daylight
styling all work without further code. Timers go through `AppServices.Timers`. Put UI-free logic in
`FieldToolkit.Core` so it can be unit tested.

## Keyboard

| Key | Action |
|---|---|
| Ctrl+T / Ctrl+D / Ctrl+N | Touch Mode / Daylight theme / Night theme (any window) |
| Ctrl+L | Bring the launcher forward |
| ← / → (PgUp / PgDn) | Previous / next first-aid step |
| Esc | Back to the topic list / search |
| Space | Start/stop the CPR metronome |

---

# Field Map

<p><img src="src/FieldMap/Resources/map-128.png" width="48" alt=""> <img src="src/FieldMap/Resources/incident-128.png" width="48" alt=""> <img src="src/FieldMap/Resources/drawings-128.png" width="48" alt=""> <img src="src/FieldMap/Resources/data-128.png" width="48" alt=""> <img src="src/FieldMap/Resources/about-128.png" width="48" alt=""></p>

An offline map for in-vehicle Toughbooks in **British Columbia and Alberta**: glove-friendly, readable in
sunlight (Daylight) and at night (Night), and fully usable with no network once map data is installed.

> **Field Map supports, and does not replace, official CAD/dispatch. Map data may be incomplete or out of date.**

Until real data is installed the app runs on a fictitious **Sample County** (red *SAMPLE DATA* banner on
every screen). Design: [docs/FIELDMAP-ARCHITECTURE.md](docs/FIELDMAP-ARCHITECTURE.md). Sources, licences and
how to install real data: [docs/FIELDMAP-DATA-SOURCES.md](docs/FIELDMAP-DATA-SOURCES.md).

## Map

* Vector map drawn with SkiaSharp from MBTiles built from OpenStreetMap: labelled roads, highway shields,
  place names, water, parks, glaciers, rail, boundaries. **Standard** is a dark high-contrast CAD style;
  **Daylight** and **Night** restyle the map and every window live.
* Pinch to zoom, two-finger rotate, drag (with inertia), two-finger tap to zoom out, press-and-hold for the
  context menu. Big **+ / − / Me / N↑-H↑** buttons, scale bar, north arrow (tap = north up).
* GPS (Windows location, serial NMEA or manual, shared with Field Toolkit): position with accuracy circle and
  heading, **follow** mode with **heading-up** or north-up, 24-hour **breadcrumb trail** (export as GPX).
* Status bar: GPS state, coordinates in decimal, DMS, MGRS and UTM (tap to copy), data date, theme.
* Several map windows at once (e.g. one following the GPS, one on the incident), with arrange, pin on top
  and session restore.

## Imagery (satellite / aerial)

The **Map / Sat / Hyb** button on every map (and *Layers → Base map*) switches between the map, **imagery**, and
imagery with roads and labels (**hybrid**). Facilities, drawings, routes, APRS units and the GPS stay on top; Night
dims the photo.

**Online imagery works out of the box when there's a connection**: *Layers → Base map* lists **Esri World Imagery**
(detailed, worldwide) and **Sentinel-2 cloudless** (EOX, 10 m). The first time you choose one, its terms are shown
and must be accepted. Online imagery is only viewed, never saved: Esri's terms ask for an ArcGIS account and don't
cover commercial use without a licence, and EOX's free service is for non-commercial use. If those terms don't fit
your organisation, set the source's `"enabled"` to `false` in `Content\imagery-sources.json`. Without signal, the
map shows wherever imagery hasn't loaded.

For imagery that works **offline**:

* **Imagery packages** (MBTiles of JPEG/PNG tiles): *Data & updates → Install imagery package*. Make them from a
  source you're licensed for with `MapBuilder imagery …` on a connected PC, or export them from your organisation's
  GIS. (The satellite layers in OpenStreetMap editors are licensed only for tracing map data into OpenStreetMap.)
* An online source whose terms allow caching (e.g. Esri World Imagery for Export with your ArcGIS token, or the BC
  Government imagery WMS once GeoBC confirms its terms), turned on in `Content\imagery-sources.json`: tiles are
  cached as you view them, and *Save imagery of this area for offline use* stores the area on screen before you
  lose signal.

```
MapBuilder imagery --source esri-world-imagery-export --key <ArcGIS token> --accept-terms ^
  --bbox -120.40,50.64,-120.25,50.72 --zoom 12-18 --out Kamloops-imagery.mbtiles --name "Kamloops 2026"
```

## Event layers (map files from events and agencies)

Import the files event organisers and agencies hand out: **KML**, **KMZ** (Google Earth, including site-plan
images placed on the map), **GPX** (courses, waypoints, tracks), **GeoJSON** and **CSV** with latitude/longitude
columns. Drag files onto the map, or *More → Import map file* / *Layers → Event layers*. Each file becomes a layer
you can show, hide, zoom to, fade (site-plan image 100/80/50/30 %) or remove; folders, names, descriptions,
extra fields and the file's colours are kept. Tap a point, line or area for its details, **Directions here**,
**Copy for dispatch**, *What's here?*, *Send to Field Toolkit* or **Add to incident drawings**. Files are copied
into `%LOCALAPPDATA%\FieldMap\overlays\`, so the USB stick can go back. Things that can't work offline (network
links, pictures on the internet) are listed after the import. AED lists in KML/KMZ/GPX can also be imported as AEDs
(*Data & updates → Import AED file*).

## Layers

Big toggles, each showing its data source and date: AEDs (with source, last-verified date and an
out-of-date warning), hospitals (emergency departments marked), schools, fire/police/ambulance stations,
helipads and airports, pharmacies, fuel, hydrants and water sources, shelters and reception centres, rest
areas/washrooms/pull-outs, bridges (clearance/weight) / rail crossings / tunnels, gates and seasonal or
forest-service roads, avalanche/rockfall areas, highway km markers and exits. Optional live layers (only when
connected; cached, labelled "LIVE DATA – fetched hh:mm"): DriveBC and Alberta 511 events, BC Wildfire
perimeters, BC evacuation orders/alerts, ECCC weather alerts.

**Alerts** (toolbar): the live hazards and APRS bulletins around you in one list, most serious then nearest, the
same as the Alerts page on phones. APRS emergency beacons at the top; pick the distance (25–250 km or all) and a
category; open one for its details, *Show on the map*, directions or a copy for dispatch. The button turns red with
a count while evacuation orders/alerts or red/orange weather warnings are within your distance, and new ones show in
the status bar (and are spoken when spoken directions are on).

## Radio: repeaters, predicted coverage and cell coverage

* **Repeaters** on the map (Layers → Radio and cell coverage, or *Repeaters…*), coloured by kind: our own, event
  (add one at any point from *What's here?*), amateur (import your club's CSV), **RepeaterBook** (import the JSON
  export from your own RepeaterBook account – their terms allow personal, non-commercial use and no
  redistribution, so check before sharing it) and **licensed land-mobile stations from ISED** (import the
  land-mobile CSV from ISED's Spectrum Management System downloads; stations with separate transmit and receive
  frequencies inside the map area are kept). Tap one: frequency, offset, tone, mode, owner, site elevation, copy
  for the radio log, directions to the site.
* **Loading BC and Alberta from RepeaterBook**: sign in at repeaterbook.com with your own account, list Canada →
  British Columbia (then Alberta), and export the selection twice: **CSV** and **KML (Google Earth)**. Choose the CSV
  and KML together in Field Map (*Repeaters… → RepeaterBook file…*) or Field Toolkit (*Radio → Repeaters → Import
  file…*): the KML gives each repeater's exact site, the CSV its tones, modes and links. Both apps share one list
  (`%LOCALAPPDATA%\FieldMap\repeaters.json`) and pick up changes straight away; a newer export of the same province
  replaces the older one. Repeaters RepeaterBook lists as off the air are kept and marked. JSON and CHIRP exports
  also import (CHIRP has no coordinates, so Field Map places those at town centres).
* **Dial-in card**: tap a repeater (Field Map) or pick one in *Radio → Repeaters* (Toolkit) for large-type output
  frequency, transmit frequency and shift, and tone, to key into the radio by hand. The Yaesu FTM-400XDR has no
  computer frequency control, so the apps don't try to tune it.
* **Estimated range rings** (Layers → *Estimated repeater range*): a quick circle per repeater for a vehicle radio,
  from the radio horizon using the site's height above the surrounding terrain (15 m antenna assumed), 3–120 km.
  Tap a repeater for the full terrain coverage below.
* **Predicted coverage** (tap a repeater → *Handheld* or *Vehicle radio*): green likely, amber marginal, red
  unlikely, over 25, 50 or 80 km. Worked out on the laptop from the elevation model: free-space or
  ground-reflection loss, diffraction over the main ridge in the path (4/3-earth curvature), against the radio's
  sensitivity with a 10 dB fade margin. Uses the repeater's antenna height and ERP (15 m / 50 W assumed when not
  recorded). An estimate to plan with – trees, buildings and several ridges in a row make real coverage smaller.
* **Elevation**: *Update map data* now also fetches NRCan's Canadian Digital Elevation Model for the region
  (64 m cells; about 620 MB for BC, 310 MB for Alberta, 680 MB combined; Open Government Licence – Canada). It
  travels in USB packages and gives the ground height in *What's here?*.
* **Cell coverage (LTE / 5G)**: import the national mobile coverage map (KML/KMZ, all carriers combined) from the
  CRTC or the Atlas of Canada under *Data & updates → Cell coverage*; only the part over the installed map is
  kept. It shows what carriers report, not measured service.

## Search and "What's here?"

* Addresses (with interpolation), places, intersections ("Main St & 5th Ave", "main and 5th"), facility names
  and categories ("AED", "fire hall"), highway + km ("Hwy 97 km 120"), and coordinates in decimal, DMS, DDM,
  MGRS or UTM. Typos and abbreviations are tolerated ("Kamloosp", "Ft St John", "Lougheed Hwy").
* **Businesses** from OpenStreetMap – shops, restaurants, cafés, hotels and motels, campgrounds, offices, arenas,
  parks… – by name ("Tim Hortons", misspellings tolerated) or by type ("restaurant", "hotels", "grocery": the nearest
  ones). Tap one for its type, address, phone, hours, directions and *Copy for dispatch*. (Run *Update map data* once
  after updating the app so the map data includes them.)
* **Event files**: the search bar also searches every imported KML/KMZ/GPX/GeoJSON/CSV – item names, folders,
  descriptions and attribute values ("medic 2", "gate C", "first aid") – and lists those matches first. **Event
  items** (toolbar, or Layers → Event layers → *All items* / *Items*) lists everything in the files by file and folder,
  with a filter box and a points-only switch; tap an item to go to it.
* Tap and hold → **What's here?**: nearest address/intersection/road, every coordinate format, radio read-out,
  and **Copy for dispatch** (the same block as Field Toolkit's Location tool).

## Nearest facilities and directions

* **Nearest-N** from your position or any point: AEDs, hospitals with ED, fire halls…, sorted by **drive time**
  (one search, not straight-line), with walking time for AEDs. Copy the list for dispatch. AEDs with opening hours
  (OpenStreetMap opening_hours, or an hours column in an AED list) say *open now* or *CLOSED NOW, may be locked*
  by the PC's clock, greyed when closed; hours it can't read are shown as written, never guessed.
* **Directions** offline: car, emergency vehicle, large truck/trailer (height/weight/length checked against
  tagged limits), walking. Alternatives, route warnings (seasonal/FSR roads, gates, gravel, ferries), step
  list, copy as text, GPX export. **Turn-by-turn** with a large next-turn banner, distance/ETA remaining,
  optional spoken prompts (Windows voices, offline) and automatic re-routing. Drawn road closures are avoided.

## Incident tools

Incident pin, staging area, rendezvous point, landing zone, cordon, perimeter, road closure, range rings,
distance/area measurement, hazmat isolation circle with downwind protective-action zone (sector or ERG square
from distance and wind direction), units and notes. Every drawing is time-stamped, stored locally, copyable for
dispatch and exportable/importable as KML, GeoJSON or GPX. Map snapshots export to PNG/PDF or print, with
scale, north arrow, date and source footer.

## APRS (amateur radio positions)

Field Map can show **APRS** stations (other responders' vehicles, search teams, weather stations, objects such as
staging areas) on every map, from the internet, from a radio, or both:

* **Internet (APRS-IS)**: connects to the volunteer APRS-IS network (`noam.aprs2.net:14580`) and asks only for
  stations within a chosen range of your position or the map. No licence or account is needed to receive.
* **Radio (TNC)**: any **KISS** TNC on a COM port (hardware TNC, radio with a built-in TNC in KISS mode,
  Bluetooth TNC paired as a COM port) or on TCP (e.g. Direwolf on port 8001). Works with no internet at all.
  Optional text to switch the TNC into KISS mode.
* Stations heard on both are merged. Each shows its symbol, call sign, direction of travel and recent **track**;
  stations fade after half the display time and disappear after it. Tap one for details (status, comment,
  speed, altitude, weather, path, last heard, radio/internet), **Directions here**, **Copy for dispatch** and
  *Send to Field Toolkit*.
* **Emergencies** (Mic-E "Emergency" or the emergency symbol) turn the APRS status red, are listed first and are
  spoken once.
* **Messages**: send and receive APRS text messages (up to 67 characters) with your call sign. Sent messages are
  numbered and retried (30 s, 1, 2, 4, 8 min) until the other station acknowledges them; each shows *Sending (try
  n)*, *✓ Received*, *Rejected* or *Not acknowledged* (tap to send again). Messages to you are acknowledged
  automatically (reply-acks understood), shown once even if heard several times, announced, and counted in the
  status bar (✉). Conversations by station, quick phrases for gloves (*Copy*, *On scene*, *En route*…), bulletins,
  and *Send message* from any station's details. Kept in `%LOCALAPPDATA%\FieldMap\aprs-messages.json`.
* **Beacon** (off by default): send your own position by radio and/or internet with a chosen symbol and comment,
  either by **SmartBeaconing** (default: every 20 min stopped, faster with speed down to every 3 min at 90 km/h,
  and straight after a turn, so tracks follow the road without crowding the channel; all values adjustable) or at
  a fixed interval. The beacon tells others you can receive messages.
* Sending anything (beacon, messages, acknowledgements) needs an **amateur radio licence** and your call sign;
  sending by internet also needs your APRS-IS passcode. APRS is public and unencrypted, and ISED's amateur rules
  limit use for business: check your organisation's policy before transmitting as part of your job.
* Open from the status bar (*APRS 12 · IS ✓ · TNC ✓*), *More → APRS stations / APRS settings*, the Layers panel
  or Settings. A packet log shows the raw packets for checking a TNC.

## Map data and updates

*Data & updates* shows each installed region (version, data date, sources per layer) and:

* **Install** British Columbia, Alberta, or the combined **BC + Alberta** package (routes across the border);
  sizes are shown first. Data lives in a folder you choose (second drive or SD card is fine).
* **Update map data**: resumable, checksum-verified downloads → rebuild tiles, routing and search → validate →
  atomic switch. A failed or interrupted update never touches the map in use; the previous version is kept
  for one-tap **Roll back**.
* **Vehicles without internet**: *Export USB package* on a connected PC, *Install from USB* on the vehicle.
* **AED registries**: import CSV, Excel, GeoJSON, KML/KMZ or GPX (merged by location, each row's source kept, re-applied after updates). Sites with only an address are placed with the offline address search and marked approximate; the rest are listed for checking.
* **Shared data server**: turn it on to download the AED lists, cell coverage, repeaters and event files your team uploads to the Field Map web server's Manage page, instead of importing them on every PC. Checked at start-up, every six hours and on demand; what the PC imported itself is left alone. See [docs/FIELDMAP-WEB.md](docs/FIELDMAP-WEB.md#shared-files-manage-page).

The same pipeline runs from the command line (`publish/MapBuilder`):

```
MapBuilder build --region bc --data E:\FieldMapData --pbf british-columbia-latest.osm.pbf --addresses ODA_BC_v1.zip
MapBuilder update --region ab --data E:\FieldMapData
MapBuilder export --region bc --data E:\FieldMapData --out F:\
MapBuilder install --package F:\FieldMap-bc-2026-10-02_1.fmupdate --data E:\FieldMapData
MapBuilder imagery --wms <url> --layers <name> --bbox <minLon,minLat,maxLon,maxLat> --zoom 12-17 --out area.mbtiles --accept-terms
MapBuilder coverage --data E:\FieldMapData --file coverage.geojson
MapBuilder aed --data E:\FieldMapData --file AED_Locations.xlsx --rebuild
```

MapBuilder also runs on Linux; the phone version's server uses it to keep its own data up to date
(see [docs/FIELDMAP-WEB.md](docs/FIELDMAP-WEB.md)).

## Field Toolkit hand-over

*Open in map* (Field Toolkit → Location, current position or a saved point) shows the point in Field Map;
*Send to Field Toolkit* (Field Map) adds a saved point to the toolkit. Both use small JSON files in
`%LOCALAPPDATA%\FieldSuite\exchange\` (described in the architecture notes).

## Data location

| Item | Path |
|---|---|
| Settings, drawings, breadcrumbs, last session | `%LOCALAPPDATA%\FieldMap\` (`settings.json`, `drawings.json`, `breadcrumbs.json`, `session.json`) |
| Map data (versions, downloads, imports, live cache) | the folder chosen under *Data & updates* (default `%LOCALAPPDATA%\FieldMap\MapData`) |
| Imagery packages, saved areas, online cache | `imagery\` in the map data folder |
| APRS messages | `%LOCALAPPDATA%\FieldMap\aprs-messages.json` |
| Region sources, live feeds, imagery sources (editable) | `Content\regions.json`, `Content\live-feeds.json`, `Content\imagery-sources.json` next to `FieldMap.exe` |

## Keyboard

| Key | Action |
|---|---|
| Ctrl+T / Ctrl+D / Ctrl+N | Touch Mode / Daylight / Night |
| Ctrl+F | Search |
| Ctrl+H | Home (launcher) |
| + / − / arrows | Zoom / pan the map; Ctrl+drag rotates, right-click = press-and-hold |
| Esc | Close the side panel |

# Field Toolkit on the web (phones and tablets)

The web version runs on your own Ubuntu server (ASP.NET Core, `src/FieldMap.Web`) and opens in Safari or Chrome on
any phone, tablet or PC. Add it to the Home Screen and it behaves like an app; the same screens are also packaged as
an installed iOS and Android app (`mobile/`, see [docs/FIELDMAP-MOBILE.md](docs/FIELDMAP-MOBILE.md)). Full details:
**[docs/FIELDMAP-WEB.md](docs/FIELDMAP-WEB.md)**.

## Home screen

Opening the site shows the **Field Toolkit home screen**: one tile per tool. Tap a tile to open that tool full
screen; the **grid button** (top left, on every tool and on the map) comes back here. Each tool has its own address
(`https://your-name/#hazmat`, `#report`, `#timers`…) for bookmarks and Home Screen shortcuts. To open straight on the
map instead, tap **Open on the map instead** at the bottom of the home screen (**Always open here** turns it back).

| Tile | What it does | Kept where |
|---|---|---|
| **Map** | Field Map: GPS position, search (addresses, intersections, highway km, coordinates, MGRS), nearest hospital / fire / AED by drive time, turn-by-turn directions, facility layers, event files, cell coverage, repeaters, live hazards (DriveBC / Alberta 511, wildfires, evacuations, weather alerts), APRS, satellite base map, offline areas | map data on the server; viewed tiles on the phone |
| **Alerts** | Everything happening around you in one list, most serious and nearest first: evacuation orders and alerts, Environment Canada weather warnings, wildfires, DriveBC / Alberta 511 road events, APRS bulletins and announcements from stations in the area, and emergencies (team SOS, APRS emergency beacons). Choose the distance (25–250 km or all) and filter by kind; tap an item to see it on the map. New evacuation orders, red and orange warnings and bulletins nearby buzz and show a notice while the site is open | on the server |
| **Hazmat** | ERG 2024: UN number, name, placard and guide lookup, all guides, isolation and protective-action zones drawn on the map | works offline once loaded |
| **First aid** | Step-by-step first aid guide by what's happening, with the same content as Field Toolkit (sources listed on every topic) | works offline once loaded |
| **CPR helper** | Metronome, compression counter and 30:2 prompts for adult, child and infant CPR | – |
| **Incident report** | The same 96 report forms as Incident Report Manager (general, injury, vehicle, near miss, security…). Pick a form, fill it in, sign with a finger, check the required fields and mark it submitted. Hand it in by **Share**, **Email**, or **Print / PDF**. Numbers are `PREFIX-YEAR-00001`, with the prefix set per phone under Settings | on the phone |
| **Timers** | Stopwatches (tourniquet, seizure) with "remind every N minutes", countdowns (1–30 min), quick timers you can edit, "started earlier…". Alerts sound and vibrate while the site is open. The first aid guide's timers appear here too | on the phone |
| **Checklists** | Vehicle pre-trip, medical kit check and shift handover (the Toolkit's templates), with a reference (call sign), checked-by name, progress, notes and a shareable result | on the phone |
| **Kit tracker** | Expiry and service dates for kits, medication, AED pads, oxygen and extinguishers, with status (expired / due soon / OK). Share the list or download a CSV. The home screen tile shows how many items need attention | on the phone |
| **Radio & comms** | Phonetic alphabet with a speller, prowords, METHANE report builder, good practice, and a timestamped radio log you can share | log on the phone |
| **Location** | Your position in decimal, DMS, deg-min, MGRS and UTM with accuracy and speed; copy any format, **Send my location**, save points, show on the map | points on the phone |
| **Team** | Team positions with trails and shared incident pins (only shown when the server has an access code) | on the server |

What a tool keeps "on the phone" stays in that browser (or installed app) until it is deleted there: it isn't sent to
the server. Share or print reports and checklists to hand them in. Checklist templates, the radio reference, the
report forms, the ERG and the first aid guide come from the server (the same content files as the Windows apps) and
are kept for use without signal.

## Server: install, start and stop

1. Download `FieldMapWeb-<version>-linux-x64.tar.gz` from the latest release, then:

   ```sh
   tar xzf FieldMapWeb-*-linux-x64.tar.gz && cd fieldmap-web
   sudo sh deploy/install.sh            # installs /opt/fieldmap-web, data in /var/lib/fieldmap, settings in /etc/fieldmap-web
   sudo -u fieldmap /opt/fieldmap-web/mapbuilder/MapBuilder update --region bc --data /var/lib/fieldmap
   ```

   Running `install.sh` again with a newer download updates it and keeps settings and data. Map data updates run
   weekly by themselves.
2. Put it on HTTPS (phones only give GPS to HTTPS sites): a **Cloudflare Tunnel** to `http://localhost:5080` (no
   ports to open), or Caddy with `deploy/Caddyfile`.
3. Open `https://your-name/` on a phone, allow location, then **Add to Home Screen** / **Install app**.

Day to day:

```sh
sudo systemctl start fieldmap-web        # start (also: stop, restart after changing settings)
sudo systemctl status fieldmap-web       # is it running?
journalctl -u fieldmap-web -f            # live log
curl -s http://127.0.0.1:5080/api/status # {"ok":true,"hasData":true,...}
sudo systemctl status cloudflared        # the tunnel (if you use one)
```

Settings are in `/etc/fieldmap-web/appsettings.json` (restart after changing them):

| Setting | What it does |
|---|---|
| `AccessCode` | Each phone enters it once. Set it whenever the server is on the internet. Also turns on Team. |
| `AdminCode` | Password for the **Manage** page. Empty: the page is off. |
| `DataDir` | Where the map data is (default `/var/lib/fieldmap`). |

The full list (APRS, live hazards, imagery, team options) is in [docs/FIELDMAP-WEB.md](docs/FIELDMAP-WEB.md#settings).

## Shared files (Manage page)

AED lists, cell coverage, repeaters and event files are uploaded once on the **Manage page**
(`https://your-name/manage.html`, or the **Manage shared files** button on the home screen) with the `AdminCode`
password. Phones see them on the map, and Field Map on Windows PCs downloads them when *Map data → Shared data
server* is turned on. See [docs/FIELDMAP-WEB.md](docs/FIELDMAP-WEB.md#shared-files-manage-page).

## Developing the web version

```sh
dotnet run --project tools/MapBuilder -- build-sample --data ./webdata     # small fictitious region
FIELDMAP_FieldMap__DataDir=./webdata ASPNETCORE_URLS=http://localhost:5077 dotnet run --project src/FieldMap.Web
dotnet test tests/FieldMap.Web.Tests
```

The front end is plain JavaScript modules in `src/FieldMap.Web/wwwroot/js` (no build step): `home.js` (home screen
and routing), `app.js` (map), `report.js`, `timers.js`, `toolkit.js` (checklists, kit, radio, location),
`hazmat.js`, `firstaid.js`, `team.js`. The report forms come from Incident Report Manager's `Templates` (compiled
into the server); checklists and the radio reference from `src/FieldToolkit/Content`. When adding a file to
`wwwroot`, add it to `sw.js` (offline copy) and bump its cache name.

---

# Incident Report Manager

A native Windows desktop application for recording, tracking and printing incident reports. Reports are
stored in a local SQLite database, so no server is needed.

## Features

- **96 report forms in 17 categories** (see the table below), including a full set of stage rally / motorsport event forms.
- **Standard sections on every form.** Each form has incident information, reporter details, a narrative, witnesses, follow-up and corrective action, and reviewer sign-off. Each form type adds its own sections on top of these.
- **Workflow.** A report moves through Draft → Submitted → Under Review → Closed. A report can't be submitted until its required fields (marked `*`) are filled in. Closed reports are read-only until someone reopens them.
- **Linked reports.** Follow-up forms (investigations, corrective actions, witness statements, medical intervention, stewards referrals and others) link back to the original report. Use **Create Follow-Up Report** on any report to start one with the incident details already copied in. Each report has a **Linked Reports** page showing its parent and follow-ups.
- **Attachments.** Photos, statements and other documents are stored inside the database with the report.
- **Audit history.** Every create, save, status change and attachment change is recorded with the user and a timestamp.
- **Report list.** Filter by status, incident date and category. Search covers every field. Click a column header to sort, and select a report to see it in the preview pane.
- **Daylight theme.** **View > Daylight** or **Ctrl+D** (or the toolbar button) switches to a high-contrast palette for direct sunlight, live in every window.
- **Touch Mode.** Use the **Touch Mode** button at the right of the toolbar, **View > Touch Mode** or **Ctrl+T** to switch to a touch-friendly layout. It uses larger text, taller list rows, bigger buttons and menus, wider input fields, and turns multi-select options into large toggle buttons. The switch applies immediately to every open window, and the app remembers your choice. You can also change it under **Tools > Options**.
- **Printing.** Reports print as paginated forms with header and footer. You can also print a blank form to fill in by hand.
- **Export.** Export a single report as HTML or CSV, and the report list as CSV.
- **Options.** Set the organization name (printed on reports), the default reporter, department and location, the report-number prefix, and the database location. Point the database at a network share to use it from several PCs.
- **Database backup.** Uses SQLite's online backup, so you can back up while the app is open.

## Form catalog

| Category | Forms |
|---|---|
| General | General Incident, Near Miss, Hazard / Unsafe Condition, Witness Statement, Complaint / Grievance, Lost & Found |
| Health & Safety | Employee Injury / Illness, Slip Trip & Fall, Equipment / Machinery, Hazardous Material Exposure, Fire, Ergonomic, Electrical Shock / Arc Flash, Lockout / Tagout Violation, Heat Stress, Serious Injury Regulatory Notification |
| Medical | Medical Emergency, First Aid Log, Bloodborne Pathogen / Needlestick, Communicable Disease Exposure, Animal Bite |
| Security | Security Incident, Theft / Loss, Vandalism, Trespass / Ban Notice, Use of Force, Missing Person, Threat / Bomb Threat, Lost Key / Access Card, Active Threat / Lockdown, Parking Lot / Garage, Emergency Drill Evaluation, Security Daily Activity Log |
| Vehicle & Fleet | Vehicle Accident, Forklift / Powered Industrial Truck, Post-Accident Drug & Alcohol Testing, Passenger Incident, Cargo Damage / Shipping Loss |
| Environmental | Spill / Release, Air Emission / Odor Complaint, Severe Weather Damage |
| Property & Facilities | Property Damage, Utility Outage, Water Leak / Flood, Indoor Air Quality / Mold, Elevator / Escalator |
| Information Technology | Cybersecurity Incident, Data Privacy Breach, IT Service Outage |
| Human Resources | Workplace Violence, Harassment / Discrimination, Policy Violation, Reasonable Suspicion Drug / Alcohol, Fitness for Duty / Return to Work, Workplace Bullying |
| Healthcare & Care | Patient / Resident Safety Event, Medication Error, Pressure Injury, Restraint / Seclusion Use, Adverse Drug Reaction, Infection Control Breach |
| Education & Childcare | Student / Child Injury, Behavioral Incident, Student Bullying, School Bus Incident, Field Trip Incident |
| Hospitality & Retail | Customer / Visitor Injury, Food Safety, Cash Discrepancy / Fraud, Aquatic / Pool, Alcohol Service, Guest Room, Crowd / Event |
| Construction | Fall From Height / Scaffold, Crane / Lifting, Excavation / Trench, Underground Utility Strike, Confined Space, Hot Work, Contractor / Subcontractor |
| Investigations & Follow-Up | Incident Investigation / Root Cause Analysis, Corrective & Preventive Action (CAPA) |
| Safeguarding | Suspected Child Abuse / Neglect, Suspected Elder / Vulnerable Adult Abuse |
| Manufacturing & Quality | Product Defect / Quality Non-Conformance |
| Motorsport & Rally | Stage Incident (Car Off / Accident), Rally Medical Intervention, Spectator Safety, Red Flag / Stage Stoppage, Road Closure Breach, Service Park / Refuel Zone, Marshal / Official Incident, Landowner Property Damage Claim, Competitor Conduct / Stewards Referral, Scrutineering Non-Compliance, Rally Vehicle Recovery Log |

## Requirements

- Windows 10 or 11
- To build: the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), or Visual Studio 2022 with the ".NET desktop development" workload

## Build and run

The solution `IncidentReporting.sln` contains both apps.

```powershell
dotnet build IncidentReporting.sln -c Release
dotnet run --project src/IncidentReporting      # Incident Report Manager
dotnet run --project src/FieldToolkit           # Field Toolkit
dotnet test tests/FieldToolkit.Tests            # content, search, timers, layout, ERG parser (any OS)
dotnet test tests/FieldToolkit.UiTests          # UI smoke test: opens every window (Windows only)
```

Or open `IncidentReporting.sln` in Visual Studio and press F5.

### Single-file executable

```powershell
dotnet publish src/IncidentReporting/IncidentReporting.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

This produces `publish\IncidentReporting.exe`, which runs without .NET installed. The same command with `src/FieldToolkit/FieldToolkit.csproj` produces `FieldToolkit.exe`, with its `Content` folder next to it. The GitHub Actions workflow in `.github/workflows/build.yml` builds the apps, runs the tests on every push, and publishes each green build as a release (installer + update manifest).

## Data location

| Item     | Default path                                           |
|----------|--------------------------------------------------------|
| Database | `%LOCALAPPDATA%\IncidentReportManager\incidents.db`    |
| Settings | `%LOCALAPPDATA%\IncidentReportManager\settings.json`   |

## Project layout

```
src/Shared/               Brand palette, BrandAssets, UiMode (Touch + Daylight), JSON settings (both apps)
src/FieldToolkit.Core/    UI-free Field Toolkit logic: first-aid content/search, CPR metronome, timers,
                          window layout, ERG model/parser/search, UTM/MGRS/DMS, NMEA, checklists,
                          kit rules, phonetic alphabet, CSV
src/FieldToolkit/         Field Toolkit app: Launcher/, Framework/ (ToolWindow, WindowManager, registry),
                          Tools/ (FirstAid, Cpr, Hazmat, Location, Timers,
                          Checklists, Kit, Radio), UI/, Content/, Resources/
tools/ErgImport/          ERG PDF → erg.json converter and verifier
tools/render-logos.py     Renders assets/fieldtoolkit/*.svg into the app's PNG/ICO resources
tests/FieldToolkit.Tests/ xUnit tests (net8.0)
tests/FieldToolkit.UiTests/ Windows UI smoke test
src/IncidentReporting/
  Program.cs              Application entry point
  Branding.cs             Product name, colors and embedded logo/icon
  Resources/              app.ico and logo PNGs (generated from assets/logo.svg)
  Models/                 Form template model and report entity
  Templates/              Form catalog (one file per category group)
  Data/                   SQLite repository and settings
  Services/               Printing, HTML/CSV export, formatting/validation
  UI/                     Main window, report editor, dialogs
```

## Adding or changing forms

Forms are declared in code under `Templates/`. To add a form, put a new entry in the relevant `Catalog.*.cs` file:

```csharp
list.Add(Start("GEN-160", "Key Control Report", "General", "Lost, issued or unreturned keys.")
    .Section("Key Details")
    .Text("key_number", "Key Number", required: true)
    .Choice("key_event", "Event", true, "Lost", "Issued", "Returned", "Not Returned")
    .YesNo("rekey_required", "Re-keying Required?")
    .Include(CommonSections.Footer)
    .Build());
```

Use `.Related()` to add a "Related Report" section that links the form to an earlier report.

`Start(...)` adds the standard Incident Information and Reporter sections. `CommonSections.Footer` adds the Description, Witnesses, Follow-Up and Sign-Off sections. Reports store their values by field key, so you can add fields to an existing form without breaking reports saved earlier.

## Logos

**Field Toolkit:** the source artwork is in `assets/fieldtoolkit/`. `toolkit.svg` is the app icon: the
same navy shield as the incident app, with a grid of tool tiles and an amber "+" badge. There is one icon
per tool: `firstaid.svg` (white cross on safety green), `cpr.svg` (heart with pulse line), `hazmat.svg`
(placard diamond with UN plate), `location.svg` (map pin on a crosshair), `timers.svg` (stopwatch),
`checklists.svg` (clipboard with ticks), `kit.svg` (first aid bag with an expiry clock) and `radio.svg`
(handheld radio). Each tool window and taskbar entry uses its
tool's icon. Run `python tools/render-logos.py` to regenerate the embedded PNG/ICO files.

**Incident Report Manager:** the source artwork is `assets/logo.svg`. After you edit it, regenerate `Resources/app.ico` (16 to 256 px) and `Resources/logo-48.png` / `logo-128.png` from the SVG. The app embeds these files, and they are used for the window and taskbar icon, the report header, the About box, the preview pane, printouts and HTML exports.
