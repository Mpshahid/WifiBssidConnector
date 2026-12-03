# Wi-Fi BSSID Connector

A dark-themed Windows app that shows every Wi-Fi access point around you and connects to the **exact access point (BSSID)** you choose, not just to a network name.

## What's on screen

- **Adapter cards**: every Wi-Fi card on the PC, with its state and current connection. Click one to scan. Each card has an **On/Off switch**: click it to turn the adapter off or back on. Turned-off Wi-Fi adapters appear as dashed "Disabled" cards with the switch set to Off. LAN and other non-Wi-Fi adapters get cards too, showing link state, link speed and IP. Click one to see its live throughput: the Wi-Fi panels hide and the throughput chart fills the window. Click a Wi-Fi card to bring the Wi-Fi panels back. Only adapters that Control Panel > Network Connections shows are listed (hidden and old device entries are left out). Cards sit 4 per row and wrap onto more rows. Both ask for administrator approval (Windows UAC prompt), because Windows only lets administrators change adapters.
- **Networks**: each SSID in its own colour, with the number of access points, signal bars, bands, security and whether Windows has a saved password. Type in the filter box to search.
- **Channel map**: each access point drawn as a curve over the channels it uses (2.4 / 5 / 6 GHz tabs). Height = signal strength, width = channel width, and the 5 GHz radar (DFS) channels are shaded. Hover a curve for details; click it to select that access point.
- **Spectrum analyser** (tab on the channel map card; it takes the whole right-hand column):
  - Spectrum: amplitude (dBm) across the band with **Current**, **Average** and **Max hold** traces and a **Density** (persistence) layer; click a chip to show or hide each. Network names are labelled on their peaks.
  - Waterfall: one row per scan, newest on top, coloured from -95 dBm (dark blue) to -25 dBm (red/white).
  - Busy bars: an interference score (0-100) per 20 MHz channel from the access points on or overlapping it, their strength and reported load. The best channel (and best 80 MHz block on 5/6 GHz) is marked.
  - Scale controls: on the spectrum, **Level** ▲▼ moves the dBm scale and **Zoom** −/+ changes dB per division. On the waterfall, **Brightness** and **Contrast** set the colour range. **Auto** fits each one to the strongest signal. Mouse wheel = level/brightness, Ctrl + wheel = zoom/contrast, double-click = back to Auto.
  - Hover anywhere for frequency, channel, current/average/max level and the access points there.
  - The spectrum is modelled from scan data: each access point's RSSI spread over its channel using the 802.11 transmit spectral mask, on a -95 dBm noise floor. A Wi-Fi card can't see non-Wi-Fi energy (microwaves, Bluetooth); that needs analyser hardware such as a Wi-Spy. While the analyser is open, auto-scan runs every 6 seconds.
- **Access points**: band, channel, width, signal, Wi-Fi standard, antenna streams, security, cipher, management-frame protection (PMF), client count, channel load, fast-roaming support (802.11k/v/r), Wi-Fi 7 multi-link (MLO), country, AP uptime and chipset hint. Click a header to sort, double-click a row to connect, right-click for copy options.
- **Connection**:
  - A progress tracker (Profile → Disconnect → Associate → Authenticate → Connected → IP address → Verify BSSID).
  - Live tiles for signal, channel, link speed, standard, security and IP address.
  - A 3-minute chart of signal and Rx/Tx speed, marking connects, disconnects and switches to another access point.
  - A text report you can copy.
- **PHY details** (opens when you select an access point):
  - Headline tiles: standard, max rate, width, modulation, signal.
  - Visual cards: **Speed** (AP max vs 2x2 and 1x1 devices, the rate your current signal supports, live Rx/Tx), **Modulation** ladder (what the AP supports and what your signal can sustain), **Radio** (Wi-Fi generations, antenna streams, channel width) and **Channel position** in the band.
  - **Features at a glance**: green/amber/grey checklist for speed, efficiency, security and roaming features.
  - Every field the AP advertises, grouped into Link & channel / Wi-Fi generations / Security, QoS & roaming / Device & raw. Click a section header to collapse or expand it; hover any ⓘ for a plain-language explanation.
- **Throughput** (third tab on the bottom card): live download/upload speed of the selected adapter, measured from its real byte counters every second (the actual traffic, not the link rate). Shows current, peak and average speed, the data moved since the app opened, and the adapter's link speed. Choose a 1, 5 or 15 minute view. It follows the adapter card you select, and the chips at the top let you watch any other network adapter (Ethernet, VPN, virtual, Bluetooth). Grey dot = no link, red dot = turned off. Pick a turned-off adapter to get an **Enable adapter** button. Chips are toggles: click more adapters to compare them in a grid of charts (2 side by side, 2×2, 3×2, up to 3×3 for 9 adapters), each with live ↓/↑, peak and link speed. Click a chip again to remove its chart.
- **Auto-scan** re-scans every 15 seconds.

## Run it on any PC

Copy `WifiBssidConnector.exe` to any Windows 10 or 11 PC (x64, x86 or ARM64) and double-click it. It's a single file with nothing to install and doesn't need admin rights. It uses .NET Framework 4.8, which is built into Windows.

To rebuild from source (uses the C# compiler that comes with Windows, no SDK needed):

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1 -Run
```

The app icon is `src\app.ico`, drawn by `tools\MakeIcon.ps1`. Run that script again if you change the design, then rebuild.

## Notes

- **Location access**: on Windows 11 24H2 and later, scanning needs Settings > Privacy & security > Location > "Let desktop apps access your location" turned on. The app tells you if it's blocked.
- **Passwords**: if Windows already has a saved password for the network, the app uses it. Otherwise it asks for the password and saves the network as manual-connect only, so Windows won't join it on its own later. Tick "Ask for password" to replace a saved one. Enterprise (802.1X) networks need to be joined once through Windows first.
- **Roaming**: the BSSID lock applies when connecting. Windows can still switch to another access point later if the signal drops. The live chart marks it if that happens.
