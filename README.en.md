<div align="center">

# NakNetwork

### Honest Windows Wi-Fi & Network Diagnostics in One Window

A modern replacement for `WifiInfoView + WiFi Analyzer + WinMTR + Windows adapter tweaks` **with zero placebo boosters** - real measurements, clear root-cause diagnostics, and safe fixes with rollback.

**[🇷🇺 Русский](README.md) · 🇬🇧 English**

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![UI](https://img.shields.io/badge/UI-WPF%20%2B%20WebView2-2C3E50)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white)
![Arch](https://img.shields.io/badge/arch-x64-blue)
[![Version](https://img.shields.io/github/v/release/nakv1/NakNetwork?label=version&color=DDB44B)](https://github.com/nakv1/NakNetwork/releases/latest)
![License](https://img.shields.io/badge/license-proprietary-lightgrey)

**[⬇ Download Latest Release](https://github.com/nakv1/NakNetwork/releases/latest)**

</div>

---

## About

**NakNetwork** is a free portable desktop utility for Windows 10/11 built for both everyday users (clear "who's to blame" diagnostics and 1-click safe fixes) and network engineers (Engineer mode, full 802.11 Information Elements table, BSSID, channel width, live `MTR`, `Bufferbloat`, Router-vs-Internet dual live graph, game server ping, L2 ARP LAN scanner, and CSV/JSON exports).

The core principle is **honesty**: no fake "2x internet boosters" or placebo registry hacks. NakNetwork pinpoints real causes of speed drops and lag spikes: the `RSC` bug on Realtek/Intel Wi-Fi adapters, intrusive `Npcap` / `VirtualBox` filter bindings, Windows P2P Delivery Optimization background uploads, VPN route conflicts, `NCSI` DNS failures, congested channels, and dropped mesh/repeaters.

- **Full RU / EN localization** (instant switcher in the sidebar footer).
- **Dark obsidian-gold theme** (`NakClean` style) + **clean Apple-style light theme** + 3 palettes.
- **Zero open local network ports** - native `WPF <-> WebView2` message bridge.
- **Built-in auto-updater** with **SHA-256 verification** and seamless restart without extra UAC prompts.
- **Single portable executable** - one standalone `NakNetwork.exe`, no installer required.

<p align="center">
  <img src="docs/dns-dark.png" alt="NakNetwork - Network & DNS (Dark)" width="49%" />
  <img src="docs/dns-light.png" alt="NakNetwork - Network & DNS (Light)" width="49%" />
</p>
<p align="center">
  <img src="docs/wifi-light.png" alt="NakNetwork - Wi-Fi Analyzer" width="49%" />
  <img src="docs/router-light.png" alt="NakNetwork - Router Setup Guide" width="49%" />
</p>

---

## ⬇ Download

1. Open the **[latest release](https://github.com/nakv1/NakNetwork/releases/latest)** page.
2. Download **`NakNetwork.exe`** - single standalone `.exe` (`.NET 8` runtime bundled inside, nothing to install).
3. Run it and accept the Administrator (UAC) prompt - needed for 1-click DNS switching, fixing `RSC`/filter bindings/Delivery Optimization, and reading Windows network incident logs.

> **If Windows SmartScreen appears:** independent free utilities don't carry a paid EV code-signing certificate, so Windows may show a warning on first launch. Click **More info -> Run anyway** (you can verify integrity via `.sha256` below).

Verify integrity with **`NakNetwork.exe.sha256`**:

```powershell
Get-FileHash .\NakNetwork.exe -Algorithm SHA256
```

---

## Features

| Section | What it does |
|---|---|
| **Overview** | 4 live KPI cards (Wi-Fi, PC & Adapter Health, Internet Route/VPN, Live Traffic), detected bottlenecks with 1-click fixes, Before/After snapshots, 1-click plain-text support summary copy, and full `JSON` export. |
| **Wi-Fi Analyzer** | Native `wlanapi.dll` scanner with 802.11 IE decoder (WPA2/WPA3, WPS, router model, Country Code, BSS Load, 20/40/80/160 MHz), separate sortable **Quality %** and **Signal (dBm)** columns, auto-refresh, 2.4 & 5 GHz spectrum chart, Smart Home / TV non-DFS channel advisor, IoT companion detector, and **CSV export** in Engineer mode. |
| **Network & DNS** | 1-click DNS switching (`Cloudflare`, `Google`, `Yandex DNS`, `OpenDNS`, `Quad9`, `AdGuard DNS`, `DHCP`, `Custom DNS`) protecting VPN adapters by default, real UDP DNS benchmark, rollback support, and Windows network stack repair (`flushdns`, `release/renew`, ARP flush, Winsock reset). |
| **Line Tests** | 4-step **Line Check** (`PC -> Router -> DNS -> Internet`), live **Router vs Internet** dual ping graph (micro-freeze catcher), **Game Server Ping** (CS2/Dota 2, Valorant, Discord, Twitch), multi-stream **Speedtest**, live **MTR** with CSV export, **Bufferbloat** (`A+..F`) with VPN ICMP bypass, and **Before / After** comparison. |
| **Adapter & PC** | Diagnostics for `RSC`, `Npcap`/`VirtualBox` filter bindings, Wi-Fi power plan, `TCP Auto-Tuning`, **Windows P2P Delivery Optimization**, single-antenna Bluetooth interference, and Windows 11 Location access. Safe fixes with rollback journal + **24h Network Incidents** log analyzer (`NCSI`, drivers, `Tcpip`, `WLAN`). |
| **Home Network** | Fast L2 `SendARP` LAN scanner bypassing VPN and finding ICMP-firewalled devices, per-device live ping button, 1-click router admin launcher, and live list of local processes using the network. |
| **Router Guide** | Auto-detects router brand (`TP-Link`, `Keenetic`, `ASUS`, `Huawei`, `Xiaomi`, etc.), interactive menu mockup filled with recommended channels from your live Wi-Fi scan, plus step-by-step guides to split 2.4/5 GHz and fix dropped repeaters/Mesh. |

---

## Build from Source

Requires `.NET 8 SDK` and `Node.js 20+` (Windows 10/11 x64):

```powershell
# 1. Build UI
cd NetScope.UI
npm install
npm run build
cd ..

# 2. Run tests
dotnet test NetScope.sln -c Release

# 3. Publish single-file portable NakNetwork.exe
dotnet publish NetScope.App\NetScope.App.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false `
  -o publish
```
