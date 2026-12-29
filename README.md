<div align="center">

# NakNetwork

### Честная диагностика Wi-Fi и сети Windows в одном окне

Современная замена связке `WifiInfoView + WiFi Analyzer + WinMTR + системные настройки адаптера` **без плацебо-ускорителей** - только реальные замеры, понятные причины тормозов и безопасные исправления с откатом.

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![UI](https://img.shields.io/badge/UI-WPF%20%2B%20WebView2-2C3E50)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows&logoColor=white)
![Arch](https://img.shields.io/badge/arch-x64-blue)
[![Version](https://img.shields.io/github/v/release/nakv1/NakNetwork?label=version&color=DDB44B)](https://github.com/nakv1/NakNetwork/releases/latest)
![License](https://img.shields.io/badge/license-proprietary-lightgrey)

**[⬇ Скачать последнюю версию](https://github.com/nakv1/NakNetwork/releases/latest)**

</div>

---

## О проекте

**NakNetwork** - бесплатная настольная утилита для Windows 10/11, созданная одновременно для обычных пользователей (понятный диагноз «кто виноват» и исправления в 1 клик) и для сетевых инженеров (режим «Инженер», полная таблица 802.11 Information Elements, BSSID, ширина полосы, живой `MTR`, `Bufferbloat`, L2 ARP-сканер, экспорт отчёта).

Главный принцип - **честность**: никаких «ускорителей интернета в 2 раза» и бесполезных твиков реестра. Программа находит реальные причины потерь скорости и обрывов: баг склейки пакетов `RSC` на адаптерах Realtek/Intel, лишние фильтры `Npcap` / `VirtualBox` на Wi-Fi, конфликт VPN-маршрутов, проблемы `NCSI DNS`, перегруженные каналы и слетевшие репитеры.

- **Тёмная тема** в фирменном чёрно-золотом стиле (`NakClean` style) + **чистая светлая тема** в стиле Apple + 3 цветовые палитры.
- **Ноль открытых локальных портов** - интерфейс работает через встроенный мост `WPF <-> WebView2`.
- **Портативный формат** - один автономный файл `NakNetwork.exe`, ничего не устанавливает.

<p align="center">
  <img src="docs/dns-dark.png" alt="NakNetwork - Сеть и DNS (тёмная тема)" width="49%" />
  <img src="docs/dns-light.png" alt="NakNetwork - Сеть и DNS (светлая тема)" width="49%" />
</p>
<p align="center">
  <img src="docs/wifi-light.png" alt="NakNetwork - Wi-Fi эфир" width="49%" />
  <img src="docs/router-light.png" alt="NakNetwork - Настройка роутера" width="49%" />
</p>

---

## ⬇ Скачать

1. Откройте страницу **[последнего релиза](https://github.com/nakv1/NakNetwork/releases/latest)**.
2. Скачайте **`NakNetwork.exe`** - это один автономный файл (`.NET 8` уже внутри, устанавливать ничего не нужно).
3. Запустите. Windows запросит права администратора (UAC) - они нужны для переключения DNS, снятия проблемных привязок фильтров, отключения `RSC` и чтения журналов сбоев сети.

> **Если Windows SmartScreen показал предупреждение:** у независимых бесплатных утилит нет платной цифровой подписи сертификата, поэтому при первом запуске может появиться синее окно защиты Windows. Нажмите **«Подробнее» -> «Выполнить в любом случае»** (целостность файла можно сверить по `.sha256` ниже).

Рядом с файлом лежит **`NakNetwork.exe.sha256`** - по нему можно проверить целостность скачанного файла:

```powershell
Get-FileHash .\NakNetwork.exe -Algorithm SHA256
```

---

## Возможности

| Раздел | Что умеет |
|---|---|
| **Обзор сети** | 4 главные карточки (Wi-Fi, состояние ПК и адаптера, маршрут/VPN, текущий трафик), список найденных проблем с кнопками «Исправить», сохранение снимков «До / После», копирование короткого текстового отчёта для техподдержки и экспорт полного `JSON`. |
| **Wi-Fi эфир** | Нативный сканер `wlanapi.dll` с декодером 802.11 IE (WPA2/WPA3, WPS, модель роутера, Country Code, BSS Load, 20/40/80/160 МГц), отдельные сортируемые колонки **Качество %** и **Сигнал (dBm)**, автообновление, интерактивный спектр 2,4 и 5 ГГц, умный советник каналов с режимом **«Умный дом / ТВ (без DFS)»** и детектором своих IoT-устройств. |
| **Сеть и DNS** | Переключение DNS в 1 клик (`Cloudflare`, `Google`, `Яндекс.DNS`, `OpenDNS`, `Quad9`, `AdGuard DNS`, `DHCP`, `Свой DNS`) с защитой VPN-адаптеров по умолчанию, реальный UDP DNS-бенчмарк и безопасная починка сети Windows (`flushdns`, `release/renew`, очистка ARP, сброс Winsock). |
| **Тесты линии** | Быстрая проверка цепочки «ПК -> Роутер -> DNS -> Интернет» в 1 клик, встроенный тест скорости (Download / Upload / Ping / Jitter), живая трассировка **MTR** в реальном времени, тест **Bufferbloat** (`A+..F`) с автообходом локального ICMP-перехвата VPN и вкладка сравнения замеров **«До / После»**. |
| **Адаптер и ПК** | Диагностика `RSC`, фильтров `Npcap`/`VirtualBox`, схемы питания Wi-Fi, `TCP Auto-Tuning`, Bluetooth на одноантенных картах и прав геолокации Windows 11. Безопасные автофиксы с журналом откатов + вкладка **«Сбои за 24 ч»** с разбором журналов `NCSI`, `Tcpip`, драйверов и `WLAN`. |
| **Домашняя сеть** | Быстрый L2 ARP-сканер (`SendARP`) за ~3–4 сек, обходящий VPN и находящий устройства с закрытым ICMP, быстрый пинг любого устройства в 1 клик, кнопка открытия админки роутера и список программ на ПК, которые прямо сейчас используют сеть. |
| **Настройка роутера** | Автоопределение марки роутера (`TP-Link`, `Keenetic`, `ASUS`, `Huawei`, `Xiaomi` и др.), наглядная схема меню с подстановкой рекомендованных каналов из твоего эфира, инструкции по разделению 2,4/5 ГГц и восстановлению слетевших репитеров/Mesh. |

---

## Планы

- **v1.0.0** - Первый публичный релиз (русский интерфейс, автономный `NakNetwork.exe`).
- **v1.1.0** - Полная локализация на английский язык (**RU / EN**).

---

## Сборка из исходников

Требуется `.NET 8 SDK` и `Node.js 20+` (Windows 10/11 x64):

```powershell
# 1. Сборка интерфейса
cd NetScope.UI
npm install
npm run build
cd ..

# 2. Тесты и сборка решения
dotnet test NetScope.sln -c Release

# 3. Портативная сборка одного файла NakNetwork.exe
dotnet publish NetScope.App\NetScope.App.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false `
  -o publish
```

---

## Требования

- Windows 10 (1809+) или Windows 11 (x64).
- Microsoft Edge WebView2 Runtime (предустановлен в Windows 11 и большинстве систем Windows 10).
