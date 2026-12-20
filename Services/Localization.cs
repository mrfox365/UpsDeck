using System;
using System.Collections.Generic;
using System.Globalization;

namespace UpsDeck.Services;

/// <summary>
/// Full localization support: English (en), Ukrainian (uk), Russian (ru).
/// Default "auto" follows Windows UI culture (uk -> Ukrainian, ru -> Russian, otherwise English).
/// </summary>
public static class Loc
{
    public static string CurrentLang { get; private set; } = "en";

    public static void SetLanguage(string settingValue)
    {
        if (string.IsNullOrWhiteSpace(settingValue) || settingValue.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            string sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            CurrentLang = sys switch
            {
                "uk" => "uk",
                "ru" => "ru",
                _ => "en"
            };
        }
        else
        {
            string v = settingValue.ToLowerInvariant();
            CurrentLang = v is "uk" or "ru" or "en" ? v : "en";
        }
    }

    public static string T(string key)
    {
        if (Strings.TryGetValue(key, out var entry))
        {
            return CurrentLang switch
            {
                "uk" => entry.Uk,
                "ru" => entry.Ru,
                _ => entry.En
            };
        }
        return key;
    }

    public static string F(string key, params object[] args) => string.Format(T(key), args);

    private static readonly Dictionary<string, (string En, string Uk, string Ru)> Strings = new()
    {
        // App & Navigation
        ["AppSubtitle"] = ("UPS & Power Monitor", "Монітор ДБЖ і живлення", "Монитор ИБП и питания"),
        ["NavDashboard"] = ("⚡  Dashboard", "⚡  Головна панель", "⚡  Главная панель"),
        ["NavAlerts"] = ("🔔  Notifications", "🔔  Сповіщення", "🔔  Уведомления"),
        ["NavPower"] = ("💻  Power & Display", "💻  Живлення та дисплей", "💻  Питание и дисплей"),
        ["NavWidget"] = ("🎨  Indicator & Widget", "🎨  Індикатор та віджет", "🎨  Индикатор и виджет"),
        ["NavSystem"] = ("📊  History & System", "📊  Історія та система", "📊  История и система"),
        ["ExitApp"] = ("Exit application", "Вихід з програми", "Выход из программы"),

        // Flow states & statuses
        ["Connecting"] = ("Connecting...", "Підключення...", "Подключение..."),
        ["SearchingUsb"] = ("Searching for USB...", "Пошук USB...", "Поиск USB..."),
        ["Offline"] = ("Disconnected", "Немає зв'язку", "Нет связи"),
        ["OfflineShort"] = ("○ OFFLINE", "○ ОФЛАЙН", "○ ОФЛАЙН"),
        ["OfflineLong"] = ("○ DISCONNECTED", "○ НЕМАЄ ЗВ'ЯЗКУ", "○ НЕТ СВЯЗИ"),
        ["NoUsb"] = ("Check USB", "Перевірте USB", "Проверьте USB"),
        ["StateBypass"] = ("Grid • Bypass", "Мережа • Байпас", "Сеть • Байпас"),
        ["StateCharging"] = ("Grid • Charging", "Мережа • Зарядка", "Сеть • Зарядка"),
        ["StateDischarging"] = ("On Battery", "Від батареї", "От батареи"),
        ["GaugeBypassShort"] = ("● BYPASS", "● БАЙПАС", "● БАЙПАС"),
        ["GaugeBypassLong"] = ("● GRID • BYPASS", "● МЕРЕЖА • БАЙПАС", "● СЕТЬ • БАЙПАС"),
        ["GaugeChargingShort"] = ("▲ CHARGING", "▲ ЗАРЯДКА", "▲ ЗАРЯДКА"),
        ["GaugeChargingLong"] = ("▲ CHARGING", "▲ ЗАРЯДЖАЄТЬСЯ", "▲ ЗАРЯЖАЕТСЯ"),
        ["GaugeBatteryShort"] = ("▼ BATTERY", "▼ БАТАРЕЯ", "▼ БАТАРЕЯ"),
        ["GaugeBatteryLong"] = ("▼ DISCHARGING", "▼ РОЗРЯДЖАЄТЬСЯ", "▼ РАЗРЯЖАЕТСЯ"),
        ["ConnectedFull"] = ("Connected (WinUSB + {0})", "Підключено (WinUSB + {0})", "Подключено (WinUSB + {0})"),
        ["SimStatus"] = ("Simulation mode", "Режим симуляції", "Режим симуляции"),
        ["SimBadge"] = ("SIMULATION ACTIVE", "СИМУЛЯЦІЯ АКТИВНА", "СИМУЛЯЦИЯ АКТИВНА"),

        // Dashboard
        ["DashTitle"] = ("Dashboard", "Головна панель", "Главная панель"),
        ["WidgetOn"] = ("Widget: On", "Віджет: Увімк.", "Виджет: Вкл."),
        ["WidgetOff"] = ("Widget: Off", "Віджет: Вимк.", "Виджет: Выкл."),
        ["RefreshBtn"] = ("↻ Refresh", "↻ Оновити", "↻ Обновить"),
        ["CapWithExtra"] = ("Capacity: {0} Wh (with extra battery)", "Ємність: {0} Wh (з доп. АКБ)", "Ёмкость: {0} Wh (с доп. АКБ)"),
        ["CapBase"] = ("Capacity: {0} Wh", "Ємність: {0} Wh", "Ёмкость: {0} Wh"),
        ["GridVoltageHeader"] = ("AC GRID VOLTAGE", "НАПРУГА В МЕРЕЖІ", "НАПРЯЖЕНИЕ В СЕТИ"),
        ["VoltNormal"] = ("NORMAL", "НОРМА", "НОРМА"),
        ["VoltLow"] = ("LOW VOLTAGE", "НИЗЬКА НАПРУГА", "НИЗКОЕ НАПРЯЖЕНИЕ"),
        ["VoltHigh"] = ("HIGH VOLTAGE", "ВИСОКА НАПРУГА", "ВЫСОКОЕ НАПРЯЖЕНИЕ"),
        ["VoltNoGrid"] = ("NO GRID", "НЕМАЄ МЕРЕЖІ", "НЕТ СЕТИ"),
        ["VoltOffline"] = ("OFFLINE", "ОФЛАЙН", "ОФЛАЙН"),
        ["SafeRange"] = ("Nominal range", "Допустимі межі", "Допустимые пределы"),
        ["PcPlanPrefix"] = ("Power plan: {0}", "План ПК: {0}", "План ПК: {0}"),
        ["InputPowerHeader"] = ("INPUT POWER", "ВХІДНА ПОТУЖНІСТЬ", "ВХОДНАЯ МОЩНОСТЬ"),
        ["InputSub"] = ("Grid: {0:F0} W • Solar/DC: {1:F0} W", "Мережа: {0:F0} W • Сонце/DC: {1:F0} W", "Сеть: {0:F0} W • Солнце/DC: {1:F0} W"),
        ["OutputPowerHeader"] = ("OUTPUT POWER", "ВИХІДНА ПОТУЖНІСТЬ", "ВЫХОДНАЯ МОЩНОСТЬ"),
        ["OutputSub"] = ("AC limit: {0} W ({1} Hz)", "Ліміт AC: {0} W ({1} Hz)", "Лимит AC: {0} W ({1} Hz)"),
        ["TempsHeader"] = ("TEMPERATURES", "ТЕМПЕРАТУРИ", "ТЕМПЕРАТУРЫ"),
        ["TempsSub"] = ("Inverter • Main • Extra battery", "Інвертор • Основна • Доп. АКБ", "Инвертор • Основная • Доп. АКБ"),
        ["RuntimeHeader"] = ("ESTIMATED RUNTIME", "РОЗРАХУНКОВИЙ ЧАС", "РАСЧЁТНОЕ ВРЕМЯ"),
        ["StatePrefix"] = ("Status: {0}", "Стан: {0}", "Состояние: {0}"),
        ["PortBreakdownHeader"] = ("OUTPUT BREAKDOWN BY PORT", "РОЗПОДІЛ НАВАНТАЖЕННЯ ПО ВИХОДАХ", "РАСПРЕДЕЛЕНИЕ НАГРУЗКИ ПО ВЫХОДАМ"),
        ["ChartOutputTitle"] = ("OUTPUT POWER (W)", "ВИХІДНА ПОТУЖНІСТЬ (W)", "ВЫХОДНАЯ МОЩНОСТЬ (W)"),
        ["ChartVoltageTitle"] = ("AC GRID VOLTAGE (V)", "НАПРУГА В МЕРЕЖІ (V)", "НАПРЯЖЕНИЕ В СЕТИ (V)"),
        ["ChartCollecting"] = ("Collecting data...", "Збір даних...", "Сбор данных..."),
        ["ChartRange"] = ("min {0:F0} • max {1:F0} {2}", "мін {0:F0} • макс {1:F0} {2}", "мин {0:F0} • макс {1:F0} {2}"),

        // Notification Severities (clean product terminology!)
        ["SevMinimal"] = ("Silent", "Тихе", "Тихое"),
        ["SevStandard"] = ("Standard", "Стандартне", "Стандартное"),
        ["SevOverlay"] = ("On-Screen Overlay", "Екранний оверлей", "Экранный оверлей"),
        ["SevCritical"] = ("Critical Alarm", "Критична тривога", "Критическая тревога"),

        // Alerts Page
        ["AlertsTitle"] = ("Notifications & Thresholds", "Сповіщення та пороги", "Уведомления и пороги"),
        ["AlertsDesc"] = ("Configure discharge thresholds, grid voltage limits, and notification styles. Overlays do not steal focus.",
                          "Налаштуйте пороги розряду, межі напруги мережі та стиль сповіщень. Оверлеї не перехоплюють фокус.",
                          "Настройте пороги разряда, пределы напряжения сети и стиль уведомлений. Оверлеи не перехватывают фокус."),
        ["AlertsTestHeader"] = ("PREVIEW NOTIFICATION STYLES", "ПЕРЕВІРКА СТИЛІВ СПОВІЩЕНЬ", "ПРОВЕРКА СТИЛЕЙ УВЕДОМЛЕНИЙ"),
        ["RulesHeader"] = ("BATTERY DISCHARGE THRESHOLDS", "ПОРОГИ РОЗРЯДУ БАТАРЕЇ", "ПОРОГИ РАЗРЯДА БАТАРЕИ"),
        ["RulesSub"] = ("Trigger alerts when battery drops below each level while discharging.",
                        "Спрацьовують при зниженні заряду під час роботи від батареї.",
                        "Срабатывают при снижении заряда во время работы от батареи."),
        ["AddThresholdBtn"] = ("+ Add threshold", "+ Додати поріг", "+ Добавить порог"),
        ["HysteresisLabel"] = ("Hysteresis (anti-repeat):", "Гістерезис (захист від повторів):", "Гистерезис (защита от повторов):"),
        ["GridEventsHeader"] = ("GRID EVENTS & VOLTAGE MONITORING", "ПОДІЇ МЕРЕЖІ ТА КОНТРОЛЬ НАПРУГИ", "СОБЫТИЯ СЕТИ И КОНТРОЛЬ НАПРЯЖЕНИЯ"),
        ["ChkPowerLost"] = ("Notify on grid outage (switched to battery)", "Сповіщати при зникненні мережі (перехід на батарею)", "Уведомлять при пропадании сети (переход на батарею)"),
        ["ChkPowerRestored"] = ("Notify when grid power is restored", "Сповіщати при відновленні електроживлення", "Уведомлять при восстановлении питания"),
        ["ChkFullCharge"] = ("Notify when charged to:", "Сповіщати при заряді до:", "Уведомлять при заряде до:"),
        ["ChkUnstableVoltage"] = ("Alert on unstable AC grid voltage", "Попереджати про нестабільну напругу в мережі", "Предупреждать о нестабильном напряжении в сети"),
        ["VoltMinLabel"] = ("Minimum normal voltage (V):", "Мінімальна норма напруги (V):", "Минимальная норма напряжения (V):"),
        ["VoltMaxLabel"] = ("Maximum normal voltage (V):", "Максимальна норма напруги (V):", "Максимальная норма напряжения (V):"),

        // Power & Display Page
        ["PowerTitle"] = ("Power Management & Display", "Живлення ПК та дисплей", "Питание ПК и дисплей"),
        ["PowerDesc"] = ("Automatic Windows power plan switching, critical-charge protection, and display brightness control.",
                         "Автоматичне перемикання схем живлення Windows, захист при критичному заряді та керування яскравістю дисплея.",
                         "Автоматическое переключение схем питания Windows, защита при критическом заряде и управление яркостью дисплея."),
        ["PlansHeader"] = ("WINDOWS POWER PLANS", "СХЕМИ ЖИВЛЕННЯ WINDOWS", "СХЕМЫ ПИТАНИЯ WINDOWS"),
        ["ReloadPlansBtn"] = ("↻ Reload plans", "↻ Оновити схеми", "↻ Обновить схемы"),
        ["ChkAutoPlan"] = ("Automatically switch power plan on grid / battery transitions",
                           "Автоматично перемикати схему живлення при переході мережа ↔ батарея",
                           "Автоматически переключать схему питания при переходе сеть ↔ батарея"),
        ["AcPlanLabel"] = ("On AC grid power:", "Від мережі (220V):", "От сети (220V):"),
        ["BattPlanLabel"] = ("On battery power:", "Від батареї:", "От батареи:"),
        ["CriticalHeader"] = ("CRITICAL BATTERY PROTECTION", "ЗАХИСТ ПРИ КРИТИЧНОМУ ЗАРЯДІ", "ЗАЩИТА ПРИ КРИТИЧЕСКОМ ЗАРЯДЕ"),
        ["ChkCritical"] = ("Automatically protect PC when battery reaches critical level",
                           "Автоматично виконувати захисну дію при критичному рівні заряду",
                           "Автоматически выполнять защитное действие при критическом заряде"),
        ["CritLevelLabel"] = ("Critical level (%):", "Критичний рівень (%):", "Критический уровень (%):"),
        ["CritActionLabel"] = ("Action:", "Дія:", "Действие:"),
        ["TestCountdownBtn"] = ("Test countdown", "Тест таймера", "Тест таймера"),
        ["CritTimerLabel"] = ("Cancel timer (sec):", "Таймер скасування (сек):", "Таймер отмены (сек):"),
        ["ActHibernate"] = ("Hibernate", "Гібернація", "Гибернация"),
        ["ActSleep"] = ("Sleep", "Сон", "Сон"),
        ["ActShutdown"] = ("Shut down", "Вимкнення", "Выключение"),
        ["ActNone"] = ("None", "Немає", "Нет"),
        ["DisplayHeader"] = ("MONITOR BRIGHTNESS", "ЯСКРАВІСТЬ МОНІТОРА", "ЯРКОСТЬ МОНИТОРА"),
        ["DisplaySafeNote"] = ("Controls brightness only (DDC/CI VCP 0x10 or Twinkle Tray). Monitor power and OSD are never accessed.",
                               "Регулює лише яскравість (DDC/CI VCP 0x10 або Twinkle Tray). Живлення та OSD монітора не використовуються.",
                               "Регулирует только яркость (DDC/CI VCP 0x10 или Twinkle Tray). Питание и OSD монитора не используются."),
        ["ChkBrightness"] = ("Adjust monitor brightness by active profile",
                             "Змінювати яскравість монітора згідно з профілем",
                             "Изменять яркость монитора согласно профилю"),
        ["BrightMethodLabel"] = ("Control method:", "Спосіб керування:", "Способ управления:"),
        ["BrightBuiltIn"] = ("Built-in DDC/CI", "Вбудований DDC/CI", "Встроенный DDC/CI"),
        ["BrightTwinkle"] = ("Twinkle Tray", "Twinkle Tray", "Twinkle Tray"),
        ["TwinklePathLabel"] = ("Twinkle Tray path:", "Шлях Twinkle Tray:", "Путь Twinkle Tray:"),
        ["FindBtn"] = ("🔍 Find", "🔍 Знайти", "🔍 Найти"),
        ["BrowseBtn"] = ("Browse...", "Огляд...", "Обзор..."),
        ["BrightAcLabel"] = ("Brightness on AC:", "Яскравість від мережі:", "Яркость от сети:"),
        ["BrightBattLabel"] = ("Brightness on battery:", "Яскравість від батареї:", "Яркость от батареи:"),
        ["TestBtn"] = ("Test", "Тест", "Тест"),

        // Indicator & Widget Page
        ["WidgetPageTitle"] = ("Taskbar Indicator & Desktop Widget", "Індикатор на панелі задач та віджет", "Индикатор на панели задач и виджет"),
        ["WidgetPageDesc"] = ("Customize color thresholds, taskbar battery indicator, system tray icon, and desktop widget.",
                              "Налаштуйте колірні зони заряду, індикатор на панелі задач, іконку трею та віджет робочого столу.",
                              "Настройте цветовые зоны заряда, индикатор на панели задач, значок трея и виджет рабочего стола."),
        ["IndicatorHeader"] = ("TASKBAR & TRAY INDICATOR", "ІНДИКАТОР НА ПАНЕЛІ ЗАДАЧ ТА В ТРЕЇ", "ИНДИКАТОР НА ПАНЕЛИ ЗАДАЧ И В ТРЕЕ"),
        ["GreenFrom"] = ("Green from (%):", "Зелений від (%):", "Зелёный от (%):"),
        ["YellowFrom"] = ("Yellow from (%):", "Жовтий від (%):", "Жёлтый от (%):"),
        ["RedRange"] = ("Red: 0% – {0}%", "Червоний: 0% – {0}%", "Красный: 0% – {0}%"),
        ["ChkTaskbarBar"] = ("Show wide battery indicator on taskbar", "Показувати широкий індикатор батареї на панелі задач", "Показывать широкий индикатор батареи на панели задач"),
        ["ChkTaskbarPct"] = ("Show percentage next to taskbar battery", "Показувати відсотки (%) поруч з індикатором", "Показывать проценты (%) рядом с индикатором"),
        ["ChkHideDupTray"] = ("Hide duplicate icon in system tray while taskbar indicator is active",
                              "Приховувати дублікат у системному треї, коли активний індикатор панелі задач",
                              "Скрывать дубликат в системном трее, когда активен индикатор панели задач"),
        ["OffsetLabel"] = ("Horizontal offset:", "Горизонтальне зміщення:", "Горизонтальное смещение:"),
        ["ChkTrayPct"] = ("Show percentage inside tray icon (replaces plug badge)",
                          "Показувати цифри % у малій іконці трею (замість значка вилки)",
                          "Показывать цифры % в малой иконке трея (вместо значка вилки)"),
        ["ChkTrayBadge"] = ("Show power source icon (grid plug / charging bolt)",
                            "Показувати значок джерела живлення (вилка / блискавка)",
                            "Показывать значок источника питания (вилка / молния)"),
        ["PreviewHeader"] = ("PREVIEW", "ПЕРЕДПЕРЕГЛЯД", "ПРЕДПРОСМОТР"),
        ["PreviewLive"] = ("Live preview", "Оновлюється наживо", "Обновляется в реальном времени"),
        ["WidgetHeader"] = ("DESKTOP WIDGET", "ВІДЖЕТ НА РОБОЧОМУ СТОЛІ", "ВИДЖЕТ НА РАБОЧЕМ СТОЛЕ"),
        ["ChkWidgetEnabled"] = ("Show floating desktop widget", "Показувати віджет на робочому столі", "Показывать виджет на рабочем столе"),
        ["WidgetModeLabel"] = ("Widget layout:", "Режим віджета:", "Режим виджета:"),
        ["WidgetCompact"] = ("Compact (gauge, watts, grid voltage)", "Компактний (шкала, Вати, напруга)", "Компактный (шкала, Ватты, напряжение)"),
        ["WidgetExtended"] = ("Extended (+ AC, USB-C, USB-A, DC ports)", "Розширений (+ порти 220V, USB-C, USB-A, DC)", "Расширенный (+ порты 220V, USB-C, USB-A, DC)"),
        ["WidgetLayerLabel"] = ("Window layer:", "Розташування шару:", "Расположение слоя:"),
        ["LayerDesktop"] = ("Desktop only (behind normal windows)", "Лише на робочому столі (позаду вікон)", "Только на рабочем столе (позади окон)"),
        ["LayerTopMost"] = ("Always on top", "Поверх усіх вікон", "Поверх всех окон"),
        ["ChkWidgetLock"] = ("Lock widget position", "Закріпити позицію віджета", "Закрепить позицию виджета"),
        ["WidgetOpacityLabel"] = ("Widget opacity:", "Прозорість віджета:", "Прозрачность виджета:"),
        ["ResetWidgetBtn"] = ("Reset widget position", "Скинути позицію віджета", "Сбросить позицию виджета"),

        // History & System Page
        ["SystemTitle"] = ("History, System & Simulator", "Історія відключень, система та симулятор", "История отключений, система и симулятор"),
        ["SystemHeader"] = ("GENERAL & USB SETTINGS", "ЗАГАЛЬНІ НАЛАШТУВАННЯ ТА USB", "ОБЩИЕ НАСТРОЙКИ И USB"),
        ["LanguageLabel"] = ("Interface language:", "Мова інтерфейсу:", "Язык интерфейса:"),
        ["LangAuto"] = ("System default", "Системна (авто)", "Системный (авто)"),
        ["ChkAutostart"] = ("Start with Windows", "Запускати разом із Windows", "Запускать вместе с Windows"),
        ["ChkStartMin"] = ("Start minimized", "Запускати згорнутим", "Запускать свёрнутым"),
        ["ChkCloseToTray"] = ("Minimize to background on window close", "Згортати у фон при закритті вікна", "Сворачивать в фон при закрытии окна"),
        ["PollLabel"] = ("Polling interval:", "Інтервал опитування:", "Интервал опроса:"),
        ["SecUnit"] = ("sec", "сек", "сек"),
        ["CapWhLabel"] = ("Nominal capacity (Wh):", "Номінальна ємність (Wh):", "Номинальная ёмкость (Wh):"),
        ["SimHeader"] = ("TELEMETRY SIMULATOR", "СИМУЛЯТОР ТЕЛЕМЕТРІЇ", "СИМУЛЯТОР ТЕЛЕМЕТРИИ"),
        ["ChkSim"] = ("Enable telemetry simulation (test alerts, icons, and power rules safely)",
                      "Увімкнути симуляцію телеметрії (безпечна перевірка сповіщень і правил)",
                      "Включить симуляцию телеметрии (безопасная проверка уведомлений и правил)"),
        ["SimOnGrid"] = ("AC grid connected", "Мережа 220V підключена", "Сеть 220V подключена"),
        ["SimCharging"] = ("Charging", "Заряджається", "Заряжается"),
        ["SimCharge"] = ("Battery charge (%):", "Заряд батареї (%):", "Заряд батареи (%):"),
        ["SimVolt"] = ("Grid voltage (V):", "Напруга мережі (V):", "Напряжение сети (V):"),
        ["SimWatts"] = ("Output power:", "Вихідна потужність:", "Выходная мощность:"),
        ["OutagesHeader"] = ("POWER OUTAGE HISTORY", "ЖУРНАЛ ВІДКЛЮЧЕНЬ МЕРЕЖІ", "ЖУРНАЛ ОТКЛЮЧЕНИЙ СЕТИ"),
        ["ClearOutagesBtn"] = ("Clear history", "Очистити журнал", "Очистить журнал"),
        ["ColStart"] = ("Started", "Початок", "Начало"),
        ["ColDuration"] = ("Duration", "Тривалість", "Длительность"),
        ["ColCharge"] = ("Charge", "Заряд", "Заряд"),
        ["ColPeak"] = ("Peak (W)", "Пік (W)", "Пик (W)"),
        ["ColVoltBefore"] = ("Grid before", "Напруга до", "Напряжение до"),
        ["ColNotes"] = ("Notes", "Нотатка", "Заметка"),

        // Widget & Context Menu
        ["WidgetIn"] = ("Input", "Вхід", "Вход"),
        ["WidgetOut"] = ("Output", "Вихід", "Выход"),
        ["WidgetGrid"] = ("Grid", "Мережа", "Сеть"),
        ["WidgetNoGrid"] = ("No grid", "Немає мережі", "Нет сети"),
        ["WidgetPortsHeader"] = ("OUTPUTS BY PORT", "ВИХОДИ ПО ПОРТАХ", "ВЫХОДЫ ПО ПОРТАМ"),
        ["MenuOpen"] = ("Open UpsDeck", "Відкрити UpsDeck", "Открыть UpsDeck"),
        ["MenuWidgetCompact"] = ("Widget: Compact", "Віджет: Компактний", "Виджет: Компактный"),
        ["MenuWidgetExtended"] = ("Widget: Extended", "Віджет: Розширений", "Виджет: Расширенный"),
        ["MenuWidgetHide"] = ("Hide widget", "Сховати віджет", "Скрыть виджет"),
        ["MenuSettings"] = ("Settings", "Налаштування", "Настройки"),
        ["MenuExit"] = ("Exit", "Вихід", "Выход"),

        // Notification Runtime Texts
        ["OsdTagMinimal"] = ("UPSDECK • SILENT", "UPSDECK • ТИХЕ", "UPSDECK • ТИХОЕ"),
        ["OsdTagStandard"] = ("UPSDECK", "UPSDECK", "UPSDECK"),
        ["OsdTagOverlay"] = ("UPSDECK • OVERLAY", "UPSDECK • ОВЕРЛЕЙ", "UPSDECK • ОВЕРЛЕЙ"),
        ["OsdTagCritical"] = ("⚠ CRITICAL ALERT", "⚠ КРИТИЧНА ТРИВОГА", "⚠ КРИТИЧЕСКАЯ ТРЕВОГА"),
        ["NotifPowerLostTitle"] = ("Grid power lost — running on battery", "Зникла мережа — перехід на батарею", "Пропала сеть — переход на батарею"),
        ["NotifPowerRestoredTitle"] = ("Grid power restored", "Електроживлення відновлено", "Питание сети восстановлено"),
        ["NotifBattDropTitle"] = ("Battery dropped to {0}%", "Заряд знизився до {0}%", "Заряд снизился до {0}%"),
        ["NotifFullChargeTitle"] = ("Battery charged to {0}%", "Батарею заряджено до {0}%", "Батарея заряжена до {0}%"),
        ["NotifLowVoltTitle"] = ("Low grid voltage detected", "Низька напруга в мережі", "Низкое напряжение в сети"),
        ["NotifHighVoltTitle"] = ("High grid voltage detected", "Підвищена напруга в мережі", "Повышенное напряжение в сети"),
        ["CritWinTitle"] = ("CRITICAL BATTERY LEVEL", "КРИТИЧНИЙ РІВЕНЬ ЗАРЯДУ", "КРИТИЧЕСКИЙ УРОВЕНЬ ЗАРЯДА"),
        ["CritWinCancel"] = ("Cancel", "Скасувати", "Отменить"),
        ["CritWinSnooze"] = ("Snooze (10 min)", "Відкласти (10 хв)", "Отложить (10 мин)"),
        ["CritWinNow"] = ("Now", "Зараз", "Сейчас"),

        // Startup Priority & Manual Energy Saver
        ["StartupModeLabel"] = ("Startup priority:", "Автозапуск і пріоритет:", "Автозапуск и приоритет:"),
        ["StartupDisabled"] = ("Disabled", "Вимкнено", "Отключено"),
        ["StartupNormal"] = ("Normal (Registry)", "Звичайний (Реєстр)", "Обычный (Реестр)"),
        ["StartupHigh"] = ("High priority (Task Scheduler)", "Високий пріоритет (Планувальник)", "Высокий приоритет (Планировщик)"),
        ["StartupStatusDisabled"] = ("Autostart disabled", "Автозапуск вимкнено", "Автозапуск отключён"),
        ["StartupStatusNormal"] = ("Standard logon startup active", "Активний звичайний автозапуск", "Активен обычный автозапуск"),
        ["StartupStatusHigh"] = ("High-priority Task Scheduler logon active", "Активний запуск із високим пріоритетом", "Активен запуск с высоким приоритетом"),
        ["StartupUacCancelled"] = ("UAC confirmation cancelled", "Підтвердження UAC скасовано", "Подтверждение UAC отменено"),

        ["OutageStartedOnBattery"] = ("Started on battery", "Запуск на батареї", "Запуск от батареи"),
        ["NotifStartedOnBatteryTitle"] = ("Started on battery", "Запуск від батареї", "Запуск от батареи"),

        ["EnergySaverOn"] = ("🍃 Eco Mode: On", "🍃 Економія: Увімк.", "🍃 Экономия: Вкл."),
        ["EnergySaverOff"] = ("⚡ Eco Mode: Off", "⚡ Економія: Вимк.", "⚡ Экономия: Выкл."),
        ["EnergySaverManualSuffix"] = (" (manual)", " (ручний)", " (ручной)"),
        ["MenuEnergySaverOn"] = ("🍃 Energy Saver: On", "🍃 Енергозбереження: Увімк.", "🍃 Энергосбережение: Вкл."),
        ["MenuEnergySaverOff"] = ("⚡ Energy Saver: Off", "⚡ Енергозбереження: Вимк.", "⚡ Энергосбережение: Выкл."),
        ["MenuEnergySaverAuto"] = ("↻ Automatic mode", "↻ Автоматичний режим", "↻ Автоматический режим"),
        ["WidgetEcoTooltip"] = ("Toggle power profile", "Перемкнути профіль живлення", "Переключить профиль питания"),

        // Power Profiles & Dynamic % Rules (concise, clean product terminology)
        ["ProfNormal"] = ("Normal", "Звичайний", "Обычный"),
        ["ProfLowEco"] = ("Light Eco", "Легка економія", "Лёгкая экономия"),
        ["ProfMediumEco"] = ("Balanced Eco", "Середня економія", "Средняя экономия"),
        ["ProfMaxEco"] = ("Maximum Eco", "Максимальна економія", "Максимальная экономия"),
        ["ProfShortNormal"] = ("Normal", "Звичайний", "Обычный"),
        ["ProfShortLowEco"] = ("Light", "Легка", "Лёгкая"),
        ["ProfShortMediumEco"] = ("Balanced", "Середня", "Средняя"),
        ["ProfShortMaxEco"] = ("Maximum", "Максимум", "Максимум"),

        ["ProfilesHeader"] = ("POWER PROFILES", "ПРОФІЛІ ЕНЕРГОСПОЖИВАННЯ", "ПРОФИЛИ ЭНЕРГОПОТРЕБЛЕНИЯ"),
        ["ProfilesSub"] = ("Configure power plan, Windows Energy Saver, CPU boost, refresh rate, brightness, and Wallpaper Engine per profile.",
                           "Параметри плану живлення, енергозбереження Windows, турбо-бусту, частоти екрана, яскравості та Wallpaper Engine.",
                           "Параметры плана питания, энергосбережения Windows, турбо-буста, частоты экрана, яркости и Wallpaper Engine."),
        ["EditProfileLabel"] = ("Profile:", "Профіль:", "Профиль:"),
        ["ApplyProfileNowBtn"] = ("Apply", "Застосувати", "Применить"),
        ["ProfilePlanLabel"] = ("Windows power plan:", "Схема живлення Windows:", "Схема питания Windows:"),
        ["ChkWinEnergySaver"] = ("Windows Energy Saver", "Енергозбереження Windows", "Энергосбережение Windows"),
        ["ChkDisableTransp"] = ("Disable Windows transparency", "Вимкнути прозорість Windows", "Отключить прозрачность Windows"),
        ["CpuBoostLabel"] = ("CPU boost mode:", "Турбо-буст процесора:", "Турбо-буст процессора:"),
        ["CpuBoostNoChange"] = ("Unchanged", "Не змінювати", "Не менять"),
        ["CpuBoostAggressive"] = ("Aggressive", "Агресивний", "Агрессивный"),
        ["CpuBoostEfficient"] = ("Efficient", "Ефективний", "Эффективный"),
        ["CpuBoostDisabled"] = ("Disabled", "Вимкнено", "Отключён"),
        ["MaxCpuLabel"] = ("Max processor state (%):", "Макс. стан процесора (%):", "Макс. состояние процессора (%):"),
        ["RefreshRateLabel"] = ("Refresh rate:", "Частота оновлення:", "Частота обновления:"),
        ["RefreshRateKeep"] = ("Unchanged", "Не змінювати", "Не менять"),
        ["ProfileBrightLabel"] = ("Monitor brightness:", "Яскравість монітора:", "Яркость монитора:"),
        ["WallpaperActionLabel"] = ("Wallpaper Engine:", "Wallpaper Engine:", "Wallpaper Engine:"),
        ["WpNoChange"] = ("Unchanged", "Не змінювати", "Не менять"),
        ["WpPlay"] = ("Play", "Відтворити", "Воспроизвести"),
        ["WpPause"] = ("Pause", "Пауза", "Пауза"),
        ["WpStop"] = ("Stop", "Зупинити", "Остановить"),

        ["WallpaperHeader"] = ("WALLPAPER ENGINE", "WALLPAPER ENGINE", "WALLPAPER ENGINE"),
        ["ChkWallpaperEnable"] = ("Control Wallpaper Engine from power profiles", "Керувати Wallpaper Engine через профілі", "Управлять Wallpaper Engine через профили"),
        ["WallpaperPathLabel"] = ("Executable path:", "Шлях до програми:", "Путь к программе:"),

        ["DynRulesHeader"] = ("DYNAMIC PROFILE SWITCHING", "ДИНАМІЧНА ЗМІНА ПРОФІЛЮ", "ДИНАМИЧЕСКАЯ СМЕНА ПРОФИЛЯ"),
        ["DynRulesSub"] = ("Switch power profile automatically as battery charge drops.",
                           "Автоматична зміна профілю при зниженні заряду батареї.",
                           "Автоматическая смена профиля при снижении заряда батареи."),
        ["ChkUseDynRules"] = ("Enable automatic switching by battery %", "Увімкнути перемикання за відсотком заряду", "Включить переключение по проценту заряда"),
        ["AddDynRuleBtn"] = ("+ Add step", "+ Додати крок", "+ Добавить шаг"),
        ["MenuProfileSub"] = ("⚡ Power profile", "⚡ Профіль живлення", "⚡ Профиль питания"),
        ["NotifProfileSwitched"] = ("Power profile: {0}", "Профіль живлення: {0}", "Профиль питания: {0}"),

        // Telemetry Sources, LAN Bridge, NUT, EcoFlow Cloud & Driver Diagnostics
        ["ConnHeader"] = ("CONNECTION & DATA SOURCE", "ПІДКЛЮЧЕННЯ ТА ДЖЕРЕЛО ДАНИХ", "ПОДКЛЮЧЕНИЕ И ИСТОЧНИК ДАННЫХ"),
        ["ConnSourceLabel"] = ("Telemetry source:", "Джерело телеметрії:", "Источник телеметрии:"),
        ["SrcAutoUsb"] = ("Auto USB (EcoFlow + Windows HID UPS)", "Авто USB (EcoFlow + Windows HID ДБЖ)", "Авто USB (EcoFlow + Windows HID ИБП)"),
        ["SrcEcoFlowUsb"] = ("EcoFlow USB (WinUSB + COM)", "EcoFlow USB (WinUSB + COM)", "EcoFlow USB (WinUSB + COM)"),
        ["SrcWinHidUps"] = ("Windows HID UPS / Battery", "Стандартний Windows HID ДБЖ / Батарея", "Стандартный Windows HID ИБП / Батарея"),
        ["SrcLanClient"] = ("Local Wi-Fi / LAN Bridge (Client)", "Локальна мережа Wi-Fi / LAN (Клієнт)", "Локальная сеть Wi-Fi / LAN (Клиент)"),
        ["SrcNut"] = ("NUT Server (upsd : 3493)", "NUT Сервер (upsd : 3493)", "NUT Сервер (upsd : 3493)"),
        ["SrcCloud"] = ("EcoFlow Cloud API (Wi-Fi)", "EcoFlow Cloud API (Wi-Fi)", "EcoFlow Cloud API (Wi-Fi)"),

        ["LanClientHostLabel"] = ("Host IP / Name:", "IP або ім'я хоста:", "IP или имя хоста:"),
        ["LanClientPortLabel"] = ("Port:", "Порт:", "Порт:"),
        ["BtnDiscoverLan"] = ("🔍 Discover LAN", "🔍 Пошук у LAN", "🔍 Поиск в LAN"),
        ["LanDiscovering"] = ("Scanning local network...", "Пошук у локальній мережі...", "Поиск в локальной сети..."),
        ["LanNoneFound"] = ("No UpsDeck hosts found on LAN", "Хости UpsDeck у локальній мережі не знайдено", "Хосты UpsDeck в локальной сети не найдены"),
        ["LanFoundCount"] = ("Found {0} host(s) — click to connect", "Знайдено хостів: {0} — натисніть для вибору", "Найдено хостов: {0} — нажмите для выбора"),
        ["LanHostNotConfigured"] = ("Enter host IP or click Discover LAN", "Вкажіть IP хоста або натисніть Пошук у LAN", "Укажите IP хоста или нажмите Поиск в LAN"),

        ["ChkLanServer"] = ("Share telemetry over local Wi-Fi / LAN (Host mode)", "Транслювати телеметрію у локальній Wi-Fi / LAN (Режим хоста)", "Транслировать телеметрию по локальной Wi-Fi / LAN (Режим хоста)"),
        ["LanServerPortLabel"] = ("Host TCP port:", "TCP-порт хоста:", "TCP-порт хоста:"),
        ["LanServerActiveInfo"] = ("Host active at {0}:{1} (UDP auto-discovery on)", "Хост активний: {0}:{1} (автопошук UDP увімкнено)", "Хост активен: {0}:{1} (автопоиск UDP включён)"),

        ["NutHostLabel"] = ("NUT server IP:", "IP сервера NUT:", "IP сервера NUT:"),
        ["NutPortLabel"] = ("Port:", "Порт:", "Порт:"),
        ["NutUpsLabel"] = ("UPS name (optional):", "Ім'я ДБЖ (опціонально):", "Имя ИБП (опционально):"),
        ["NutAutoHint"] = ("Leave blank to auto-detect first UPS", "Залиште порожнім для автовизначення", "Оставьте пустым для автоопределения"),

        ["CloudRegionLabel"] = ("API region:", "Регіон API:", "Регион API:"),
        ["CloudRegionEu"] = ("Europe / Global (api-e.ecoflow.com)", "Європа / Глобальний (api-e.ecoflow.com)", "Европа / Глобальный (api-e.ecoflow.com)"),
        ["CloudRegionUs"] = ("Americas (api-a.ecoflow.com)", "Америка (api-a.ecoflow.com)", "Америка (api-a.ecoflow.com)"),
        ["CloudAkLabel"] = ("Access Key:", "Access Key:", "Access Key:"),
        ["CloudSkLabel"] = ("Secret Key:", "Secret Key:", "Secret Key:"),
        ["CloudSnLabel"] = ("Device Serial (SN):", "Серійний номер (SN):", "Серийный номер (SN):"),
        ["CloudDevHint"] = ("Get free API keys at developer.ecoflow.com", "Безкоштовні ключі API: developer.ecoflow.com", "Бесплатные ключи API: developer.ecoflow.com"),
        ["CloudKeysMissing"] = ("Enter Access Key, Secret Key and Device SN", "Вкажіть Access Key, Secret Key та серійний номер", "Укажите Access Key, Secret Key и серийный номер"),

        ["NoHidBatteryFound"] = ("No Windows HID UPS / battery detected", "Стандартний Windows HID ДБЖ не знайдено", "Стандартный Windows HID ИБП не найден"),
        ["ConnectedWinHid"] = ("Connected (Windows HID UPS)", "Підключено (Windows HID ДБЖ)", "Подключено (Windows HID ИБП)"),
        ["NoUsbDeviceFound"] = ("No USB UPS / station detected", "USB ДБЖ або станцію не знайдено", "USB ИБП или станция не найдена"),
        ["SimModeActive"] = ("Simulation mode", "Режим симуляції", "Режим симуляции"),

        ["DriverWarnTitle"] = ("EcoFlow USB HID interface (MI_00) requires WinUSB driver", "Інтерфейс EcoFlow USB HID (MI_00) потребує драйвер WinUSB", "Интерфейс EcoFlow USB HID (MI_00) требует драйвер WinUSB"),
        ["DriverWarnBody"] = ("Power/voltage telemetry over COM works, but battery % is unavailable (Windows Code 10). Install WinUSB on 'EF-UPS-RIVER 3 Plus (Interface 0)' via Zadig or EcoFlow Power Manager.",
                            "Потужність і напруга по COM зчитуються, але % заряду недоступний (Код 10 Windows). Встановіть WinUSB для 'EF-UPS-RIVER 3 Plus (Interface 0)' через Zadig або EcoFlow Power Manager.",
                            "Мощность и напряжение по COM считываются, но % заряда недоступен (Код 10 Windows). Установите WinUSB для 'EF-UPS-RIVER 3 Plus (Interface 0)' через Zadig или EcoFlow Power Manager."),
        ["BtnOpenZadig"] = ("Open Zadig guide", "Відкрити Zadig", "Открыть Zadig"),

        ["BtnCreateShortcut"] = ("Create Desktop Shortcut", "Створити ярлик на робочому столі", "Создать ярлык на рабочем столе"),
        ["ShortcutCreated"] = ("Desktop shortcut created", "Ярлик створено на робочому столі", "Ярлык создан на рабочем столе"),
        ["ShortcutFailed"] = ("Shortcut error: {0}", "Помилка ярлика: {0}", "Ошибка ярлыка: {0}"),

        // Voltage Protection, Anti-Spam & Smooth Brightness (v1.1.0)
        ["VoltProtection"] = ("VOLTAGE PROTECTION", "ЗАХИСТ НАПРУГИ", "ЗАЩИТА НАПРЯЖЕНИЯ"),
        ["VoltProtectionShort"] = ("🛡 Protection", "🛡 Захист", "🛡 Защита"),
        ["SimVoltProt"] = ("Voltage protection (show V on battery)", "Захист напруги (показ V на батареї)", "Защита напряжения (показ V на батарее)"),

        ["AntiSpamHeader"] = ("ANTI-SPAM & GRID STABILIZATION", "АНТИСПАМ ТА СТАБІЛІЗАЦІЯ МЕРЕЖІ", "АНТИСПАМ И СТАБИЛИЗАЦИЯ СЕТИ"),
        ["AntiSpamSub"] = ("Prevents profile and brightness flickering during unstable grid voltage.",
                           "Запобігає постійному перемиканню профілів і яскравості при стрибках напруги.",
                           "Предотвращает постоянное переключение профилей и яркости при скачках напряжения."),
        ["ChkAntiSpam"] = ("Enable anti-spam protection on grid transitions", "Увімкнути антиспам при переходах мережа ↔ батарея", "Включить антиспам при переходах сеть ↔ батарея"),
        ["AntiSpamEntryLabel"] = ("Battery entry delay (sec):", "Затримка входу на батарею (сек):", "Задержка входа на батарею (сек):"),
        ["AntiSpamStableLabel"] = ("Grid stability hold (sec):", "Стабілізація мережі перед виходом (сек):", "Стабилизация сети перед выходом (сек):"),
        ["AntiSpamChargeLabel"] = ("Charge recovery delta (+%):", "Поріг заряду для виходу (+%):", "Порог заряда для выхода (+%):"),
        ["AntiSpamChargeHint"] = ("0% = timer only. Auto-bypassed at 99–100% or in Bypass mode so it never gets stuck.",
                                  "0% = лише таймер. При 99–100% або в режимі байпасу спрацьовує таймер, щоб не зависало.",
                                  "0% = только таймер. При 99–100% или в режиме байпаса срабатывает таймер, чтобы не зависало."),
        ["AntiSpamEntryHold"] = ("⏳ Battery in {0}s", "⏳ Батарея через {0}с", "⏳ Батарея через {0}с"),
        ["AntiSpamUnstableV"] = ("⏳ Unstable {0:F0}V", "⏳ Нестабільно {0:F0}V", "⏳ Нестабильно {0:F0}V"),
        ["AntiSpamHoldBoth"] = ("⏳ {0}s • ≥{1}%", "⏳ {0}с • ≥{1}%", "⏳ {0}с • ≥{1}%"),
        ["AntiSpamHoldCharge"] = ("⏳ Waiting ≥{0}%", "⏳ Очікування ≥{0}%", "⏳ Ожидание ≥{0}%"),
        ["AntiSpamHoldTime"] = ("⏳ Grid stable: {0}s", "⏳ Стабілізація: {0}с", "⏳ Стабилизация: {0}с"),

        ["BrightFadeLabel"] = ("Smooth transition:", "Плавний перехід:", "Плавный переход:"),
        ["InstantLabel"] = ("Instant", "Миттєво", "Мгновенно"),
    };
}
