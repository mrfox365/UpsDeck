# ⚡ UpsDeck v1.1.1

**Turn your UPS or portable power station into a native laptop-like battery experience on Windows 11 / 10.**

[English](#english) • [Українська](#українська)

---

<a id="english"></a>
## English

**UpsDeck** is a lightweight, zero-dependency native Windows (.NET 9 / WPF) utility designed for desktop PCs powered by a portable power station or UPS.

> **Compatibility & Testing Notice:** UpsDeck was primarily developed and thoroughly tested on an **EcoFlow RIVER 3 Plus** (with EB600 extra battery). Support for other EcoFlow models, standard Windows HID UPS devices (APC, CyberPower, Eaton, etc.), NUT servers, and remote LAN/Cloud connections is implemented using standard protocols and provided on a best-effort basis without guarantee for every specific firmware/model.
>
> **Disclaimer:** UpsDeck is an independent open-source project and is **not affiliated with, endorsed by, or sponsored by EcoFlow Inc.** or any other hardware manufacturer. All trademarks belong to their respective owners.

### ✨ Key Features

- **Native Taskbar Battery Indicator:** Elongated 2:1 Windows 11-style battery gauge embedded directly inside `Shell_TrayWnd` (zero lag on auto-hide and fullscreen apps/games), color-coded by customizable charge zones + optional percentage & power source badge.
- **Floating Desktop Widget:** Compact & Extended modes (live circular charge ring, AC grid voltage & frequency, Input/Output W, per-port breakdown: 220V AC, USB-C, USB-A, DC 12V), desktop-only (`HWND_BOTTOM`) by default, pauses rendering automatically during fullscreen games/videos.
- **4-Tier Gamer-Safe Notifications:** Silent, Standard, non-activating click-through On-Screen Overlay (works over games without stealing keyboard/mouse focus), and Critical Alarm — for custom battery drop thresholds, grid outage/restore, and unstable AC grid voltage.
- **Multi-Tier Power Profiles & Dynamic `%` Switching:** Four customizable profiles (*Normal*, *Light Eco*, *Balanced Eco*, *Maximum Eco*) controlling:
  - Windows Power Plans & Windows 11 Energy Saver
  - CPU Turbo Boost mode & Maximum processor state (`%`)
  - Display Refresh Rate (`Hz`)
  - Safe Monitor Brightness (built-in DDC/CI VCP `0x10` Luminance only or auto-detected Twinkle Tray — never touches monitor power or OSD)
  - Steam **Wallpaper Engine** integration (`Play` / `Pause` / `Stop`)
  - Windows transparency effects
- **Critical Battery Protection:** Automatic Hibernate / Sleep / Shutdown countdown with Cancel and 10-minute Snooze.
- **Universal Telemetry Sources:**
  - **Auto USB (Default):** EcoFlow USB (`WinUSB + COM`) first, automatic fallback to standard **Windows HID UPS / Battery** (zero drivers needed).
  - **Local Wi-Fi / LAN Bridge (Host OFF by default):** Share live telemetry from one USB-connected PC to other PCs/laptops on the same Wi-Fi with 1-click UDP auto-discovery — no internet required.
  - **NUT Client (`upsd` port 3493):** Connect to any Network UPS Tools server (Synology, QNAP, TrueNAS, Linux, Raspberry Pi).
  - **EcoFlow Open API (REST over Wi-Fi):** Monitor your station remotely using free developer keys from [developer.ecoflow.com](https://developer.ecoflow.com/) (ideal when only your router is plugged into the station).
- **High-Priority Startup & Localization:** Optional Task Scheduler logon startup (`Priority=4`, bypasses Windows startup delay), 1-click Desktop Shortcut creation, built-in Telemetry Simulator, Power Outage History log, and **English / Ukrainian / Russian** UI (auto-follows Windows language).

### 🚀 Quick Start (No Installation Required)

1. Download **`UpsDeck-v1.1.1-win-x64-standalone.exe`** from [Releases](../../releases).
2. Place it in any folder you like and run `UpsDeck.exe` (zero runtime or framework installation required).
3. Settings are automatically saved to `%LOCALAPPDATA%\UpsDeck\settings.json`.
4. *(Optional)* Open **History & System** to enable **Start with Windows** or click **Create Desktop Shortcut**.

### 🔌 EcoFlow RIVER 3 Plus USB Driver Note (Windows Code 10)

Due to a known quirk in the EcoFlow RIVER 3 Plus USB HID descriptor, Windows' default `hidusb.sys` driver fails with **Code 10** on `Interface 0`, while the serial telemetry port (`Interface 1` / `COMx`) works out of the box.

- If you already have **EcoFlow Power Manager** installed (or previously installed its driver), `EF-UPS-RIVER 3 Plus (Interface 0)` already uses the `WinUSB` driver and UpsDeck will work immediately. *(Close EcoFlow Power Manager before running UpsDeck so the COM port is not locked.)*
- On a clean Windows installation without EcoFlow software, UpsDeck will automatically show a diagnostic banner if `COM` works while `MI_00` lacks `WinUSB`. To fix it in 30 seconds:
  1. Download [Zadig](https://zadig.akeo.ie/) (open-source USB driver installer).
  2. Click **Options → List All Devices**.
  3. Select **`EF-UPS-RIVER 3 Plus (Interface 0)`** (`VID 3746`, `PID FFFF`, `MI 00`).
  4. Choose **`WinUSB`** and click **Replace Driver**.
  *(Do NOT touch `Interface 1` — leave it on Microsoft's `usbser` COM port driver.)*

### 🛠 Build from Source

Requires [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows:

```powershell
# Standard build
dotnet build UpsDeck.csproj -c Release

# Build portable single-file standalone release + slim zip
.\build-release.ps1
```

---

<a id="українська"></a>
## Українська

**UpsDeck** — легка нативна утиліта для Windows 11 / 10 (.NET 9 / WPF) без сторонніх залежностей, яка перетворює зарядну станцію або ДБЖ (UPS) на повноцінний «ноутбучний» акумулятор для настільного ПК.

> **Примітка щодо сумісності:** Програма розроблялася та перевірялася насамперед на **EcoFlow RIVER 3 Plus** (з додатковою батареєю EB600). Підтримка інших моделей EcoFlow, стандартних Windows HID ДБЖ (APC, CyberPower, Eaton тощо), серверів NUT та віддалених підключень реалізована за стандартними протоколами — робота можлива, але не гарантується для кожної окремої моделі чи прошивки.
>
> **Відмова від відповідальності:** UpsDeck є незалежним open-source проєктом і **не пов'язаний з компанією EcoFlow Inc.** чи іншими виробниками обладнання. Усі торгові марки належать їхнім власникам.

### ✨ Основні можливості

- **Широкий індикатор на панелі задач:** Витягнутий індикатор 2:1 у стилі Windows 11, вбудований безпосередньо в `Shell_TrayWnd` (миттєво ховається разом із панеллю задач та у повноекранних іграх/відео), колірні зони заряду та значок джерела живлення.
- **Віджет на робочому столі:** Компактний і розширений режими (кругова шкала заряду, напруга й частота в розетці, вхід/вихід Вт, навантаження по портах 220V AC / USB-C / USB-A / DC 12V), позаду вікон за замовчуванням, автоматично призупиняє відмальовування під час ігор.
- **4 рівні сповіщень:** Тихе, Стандартне, Екранний оверлей (не перехоплює фокус клавіатури й миші в іграх) та Критична тривога — для власних порогів розряду, зникнення/появи світла та нестабільної напруги в розетці.
- **Профілі енергоспоживання та динамічне перемикання за %:** *Звичайний*, *Легка*, *Середня* та *Максимальна економія* керують схемою живлення Windows, режимом енергозбереження Windows 11, турбо-бустом і лімітом CPU, частотою оновлення екрана (`Hz`), безпечною яскравістю монітора (DDC/CI `VCP 0x10` або Twinkle Tray — живлення та OSD монітора не зачіпаються) та **Wallpaper Engine** (`Play` / `Pause` / `Stop`).
- **Захист при критичному заряді:** Автоматична гібернація, сон або вимкнення ПК із таймером скасування та відкладенням на 10 хвилин.
- **Універсальні джерела телеметрії:**
  - **Авто USB (за замовчуванням):** EcoFlow USB (`WinUSB + COM`) з автоматичним переходом на стандартний **Windows HID ДБЖ / Батарею** без драйверів.
  - **Локальний Wi-Fi / LAN міст (хост вимкнений за замовчуванням):** Передача телеметрії з ПК, підключеного по USB, на інші ПК/ноутбуки у локальній мережі з автопошуком в 1 клік (без інтернету).
  - **NUT клієнт (`upsd : 3493`):** Підключення до NAS (Synology, QNAP, TrueNAS) або Linux-сервера з NUT.
  - **EcoFlow Open API (Wi-Fi):** Віддалений моніторинг через офіційні безкоштовні ключі з [developer.ecoflow.com](https://developer.ecoflow.com/) (зручно, коли до станції підключено лише роутер).

### 🚀 Швидкий запуск

1. Завантажте **`UpsDeck-v1.1.1-win-x64-standalone.exe`** у розділі [Releases](../../releases).
2. Помістіть файл у будь-яку зручну папку та запустіть `UpsDeck.exe` — встановлювати .NET чи додаткові компоненти не потрібно.
3. У розділі **Історія та система** можна в 1 клік створити ярлик на робочому столі та налаштувати автозапуск із високим пріоритетом.

### 🔌 Драйвер для EcoFlow RIVER 3 Plus (Код 10 у Windows)

Через особливість USB HID дескриптора RIVER 3 Plus штатний драйвер Windows `hidusb.sys` видає **Код 10** на `Interface 0`, тоді як COM-порт телеметрії (`Interface 1`) працює одразу.
Якщо раніше не встановлювався EcoFlow Power Manager, UpsDeck автоматично попередить про це на головній панелі. Для вирішення за 30 секунд:
1. Завантажте [Zadig](https://zadig.akeo.ie/).
2. Увімкніть **Options → List All Devices**.
3. Оберіть **`EF-UPS-RIVER 3 Plus (Interface 0)`** (`VID 3746`, `PID FFFF`, `MI 00`), виберіть драйвер **`WinUSB`** і натисніть **Replace Driver** (`Interface 1` не змінюйте).

## License

MIT License — see [LICENSE](LICENSE).
