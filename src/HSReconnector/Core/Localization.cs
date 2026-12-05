namespace HSReconnector.Core;

/// <summary>UI language. English is the default; switchable live from the settings window.</summary>
public enum AppLanguage
{
    English,
    Russian
}

/// <summary>
/// All user-facing strings in one place. English default; Russian selected via
/// settings (Language="ru"). Applied live: the tray menu re-labels itself, the settings
/// window relabels, and the overlay picks new texts on the next 2 s poll.
/// </summary>
public static class Localization
{
    public static AppLanguage Current { get; private set; } = AppLanguage.English;

    public static void Set(AppLanguage language) => Current = language;

    public static AppLanguage Parse(string? code) =>
        string.Equals(code, "ru", StringComparison.OrdinalIgnoreCase) ? AppLanguage.Russian : AppLanguage.English;

    public static string ToCode(AppLanguage language) => language == AppLanguage.Russian ? "ru" : "en";

    private static string L(string en, string ru) => Current == AppLanguage.Russian ? ru : en;

    // --- tray ---
    public static string TrayReconnectNow => L("Reconnect now", "Реконнект сейчас");
    public static string TraySettings => L("Settings", "Настройки");
    public static string TrayOpenGameLog => L("Open game log", "Открыть лог игры");
    public static string TrayExit => L("Exit", "Выход");

    public static string TrayTooltipWaiting => L("HSReconnector — waiting for a game", "HSReconnector — ожидание игры");
    public static string TrayTooltipReconnecting =>
        L("HSReconnector — waiting for the client to reconnect", "HSReconnector — ожидание переподключения");
    public static string TrayTooltipServer(string endpoint) =>
        L($"HSReconnector — server {endpoint}", $"HSReconnector — сервер {endpoint}");

    // --- balloons / popups ---
    public static string BalloonNoServer => L("Match server not found", "Матч-сервер не найден");
    public static string BalloonNoAdmin =>
        L("Could not reset the connection (administrator rights missing)", "Не удалось перезапустить соединение (нет прав администратора)");
    public static string BalloonGameLogNotFound => L("Game log not found yet", "Лог игры пока не найден");
    public static string AlreadyRunning => L("HSReconnector is already running", "Приложение уже запущено");

    // --- overlay ---
    public static string OverlayReady => L("⟳ RECONNECT", "⟳ РЕКОННЕКТ");
    public static string OverlayDisconnected => L("DISCONNECTED…", "ОТКЛЮЧЕНО…");

    // --- settings window ---
    public static string UiLanguage => L("Language", "Язык");
    public static string UiHsPath => L("Hearthstone install path:", "Путь установки Hearthstone:");
    public static string UiServer => L("Match server:", "Игровой сервер:");
    public static string UiMode => L("Scene:", "Режим:");
    public static string UiConnection => L("Connection:", "Соединение:");
    public static string UiHotkey => L("Reconnect hotkey", "Горячая клавиша реконнекта");
    public static string UiApply => L("Apply", "Применить");
    public static string UiHotkeyTaken => L("Combination already taken", "Комбинация занята");
    public static string UiOverlayToggle => L("Overlay button", "Оверлей-кнопка");
    public static string UiFallbackToggle =>
        L("Emergency mode (cut the newest connection when the server address is unknown)",
            "Аварийный режим (резать последнее соединение, если адрес неизвестен)");
    public static string UiFallbackHint =>
        L("When the match-server address is missing from the logs, the newest Hearthstone TCP connection is cut instead (ports 443/80/1119 for Battle.net/web are always excluded). Enable only if the normal reconnect fails.",
            "Если адрес матч-сервера не найден в логах, будет разорвано самое свежее TCP-соединение Hearthstone (кроме портов 443/80/1119). Включайте, только если обычный реконнект не срабатывает.");
    public static string UiAutoStart => L("Autostart with Windows", "Автозапуск с Windows");
    public static string UiHsDirectory => L("Watch another game folder", "Следить за другой папкой игры");
    public static string UiBrowse => L("Browse…", "Обзор…");
    public static string UiReset => L("Reset", "Сбросить");
    public static string UiResetOverlayPosition => L("Reset overlay position", "Сбросить позицию оверлея");
    public static string UiOpenAppLogs => L("Open app logs", "Открыть логи приложения");
    public static string UiEventLog => L("Event log", "Журнал событий");
    public static string UiHsNotFound => L("not found", "не найдена");
    public static string UiDotError => L("last reconnect failed — see the event log", "ошибка последнего реконнекта — смотри журнал");
    public static string UiDotReady => L("in a match — reconnect available", "в игре — реконнект доступен");
    public static string UiDotEndpoint => L("server address captured, waiting for a match", "адрес сервера получен, ждём матч");
    public static string UiDotIdle => L("game not found", "игра не найдена");
    public static string UiPickFolder =>
        L("Pick the Hearthstone install folder (it must contain a \"Logs\" subfolder)",
            "Выберите папку установки Hearthstone (с подпапкой Logs)");
    public static string UiInvalidFolder =>
        L("The selected folder has no \"Logs\" subfolder. Pick the Hearthstone install root.",
            "В выбранной папке нет подпапки «Logs». Укажите корневую папку установки Hearthstone.");

    // --- update check ---
    public static string UiVersion => L("Version", "Версия");
    public static string UiCheckNow => L("Check now", "Проверить сейчас");
    public static string UiUpToDate => L("You are on the latest version.", "У вас последняя версия.");
    public static string UiUpdateAvailable(Version latest) =>
        L($"New version available: {latest}", $"Доступна новая версия: {latest}");
    public static string UiOpenRelease => L("Open release page", "Открыть страницу релиза");
    public static string UiCheckFailed => L("Update check failed (network).", "Не удалось проверить обновления (сеть).");
    public static string UiChecking => L("Checking…", "Проверяю…");
    public static string BalloonUpdateTitle => L("HSReconnector update", "Обновление HSReconnector");
    public static string BalloonUpdateBody =>
        L("Click to open the release page.", "Нажмите, чтобы открыть страницу релиза.");
}
