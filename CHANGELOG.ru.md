# Что изменилось

[English](CHANGELOG.md)

## 0.3.6 Preview

- **Исправление P0-ошибки «Отказано в доступе» при возврате (Restore), повтор проверки визуального стиля, запуск `ThemeWatcher` только для XP и атомарная запись логов (`DesktopController.cs`, `DesktopBackend.cs`, `WinMimLog.cs`, `winmim-shell-behavior.wh.cpp` `0.11.0`):**
  - **Устранена P0-ошибка `«Отказано в доступе.»` (`Win32Exception`, `NativeErrorCode=5`), блокировавшая возврат и в Windows 7, и в Windows XP (`DesktopController.cs`):** по живым логам `0.3.5` с ВМ (`winmim-2026-12-23.log`) установлено, что отправка `WM_USER + 436` (`0x05B4`) окну `Shell_TrayWnd` переводила `explorer.exe` в состояние асинхронного завершения в ядре (где `OpenProcess` возвращает `ERROR_ACCESS_DENIED (5)`) и отключала `AutoRestartShell`, а фильтр `catch (Win32Exception) when (process.HasExited)` повторно вызывал `HasExited` и выбрасывал `Win32Exception(5)` наружу, обрывая откат до остановки Windhawk. Удалён `WM_USER + 436`, добавлен безопасный `TryGetHasExited()`, проверки `SessionId` и пути процесса выполняются без `OpenProcess`, убраны все фильтры `when (process.HasExited)`, а `ERROR_ACCESS_DENIED` на завершающемся или недоступном процессе корректно обрабатывается.
  - **Исправлена гонка `«Windows не сохранила выбранный стиль»` при возврате XP (`DesktopBackend.cs`):** после `SetSystemVisualStyle` (`uxtheme #65`) проверка `Read(change)` теперь ждёт фиксации стиля до 2 с (10 × 200 мс) и при необходимости повторяет вызов один раз.
  - **Убраны лишние запуски `WinMim.exe --sync-xp-theme` в режиме Windows 7 (`winmim-shell-behavior.wh.cpp` `0.11.0`):** поток `ThemeWatcherMain` теперь запускается только при `enableXpStartFooter` (только режим Windows XP).
  - **Защита от склеенных строк в логах при параллельном запуске (`WinMimLog.cs`):** запись открывается с `FileShare.Read` (эксклюзивная блокировка писателей между процессами при свободном чтении) и до 10 повторов по 25 мс. Пакеты **`WinMim-Seven-Pack-0.3.1.zip`** и **`WinMim-XP-Pack-0.2.9.zip`** используются без изменений.

## 0.3.5 Preview

- **Сквозное логирование, исправление SSL/TLS при обновлении, проверка SHA-256 и укрепление отката/переключения (`WinMimLog.cs`, `WinMimHttp.cs`, `AppUpdater.cs`, `PackageCache.cs`, `SevenSetup.cs`, `Classic95Setup.cs`, `DesktopController.cs`, `ShellHost.cs`, `MachineSeven.cs`, `ThemePreparation.cs`, `App.xaml.cs`, `NativeMainForm.cs`, `WinMim.wxs`, `WinMimBundle.wxs`, `winmim-shell-behavior.wh.cpp`, `winmim-seven-taskbar.wh.cpp`):**
  - **Полноценные логи на всех этапах (`WinMimLog.cs`, `App.xaml.cs`, `AeroForge.Cli/Program.cs`, `WinMimBundle.wxs`, `NativeMainForm.cs`):** добавлены потокобезопасные суточные UTF-8 логи (ротация по `5 МиБ`, хранение 14 дней / до 20 файлов) в `%LOCALAPPDATA%\AeroForge\Logs\winmim-*.log` и `%ProgramData%\WinMim\Logs\cli-*.log`, двойная запись при `--uninstall-restore`, логирование установщика WiX Burn (`Prefix="WinMim-Setup"`), явный `/log` при обновлении из приложения, зеркалирование свежих `%TEMP%\WinMim-Setup*.log` в `Logs\Installer`, запись полной цепочки внутренних исключений (`HResult`, `SocketErrorCode`, `NativeErrorCode`, `HttpRequestError`, `StatusCode`), кнопка **Открыть папку логов** во вкладках **О программе** и **Восстановление**, а также `recentLogTail` в JSON диагностики.
  - **Исправление SSL/TLS-ошибки обновления и проверка SHA-256 (`WinMimHttp.cs`, `AppUpdater.cs`, `PackageCache.cs`):** добавлен общий HTTPS-помощник со строгой проверкой сертификатов (без отключения валидации), захватом TLS-диагностики (`Subject`, `Issuer`, сроки действия, статусы цепочки), автоповторами с переходом на `TLS 1.2` и `HTTP/1.1`, понятными локализованными сообщениями (сбитые часы, отсутствующие корневые сертификаты Sectigo, CRL/OCSP, сбой транспорта/DPI) вместо голого `"The SSL connection could not be established, see inner exception."`, а также потоковой проверкой `asset.digest` (SHA-256 из GitHub API) перед запуском скачанного `Setup.exe`. Очистка кэша `AppUpdater.CleanupOldArtifacts` теперь бережёт архивы, совпадающие с хешами в `pack-source.json`.
  - **Укрепление применения, отката, восстановления Explorer и переключения режимов:**
    - В `SevenSetup.ApplyAsync` остановка движка, очистка кэша и откат `shellReceipt` переведены внутрь `host.WithDesktopStoppedAsync(...)`, добавлена защита `previousShellIds` при повторном применении.
    - `DesktopController.EnsureExplorerStartedAsync()` теперь ждёт реального появления `Shell_TrayWnd` (и не запускает повышенный `explorer.exe`), `StopOwnedExplorer()` сначала мягко закрывает оболочку (`WM_USER + 436`) до `Kill()`, цикл `monitor` в `ShellHost` защищён от транзиентных исключений, а `ClearExplorerIconCache()` вынесен в один общий метод.
    - В `SevenSetup.HasRecoveryWork` добавлена проверка `MachineSeven.DefaultProfileId`, при полном откате Windows 7 служба `OpenGlassHost` останавливается и переводится на ручной запуск (`demand`), при подготовке включается обратно (`auto` + `start` одним UAC-запросом), а кнопка ручного отката оформления на вкладке «Восстановление» оборачивает остановку движка в `WithDesktopStoppedAsync`.
    - `Classic95Setup.Check` теперь продолжает проверять зависимости XP даже при активной Windows 7/95, в `NativeMainForm` добавлено корректное переключение `Windows 95 ↔ Windows XP`, повышенный откат `MachineSeven` при возврате XP вынесен из `WithDesktopStoppedAsync` (чтобы UAC показывался при живом Проводнике), перезапуск `StartMenu()` выполняется только при `AutoStart != 0`, а быстрый путь повторного применения XP проверяет `.theme`-файлы и `MachineSeven.IsConfigured(XpProfileId)`.
    - В `--resume-shell` исключён запуск Windhawk по «осиротевшему» `active-profile.json` и добавлено ожидание `Shell_TrayWnd` + `WaitForExplorerAsync`.
    - В `WinMim.wxs` условие `WinMimRestoreOnUninstall` ограничено `REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE`, чтобы `MajorUpgrade` не запускал откат при обновлении.
    - Добавлена очистка вытесненных модулей в `DesktopV2`, убрано кэширование устаревшего экземпляра `SevenSetup` в `NativeMainForm`, добавлен `--profile` в `machine-seven-inspect`.
  - **Нативные исправления оболочки (`winmim-shell-behavior.wh.cpp` `0.10.0`, `winmim-seven-taskbar.wh.cpp` `0.5.0`):** добавлен перехват `TrackPopupMenu` вместе с `TrackPopupMenuEx` и расширено сопоставление русских пунктов (`просмотр задач`, `людей`) для очистки меню панели задач; улучшена контрастность hover-цвета резервной ссылки `Настроить...` (`RGB(0, 84, 180)`) без стирания фона Aero (`InvalidateRect(..., FALSE)`). Пакеты **`WinMim-Seven-Pack-0.3.1.zip`** и **`WinMim-XP-Pack-0.2.9.zip`** используются без изменений.

## 0.3.4 Preview

- **Исправление P0-блокировки `0.3.3`, запуск «в один клик» и визуальная полировка режима Windows 7 (`DesktopProfile.cs`, `DesktopController.cs`, `Transactions.cs`, `NativeMainForm.cs`, `ProfilePlanner.cs`, `tools/own_modules.py`, `winmim-shell-behavior.wh.cpp`, `winmim-seven-taskbar.wh.cpp`):**
  - **Устранён P0 Catch-22 сбой применения `0.3.3` (`DesktopProfile.cs`):** удалена запись `HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer | HideSCAMeetNow` из непривилегированного профиля (вызывала `UnauthorizedAccessException` у обычного пользователя, тогда как запуск от администратора блокируется `EnsureLab()`). Политика `HideSCAMeetNow=1` по-прежнему записывается с повышением прав через `MachineSeven` (`HKLM\...\Policies\Explorer`), а ключ `HKCU` сохранён в allowlist только для отката журналов `0.3.3`.
  - **Подробный вывод причины ошибки (`Transactions.cs`, `NativeMainForm.cs`):** `ApplyException` и диалог ошибки теперь показывают исходную причину сбоя вместо общего текста `RolledBack`.
  - **Интерфейс «Выбрать тему → Применить» в один клик (`NativeMainForm.cs`, `ThemePreparation.cs`, `ru.json`, `en.json`):** главный экран упрощён до аккуратного ряда из 5 кнопок (убраны лишние кнопки `Подготовить тему` / `Проверить требования` и строка настроек в обычном режиме). Кнопка **Применить** сама откатывает конфликтующее оформление WinMim, подготавливает недостающие компоненты и пакет ресурсов и сразу включает выбранную тему. Добавлен текст статуса `NativeMainForm.OneClickAlreadyActive` для уже активного оформления.
  - **Восстановлено контекстное меню панели задач (`winmim-shell-behavior.wh.cpp` `0.9.0`):** удалён хук `LoadMenuW`, преждевременно менявший ресурс меню `205` в `explorer.exe` (из-за него Windows 10 `19045` не показывала меню по ПКМ на панели задач); очистка перенесена в `TrackPopupMenuEx` (переименование пункта `413` по позиции в обход фильтра `eradicate-immersive-menus`), а также добавлен вызов `SHOpenWithDialog` внутри процесса `explorer.exe` для несвязанных обычных файлов.
  - **Исправлены миниатюры (красная полоса `×` и артефакт границы) и добавлена ссылка «Настроить...» в трее (`winmim-seven-taskbar.wh.cpp` `0.4.0`):** добавлен перехват `OpenThemeDataEx` (вместе с `OpenThemeData`/`OpenThemeDataForDpi`) для подавления `TaskbandExtendedUI part=12` на одиночных и групповых миниатюрах; убран `WS_THICKFRAME` с layered-окна `TaskListThumbnailWnd` (устраняет артефакт у границы); сохранена скруглённая стеклянная рамка `NotifyIconOverflowWindow` и добавлена локализованная кликабельная ссылка `Настроить...` / `Customize...` в нижней Aero-области (открывает «Значки области уведомлений»), если `aero-tray` не создал дочерний `SysLink`; добавлен фикс `DTT_COMPOSITED` в `DrawThemeTextEx`.
  - **Обратимое отключение XP-панели `ClassicExplorer` в режиме Windows 7 (`DesktopProfile.cs`, `DesktopController.cs`):** добавлены журнальные записи `Flags=1` в `HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings` для `{553891B7-A0D5-4526-BE18-D3CE461D6310}` и `{449D0D6E-2412-4E61-B68F-1CB625CD9E52}` с допуском к изменениям во время работы при откате (режим XP не затронут).
  - **Явные настройки модулей Windows 7 (`tools/own_modules.py`, `ProfilePlanner.cs`):** `own_modules.py` теперь перезаписывает ключи настроек профиля явно; выставлены `win7-legacy-applet-restorer.inlinePersonalizationNavigation=1`, `settings-to-control-panel.RedirectDisplayPages=1` (динамически `0` только при внешнем `displayProvider`), `win7-open-with-dialog.darkMode=light`, а в `winmim-seven-taskbar` передаётся `uiLanguage`. Пакеты **`WinMim-Seven-Pack-0.3.1.zip`** и **`WinMim-XP-Pack-0.2.9.zip`** используются без изменений.

## 0.3.3 Preview

- **Исправления по отчёту тестирования Windows 7 Aero в живой ВМ (`winmim-seven-taskbar.wh.cpp`, `ProfilePlanner.cs`, `DesktopProfile.cs`, `MachineSeven.cs`, `App.xaml.cs`, `NativeMainForm.cs`):**
  - **Устранён критический блокер P0 на Windows 10 (`tools/own_modules.py`, `content/catalog.json`, `ProfilePlanner.cs`):** модуль `control-panel-revival` (требует Windows 11 23H2+ `build >= 22631` и завершается с `FALSE` в `Wh_ModInit` на Windows 10 `19045`, блокируя `WaitForExplorerAsync`) удалён из профиля `seven`, а в `ProfilePlanner.Build` добавлена защитная проверка номера сборки Windows.
  - **Исправлена растянутая красная полоса с `×` на миниатюрах панели задач и добавлены стеклянные рамки (`winmim-seven-taskbar.wh.cpp` `0.2.0`):** перехвачены `OpenThemeData*` / `CloseThemeData` / `DrawThemeBackground*` для подавления `TaskbandExtendedUI` `part 12` (в `W7Aero-Redstone\style.msstyles` там находится спрайт красной кнопки закрытия вместо тени Win10), а окнам `TaskListThumbnailWnd` и `NotifyIconOverflowWindow` добавлены `WS_THICKFRAME` + `DWMNCRP_ENABLED` с `HTBORDER`.
  - **Убрано всплывающее окно `Mod tasks in progress - Windhawk` (`ProfilePlanner.cs`):** добавлен `Data/settings.ini` (`HideTrayIcon=1`, `DisableUpdateCheck=1`, `DontAutoShowToolkit=1`, `DisableToolkitHotkey=1`, `ModTasksDialogDelay=2147483647`), чтобы первый запуск `SndVol.exe` или `OpenWith.exe` не показывал техническое окно Windhawk.
  - **Ускорен вход в систему (`--resume-shell`, `App.xaml.cs`, `DesktopProfile.cs`):** включён обратимый `Open-Shell AutoStart=1`, обнулена задержка `Explorer\Serialize\StartupDelayInMSec=0`, а `--resume-shell` запускает `StartMenu.exe` мгновенно до ожидания движка Windhawk.
  - **Чистый Проводник Windows 7, область скрытых значков, Meet Now, курсоры и подсказка UI (`DesktopProfile.cs`, `MachineSeven.cs`, `XpDesktopResources.cs`, `DesktopController.cs`, `NativeMainForm.cs`):** задан `LaunchTo=1` («Компьютер» вместо «Быстрый доступ»), отключены лишняя панель и вторая строка состояния `ClassicExplorer` (`NoInitialToolbar=1`, `ShowedToolbar=1`, `ShowStatusBar=0`, `ReplaceFileUI=0`), явно зафиксированы настройки `aerexplorer` (`noribbon=1`), для `aero-tray` заданы `composition=aero` и локализация RU/EN, скрыта иконка «Провести собрание» (`HideSCAMeetNow=1`), имя схемы курсоров обновлено на `"Windows Aero"`, а в UI WinMim после готовности компонентов выводится актуальная подсказка «Нажмите «Применить»». Пакет ресурсов **`WinMim-Seven-Pack-0.3.1.zip`** используется без изменений.

## 0.3.2 Preview

- **Исправления панели задач Windows 7, стекла OpenGlass Aero и запуска оболочки (`winmim-seven-taskbar.wh.cpp`, `DesktopController.cs`, `SevenSetup.cs`, `MachineSeven.cs`, `DesktopProfile.cs`, `App.xaml.cs`):**
  - **Исправлено отсутствие изменений панели задач (`DesktopController.cs`, `SevenSetup.cs`, `App.xaml.cs`):** обнаружено, что `Open-Shell 4.4.198` (`StartMenu.exe -reloadsettings`) завершается без запуска, если фоновый процесс ещё не запущен (а установщик ставится с `NOSTART=1`). Добавлены `EnsureOpenShellStarted()` и `StopOpenShell()`, запуск `StartMenu.exe` в `SevenSetup.ApplyAsync` и при входе (`--resume-shell`), а также чистое завершение при откате (`SevenSetup.RestoreAsync`).
  - **Собственный нативный модуль панели задач Windows 7 (`src/WinMim.Native/winmim-seven-taskbar.wh.cpp`, `tools/own_modules.py`):** по приоритетам WinMim (без использования закрытого проприетарного StartIsBack++) создан оригинальный GPL-3.0 модуль Windhawk, перехватывающий `CTaskBtnGroup::_DrawBar` (+ опционально `GetGroupType` / `GetNumItems`) в `explorer.exe` для отрисовки подлинных глянцевых кнопок Windows 7 и многооконных стопок через `uxtheme.dll` `TaskBand2Composited::TaskBand2` прямо из `W7Aero-Redstone\style.msstyles`.
  - **Параметры OpenGlass 3.0.2 в `HKLM` и цвет Windows 7 Sky Aero (`MachineSeven.cs`, `DesktopProfile.cs`):** 13 параметров уровня `Scope::Machine` из OpenGlass 3.0.2 (`GlassType=1`, `BlurDeviation=30`, `RoundRectRadius=12`, `GlassOpacity=49`, `CaptionButtons=2`, `TextGlowMode=1`, `ColorizationGlassReflectionIntensity=100`, `GlassOverrideAccent=1`, `DisableModernBorders=1` и др.) перенесены в WAL-журнал `HKLM\SOFTWARE\Microsoft\Windows\DWM` исключительно для профиля Windows 7 (`XpProfileId` не затронут). В `HKCU` добавлены подлинные цвета `0xC474B8FC` и улучшенная глянцевая текстура панели задач (`TaskbarBordersV=2,0`).
  - **Сброс кэша иконок при остановленном Проводнике и Панель управления (`SevenSetup.cs`, `tools/own_modules.py`):** очистка `iconcache_*.db` перенесена в окно, когда `explorer.exe` остановлен, а в профиль `seven` добавлен уже собранный модуль `control-panel-revival`. Пакет ресурсов **`WinMim-Seven-Pack-0.3.1.zip`** используется без изменений.

## 0.3.1 Preview

- **Полноценный режим Windows 7 Aero «из коробки» (`WinMim-Seven-Pack-0.3.1.zip`, `SevenThemePack.cs`, `ThemePreparation.cs`, `SevenSetup.cs`):**
  - Создан генератор `tools/pack_seven_theme.py` и дескриптор `content/seven/pack-source.json`, собран проверенный пакет ресурсов **`WinMim-Seven-Pack-0.3.1.zip`** из 99 файлов на базе проверенного стека ресурсов Revert8Plus без модификации системных DLL: `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`), обои `Harmony.jpg`, 3-состоянная сфера «Пуск» (`6805.png`), **56 библиотек иконок Windows 7 (`EP == 0`)**, **13 курсоров Aero** (`.cur` и `.ani`) и **24 оригинальных WAV-звука** на все 25 событий Windows.
  - Добавлен `SevenThemePack`: хранение в доступном для DWM каталоге `%ProgramData%\WinMim\Packs\Windows7`, безопасный импорт ZIP (`seven-import`), перенос локальных пакетов из `%USERPROFILE%`, проверка SHA-256 и PE/RIFF, автообновление через `pack-source.json` и очистка устаревших пакетов Windows 7 в `AppUpdater.CleanupOldArtifacts`.
  - Расширена кнопка **Подготовить тему** для `Windows 7`: автоматическая установка **Open-Shell 4.4.198**, автоскачивание и импорт **`WinMim-Seven-Pack-0.3.1.zip`**, установка **SecureUxTheme 4.0.0** и тихая установка + запуск службы подписанного **OpenGlass 3.0.2.3749** (`OpenGlassHost`) для настоящего прозрачного стекла Aero.
  - В `ProfilePlanner.Build("seven")` снят лабораторный блокер `win7-display-control-panel-restorer` при отсутствии отдельного `display.dll`, включён `allResourceRedirect=1` с перенаправлением `.mun` для иконок трея и проводника, добавлена полная локализация RU/EN для меню «Пуск» и закреплённых программ Windows 7 и подключены курсоры/звуки пакета.
  - Усилен **возврат (Restore)** для Windows 7 (`DesktopController.IsSevenRuntimeMutableChange`, сброс кэша иконок, обновление курсоров, очистка карантина), добавлен импорт своего пакета Windows 7 в UI/CLI (`seven-import` / `seven-pack-info`) и написана двуязычная документация [SEVEN-IMPLEMENTATION.ru.md](docs/SEVEN-IMPLEMENTATION.ru.md).

## 0.3.0 Preview

- **Исправления возврата (Restore / Rollback) и надёжности ядра (`XpThemesCatalog.cs`, `Classic95Setup.cs`, `WindowsBackend.cs`, `DesktopBackend.cs`, `Transactions.cs`, `ShellHost.cs`):**
  - Устранены ложные ошибки `Конфликт` (`RollbackIncomplete`) при **восстановлении**, возникавшие из-за значений реестра, которые Windows, Проводник и Open-Shell штатно обновляют во время работы: `ShowedToolbar`, `ShowedStyle2`, `PageSpaceControlSizer`, `AllItemsIconView`, `StartupPage`, `IconSize`, `ShowStatusBar`, `AlwaysShowMenus`, `NavPaneExpandToCurrentFolder`, `AutoCheckSelect`, `TaskbarSmallIcons`, `TaskbarGlomLevel`, `MMTaskbarGlomLevel`, `ListviewShadow`, `ShowTaskViewButton`, `TaskbarSizeMove`, `DisablePreviewDesktop`, параметров `Personalize` (`EnableTransparency`/`AppsUseLightTheme`/`SystemUsesLightTheme`) и `SkinVariationC2`/`SkinC2`/`SkinOptionsC2`/`MenuStyle`.
  - Исправлена проверка активного XP `VisualStyle` при автономном восстановлении `ForRecovery()` (`xpPack == null`) или после уже очищенного `%SystemRoot%\Resources\Themes\WinMimXP`: добавлен `XpThemesCatalog.IsManagedXpVisualStyle` для всех путей пакета и зеркала WinMim, а откат `WinMim-XP-*.theme` теперь не срывается при изменении `.theme`-файлов через Панель управления.
  - Расширен `WindowsBackend.IsRetirableBinary` и увеличено число попыток удаления (5×150 мс): заблокированные `XP/Menu/WinMim XP.skin`, `Runtime/RetroBar/RetroBar.exe`, `RetroBar/*.dll` и файлы в `%SystemRoot%\Resources\Themes\WinMimXP` теперь корректно переносятся в карантин до выгрузки и очищаются без `Access Denied`, включая очистку внутри `XpSystemThemesMirror.Restore()`.
  - Добавлен механизм `IRollbackFallbackBackend` (`DesktopBackend` + `TransactionManager.RollbackInternal`): если исходные обои пользователя (например, временные/Spotlight/удалённый файл) или исходный визуальный стиль отсутствуют на диске при откате, возврат подставляет штатные `img0.jpg`/сплошной цвет и `aero.msstyles` вместо остановки с ошибкой.
  - Повышена надёжность `ShellHost.StopAsync()` (принудительно завершает зависший свой `windhawk-x64-helper.exe` через 3 с, если сам движок уже вышел) и `DesktopController.EnsureExplorerStartedAsync()` (опрашивает появление `explorer.exe` без лишней слепой задержки).
- **Исправления автообновления, интерфейса, CLI и локализации (`AppUpdater.cs`, `NativeMainForm.cs`, `App.xaml.cs`, `AeroForge.Cli/Program.cs`, `XpThemePack.cs`, `SevenSetup.cs`):**
  - В `AppUpdater` увеличена глубина списка релизов GitHub (`per_page=30`), добавлены понятные локализованные сообщения при лимите запросов GitHub API (`403`) и HTTP-ошибках, строгая проверка `Content-Length`, гарантированное удаление временных `.part`-файлов при ошибке или отмене загрузки, поддержка имён `WinMim-Preview-*` и `WinMim-*`, а также очистка устаревших распакованных каталогов `Imported\pack-*` при неактивном оформлении.
  - Исправлены ошибки интерфейса `NativeMainForm`: ручной импорт пакета больше не пишет `«Пакет XP готов»` после ошибки или отмены; перед запуском автообновления кнопка отмены скрывается на время возврата стандартного вида; кнопка **Восстановить** теперь видит и откатывает оставшиеся системные записи `MachineSeven` / `XpSystemThemesMirror`; диалоги ошибок для `AggregateException` избавлены от дублирования.
  - В `App.xaml.cs --restore-theme` поддержан запуск с правами администратора (`allowElevated: true`) и откат оставшихся системных/mirror-записей; в `AeroForge.Cli` исправлен потенциальный `null`-сбой в `desktop-inspect`, восстановление `windows95-restore` и устаревший текст `help`; `XpThemePack.ReadDefault` теперь корректно переходит к штатному манифесту, если `selected-pack.json` указывает на удалённый файл; в локализациях RU/EN заменены устаревшие упоминания `MSI` на «установщик WinMim».
- **Новая иконка приложения WinMim (`assets/branding/WinMim.ico`, `WinMim.png`, `WinMim-256.png`, `installer/WinMim.wxs`):**
  - Установлена новая фирменная иконка WinMim с 4 окнами разных эпох Windows (Классика/Win95, XP Luna, Vista/7 Aero, Windows 10) с чистым прозрачным фоном во всех размерах от `16×16` до `256×256` и привязана к записи установки (`ARPPRODUCTICON`) в `WinMim.wxs`.
- **Обновление документации и переход на версию 0.3.0:**
  - Версия продукта повышена до **`0.3.0 Preview`**, полностью актуализирована двуязычная документация: `README.md` / `README.ru.md`, `CHANGELOG.md` / `CHANGELOG.ru.md`, `docs/XP-IMPLEMENTATION.md` / `docs/XP-IMPLEMENTATION.ru.md`, `docs/DEVELOPMENT.md` / `docs/DEVELOPMENT.ru.md` и `CONTRIBUTING.md` / `CONTRIBUTING.ru.md`. Пакет ресурсов оформления остался без изменений и использует **`WinMim-XP-Pack-0.2.9.zip`**.

## 0.2.9 Preview

- **Сетка 75×75 классического вида Панели управления и центрирование категорий (`WinMim-XP-Pack-0.2.9.zip`):**
  - Классический вид (`AllItemsPanel` → `AllItemsContentPanel` → `AllItemsColumn` → `CategoryOrAppletSection` в `UIFILE 24`) переделан из широких горизонтальных строк в настоящую XP-сетку **75×75 rp** (значок 32×32 сверху по центру, подпись до 2 строк снизу по центру, чёрный шрифт на `#FFFFFF`, ~7 столбцов при 800×600); `AppletContentPanel` также переведён на сетку без наложений.
  - В виде по категориям (`HomePagePanel`) уменьшен вертикальный отступ (`7rp` → шаг `62px` вместо `68px`), задана ширина сетки `540rp` и отступ слева `24rp` под 800×600, а `xp_cat_label` обёрнут в `FlowLayout(0,2,0,2)` для вертикального центрирования одно- и двухстрочных подписей относительно иконок `48×48`.
- **Проводник, Корзина, панель инструментов и строка состояния (`Classic95Profile.cs`, `DesktopProfile.cs`, `own_modules.py`, `UIFILE 3/6/19/20`):**
  - Модуль `classic-explorer-statusbar` исключён из списка `windowsxp` (строка состояния скрыта по умолчанию и включается штатно через **Вид → Строка состояния**).
  - Добавлен обратимый параметр `PageSpaceControlSizer` (скрывает современное дерево папок по умолчанию, оставляя одну панель задач XP шириной `210px`; кнопка **Папки** на панели переключает дерево).
  - В `UIFILE 3`, `6`, `19`, `20` исправлен блок «Другие места» (**Рабочий стол**, **Мои документы**, **Мой компьютер**, **Сетевое окружение** — убраны «Общие документы») и добавлен запас справа в заголовке «Задачи для файлов и папок».
  - Панель инструментов Open-Shell `ToolbarItems` переведена на точный состав XP (**Назад, Вперёд, Вверх | Поиск, Папки | Вид ▼**) с подлинными 24×24 + 16×16 иконками из `shell32.dll` XP SP3 (`BITMAP #214`/`#216`).
- **Меню «Пуск» XP (`WinMim XP.skin`, `winmim-shell-behavior` `0.8.0`, `Classic95Profile.cs`):**
  - Нижняя полоса `BITMAP #2`/`#6`/`#9` расширена до `42px` (`336×109`, `Main_bitmap_slices_Y=66,1,42`), модуль `winmim-shell-behavior` (`0.8.0`) переведён на `42px` высоту панели и `24×24` иконки кнопок выхода/выключения; настроены шаги `30px` справа / `40px` слева и уменьшен зазор между аватаром и именем.
  - В правый столбец добавлен пункт **Выбор программ по умолчанию** (`defaults`), добавлены подлинные иконки XP SP3 (`recent-documents.ico`, `pictures.ico`, `music.ico`, `defaults.ico`), а слева закрепляются реальный браузер по умолчанию (**Интернет**) и почтовый клиент (**Электронная почта**), если они установлены.

## 0.2.8 Preview

- **Исправления штатной Панели управления в виде по категориям и классическом виде (`WinMim-XP-Pack-0.2.8.zip`):**
  - В `UIFILE 18` возвращена минимальная обёртка `FolderLayout`, а левая XP-панель перенесена в `HomePagePanel` и `AllItemsPanel` внутри `UIFILE 24` (`Resources/shell32.dll` + `Luna/Shell/NormalColor/shellstyle.dll`): теперь скрывается ссылка на уже активный вид (в категориях показывается только «Переключение к классическому виду», в классическом виде — только «Переключение к виду по категориям»).
  - Увеличены все 10 оригинальных иконок категорий XP SP3 (`3901`–`3910`) с `32×32` до аутентичных `48×48` (`48rp`) с расширенной двухколоночной сеткой.
  - Классический вид (`AllItemsPanel`) приведён к настоящей Windows XP: чистый белый фон (`background="window"`), чёрный шрифт для `largename` и `smallname` (при сохранении белого шрифта на синем фоне внутри подкатегорий) и удаление лишней синей шапки `Все элементы панели управления` и заголовка `Выберите значок панели управления`.
- **Визуальное соответствие меню «Пуск» Windows XP (`WinMim XP.skin`, `Classic95Profile.cs`, `winmim-shell-behavior` `0.7.0`):**
  - В `Menu/WinMim XP.skin` заданы отдельные размеры `Main_icon_size=large` и `Main2_icon_size=small`, компактные отступы `Main2_icon_padding` / `Main2_text_padding`, тёмно-синий цвет правого столбца `#0A246A` (плюс цвета для Оливковой и Серебристой тем) и усилена оранжевая разделительная линия под заголовком в `BITMAP #2`, `#6`, `#9`.
  - В `Classic95Profile.cs` обновлено `MenuItems2`: «Все программы» (`ProgramsMenu.Icon=none` — без лишней жёлтой папки), «Недавние документы», `Settings=NOEXPAND` для правых пунктов без раскрытия, а пункты выхода и выключения перенесены из правого столбца в нижнюю панель Luna.
  - В `winmim-shell-behavior.wh.cpp` (`0.7.0`) добавлен сабклассинг корневого окна `OpenShell.CMenuContainer` (через `CreateWindowExW`) для отрисовки и обработки нативных XP-кнопок **«Выход из системы»** и **«Выключение»** в нижней `38px`-панели меню «Пуск» (`--xp-logoff` / `--xp-shutdown`).
- **Исправление доустановки панели инструментов Open-Shell (`ThemePreparation.cs`):** `OpenShellReady()` теперь проверяет наличие `ClassicExplorer64.dll`, а при наличии старой установки Open-Shell 4.4.198 без `ClassicExplorer` установщик автоматически доустанавливает его через `REINSTALLMODE=vomus ADDLOCAL=StartMenu,ClassicExplorer`.

## 0.2.7 Preview

- **Переход к нативной архитектуре:** в `AGENTS.md`, `README.md` и `README.ru.md` закреплён строгий порядок приоритетов разработки (1. восстановление оригинального кода Windows, 2. модификация штатных компонентов через ресурсы и хуки, 3. расширение штатных компонентов, 4. самописные аналоги только при технической невозможности вариантов 1–3).
- **Штатная Панель управления Windows стала основной:** удалена дублирующая самописная форма `XpControlPanelForm`, в меню «Пуск» возвращена штатная команда `control_panel`, включён вид по категориям по умолчанию (`AllItemsIconView=0`, `StartupPage=0`), отключён перехват `--control-panel` в `ProfilePlanner` и `winmim-shell-behavior` (`0.6.0`) при сохранении перенаправления `ms-settings:` в штатный `control.exe`.
- **Восстановление 10 категорий XP и русской локализации прямо в штатной Панели управления (`WinMim-XP-Pack-0.2.7.zip`):**
  - Обновлены двуязычные (`1049` русский + `1033` английский) DirectUI `UIFILE`-ресурсы `17`, `18`, `23`, `24` (и левые панели Проводника `3`–`6`, `19`–`21`) в `Resources/shell32.dll` и `Luna/Shell/NormalColor/shellstyle.dll`: убраны английские строки `Pick a category`, `See Also`, `View x86 Control Panel Icons`, `Other Control Panel Options`.
  - В `Resources/shell32.dll` (`3901`–`3910`) встроены все 10 аутентичных иконок категорий из Windows XP SP3 (включая 4-цветный щит центра безопасности из `wscui.cpl #200`), а `imageres.dll #161` заменён на оригинальную иконку «Установка и удаление программ» из XP SP3 (`shell32.dll #271`).
- **Исправлена автоактивация классической панели инструментов в Open-Shell:** для `HKCU\Software\OpenShell\ClassicExplorer\ShowedToolbar` установлено значение `0` в `Classic95Profile.cs`, чтобы `ClassicExplorer` автоматически включал классическую панель инструментов в окнах Проводника и Панели управления.

## 0.2.6 Preview

- Иконки системного трея заменены на **оригинальные 3D-иконки прямо из образа Windows XP SP3** (`stobject.dll`, `netshell.dll`, `xpsp2res.dll`, `mmsys.cpl`): `pnidui.dll` (43 состояния сети / Wi-Fi / уровня сигнала / глобуса), `SndVolSSO.dll` (13 металлических XP-динамиков звука/без звука и микрофонов) и `stobject.dll` (29 значков: батарея, «Безопасное извлечение устройства» с зелёной стрелкой и индикаторы).
- Исправлено отображение белых плоских иконок Windows 10 в трее: для профиля `windowsxp` в `icon-resource-redirect` теперь включается `allResourceRedirect=1`, а `PrivateIconPack` дополнительно перенаправляет файлы `%SystemRoot%\SystemResources\*.mun`, благодаря чему перехватывается загрузка через `LoadIconWithScaleDown`.
- Исправлен выбор иконок в **Панели управления Windows XP** (`XpControlPanelForm`): теперь окно в первую очередь берёт `shell32.dll` и `imageres.dll` из активного проверенного пакета `XpThemePack` (`%ProgramData%\WinMim\Packs\WindowsXP\...`), а не из `System32` Windows 10.
- Добавлено автообновление устаревшего пакета ресурсов XP (`XpThemePack.NeedsOfficialPackUpdate`): если вышел новый `WinMim-XP-Pack`, **Подготовить тему** автоматически скачает свежий пакет `0.2.6`.

## 0.2.5 Preview

- Добавлена аутентичная **Панель управления Windows XP** (`XpControlPanelForm`, флаг запуска `--control-panel`):
  - Полный XP-вид по категориям (**«Выберите категорию»** со всеми 10 категориями и XP-иконками из `WinMim-XP-Pack`, сворачиваемой панелью задач слева **«Переключение к классическому виду»** и **«См. также»**, страницами категорий с блоками «Выберите задание...» и «или выберите значок панели управления», живым поиском/фильтром, историей «Назад / Вперёд / Вверх» и водяным знаком) плюс полноценный **«Классический вид»** (`Крупные значки`, `Мелкие значки`, `Список`, `Таблица`, карточка `Подробно` и подхват сторонних `*.cpl`).
  - Автоматическая подстройка цветовой палитры под активную тему Luna (**Синяя**, **Оливковая**, **Серебристая**) в реальном времени.
  - Интегрирована в меню «Пуск» ([Classic95Profile.cs](src/AeroForge.Core/Classic95Profile.cs)) и модуль `winmim-shell-behavior` (`0.5.0`, `useXpControlPanel=1` только для `windowsxp`): запуск `control` / `control.exe` и корневых CLSID Панели управления в Проводнике сразу открывает XP Панель управления, не ломая отдельные апплеты (`*.cpl`, `/name ...`) и «Персонализацию».

## 0.2.4 Preview

- Исправлена ошибка `404 (Not Found)` при нажатии **Проверить обновления**: эндпоинт GitHub `/releases/latest` возвращает 404, когда все релизы отмечены как `prerelease` (Preview). Теперь `AppUpdater` запрашивает `/repos/Bu11t0N/WinMim/releases?per_page=10`, пропускает черновики и выбирает самую свежую опубликованную версию (предрелизную или стабильную) с проверенным установщиком `WinMim-Preview-*-x64-Setup.exe`.
- На вкладку **О программе** добавлена кликабельная ссылка на репозиторий GitHub (`https://github.com/Bu11t0N/WinMim`) для быстрого открытия страницы проекта.

## 0.2.3 Preview

- Исправлена частая ошибка `Access to the path ... windhawk.dll / libc++.whl / libunwind.whl is denied` при возврате (Restore): `WindowsBackend` теперь выполняет короткие повторы удаления и безопасно переносит любые ещё замапленные в памяти PE-бинарники движка и ресурсов (`windhawk.dll`, `libc++.whl`, `libunwind.whl`, `*.dll`, `*.msstyles`, `*.mui`, `windhawk*.exe`) в `Data/Engine/Retired/` как при откате, так и при перезаписи, а `ShellHost.StopAsync()` дожидается выхода `windhawk-x64-helper.exe` и даёт паузу для выгрузки DLL. Отложенные файлы автоматически удаляются после возврата и при следующем запуске WinMim.
- В деинсталлятор добавлен **автоматический откат оформления на стандартное Windows**: при удалении WinMim (включая удаление через «Приложения и возможности» / Панель управления) установщик WiX предварительно запускает тихий `WinMim.exe --uninstall-restore`, который без лишних окон и повторных запросов UAC возвращает стандартное оформление Windows, откатывает `HKLM`-параметры и зеркало `%SystemRoot%\Resources\Themes\WinMimXP`, после чего удаляет программу.

## 0.2.2 Preview

- Исправлены несовпадающие широкие кнопки закрытия (стиль Vista/DWM) на WPF-окнах и диалогах (например, «Свойства RetroBar»): обновлён `winmim-classic-frames` (`0.5.0`, добавлен `SWP_FRAMECHANGED` для всех окон и межпроцессный контроллер DWM-рамок в Проводнике для обычных окон с заголовком), а также разрешено оформление диалогов `RetroBar.exe` модулями рамок.
- Добавлено встроенное обновление из самой программы (**Проверить обновления**): проверка релизов на GitHub, скачивание `WinMim-Preview-*-x64-Setup.exe` с прогрессом и проверкой PE, автоматический возврат стандартного оформления Windows перед обновлением (чтобы избежать сбоев), запуск установщика с чистой заменой старой версии (MajorUpgrade) и автоматическая очистка старых скачанных установщиков и устаревших ZIP-пакетов с диска.

## 0.2.1 Preview

- В `WinMim-XP-Pack-0.2.1.zip` добавлены ресурсные библиотеки цветных 3D-иконок трея Windows XP: `pnidui.dll` (43 иконки сети) и `SndVolSSO.dll` (13 иконок громкости и отключения звука).
- Добавлен собственный Windhawk-модуль `winmim-classic-winver` (`GPL-3.0`, без загрузки внешних PDB-символов), выводящий строку доступной физической памяти в окне «О программе Windows» (`winver.exe`) на русском и английском языках.
- Обновлён скин меню «Пуск» `WinMim XP.skin`: добавлена полноценная широкая 38-пиксельная глянцевая нижняя полоса Luna для всех трёх цветовых схем (Синяя, Оливковая, Серебристая).
- Включена установка `ClassicExplorer` в Open-Shell (`ADDLOCAL=StartMenu,ClassicExplorer`) и журналируемая настройка классической панели инструментов Проводника XP (`Вверх`, `Вырезать`, `Копировать`, `Вставить`, `Удалить`, `Свойства`, режимы просмотра) с полным откатом при возврате.

## 0.2.0 Preview

- Добавлены аутентичные диалоги Windows XP **«Выключение компьютера»** (`--xp-shutdown`) и **«Выход из Windows»** (`--xp-logoff`) с обесцвечиванием фона рабочего стола, привязанные к меню «Пуск» с раздельными XP-иконками жёлтого ключа (`logoff.ico`) и красной кнопки питания (`shutdown.ico`).
- Добавлено аутентичное 5-вкладочное окно Windows XP **«Свойства: Экран»** (`--display-properties`) с перенаправлением `ms-settings:display`, чтобы вместо белых UWP-Параметров Windows 10 всегда открывался классический диалог.
- Обновлён `WinMim-XP-Pack-0.2.0.zip`: полные resource-only библиотеки XP-иконок (`335` иконок в `imageres.dll`, `329` иконок в `shell32.dll`) и баннер Windows XP Professional в `basebrd.dll` для `winver.exe`, плюс автоматический сброс кэша иконок при применении и возврате.
- Настроена сетка значков рабочего стола 32×32, классический вид значков в Панели управления и скрытие Quick Launch по умолчанию (как в чистой XP); всё журналируется и откатывается при возврате.

## 0.1.9 Preview

- Исправлены конфликты возврата (Restore) после переключения между Синей, Оливковой и Серебристой темами в Панели управления.
- Добавлено WAL-зеркало `%SystemRoot%\Resources\Themes\WinMimXP\` для настоящего переключения Синяя / Оливковая / Серебристая в 1 клик (полностью удаляется при возврате).
- Добавлена живая синхронизация панели задач RetroBar и меню «Пуск» Open-Shell по событию `WM_THEMECHANGED`.
- Переход на единый `.exe`-установщик (`Setup.exe`) с автоустановкой `.NET 10 Desktop Runtime (x64)` (отдельный `.msi` больше не выпускается).
- Исправлены чёрный экран DWM (ACL в `%ProgramData%\WinMim\Packs\WindowsXP`), окно настроек Open-Shell при первом открытии «Пуск», дубль «Выполнить…» и двойная строка состояния в Проводнике.

## 0.1.6 Preview

- В настройках приложения появился выбор русского и английского языка. Изменение вступает в силу после перезапуска.
- Добавлена подготовка зависимостей и импорт ZIP для поддерживаемых пакетов XP. Ресурсы Luna Blue не входят в комплект.
- Темы по-прежнему применяются только в подготовленной ВМ с Windows 10 LTSC 2021. В этой сборке ещё нужно проверить запрос перезагрузки от SecureUxTheme и полный цикл восстановления оформления.

## 0.1.5 Preview

- Классические темы, XP и Windows 7 собраны на одном экране. Там же видны требования и доступны кнопки применения и восстановления.
- Появился отдельный ярлык восстановления рабочего стола. Установщик проверяет наличие .NET 10 Desktop Runtime x64.

## 0.1.4 Preview

- В профиле XP сохранены штатная адресная строка, поиск и навигация Проводника.
- Перед изменениями оболочки WinMim дожидается остановки Проводника.

## 0.1.3 Preview

- Появились MSI x64, ярлыки в меню «Пуск» и файловый менеджер WinMim Files.
- Добавлено восстановление после прерванного переключения на XP или классическое оформление.
