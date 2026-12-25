# Режим Windows 7 Aero

[English](SEVEN-IMPLEMENTATION.md) · [Режим Windows XP](XP-IMPLEMENTATION.ru.md) · [WinMim на GitHub](https://github.com/Bu11t0N/WinMim)

Режим Windows 7 в **WinMim 4.0 Preview (сборка 400 — `4.0.400`)** преобразует Windows 10 x64 (19041–19045) в полноценную **Windows 7 Aero** «из коробки» в один клик (**«Выбрать тему → Применить»**). В соответствии с архитектурой **приоритета штатных механизмов** режим объединяет Windhawk-хуки (включая собственные модули **`winmim-seven-taskbar` `0.7.0`** и **`winmim-shell-behavior` `0.13.0`**, а также `uifile-override`), подписанный **OpenGlass** (настоящее прозрачное стекло Aero в DWM), **SecureUxTheme**, **Open-Shell** (меню `Win7` + сфера «Пуск» и стеклянная панель задач) и единый пакет ресурсов **Windows 7 Aero (`WinMim-Seven-Pack-0.3.1.zip`)**, с полной записью в WAL-журнал, сквозными диагностическими логами и возвратом в один клик.

## Быстрый старт (в один клик)

1. Установите WinMim через **`WinMim-Preview-4.0.400-x64-Setup.exe`** — при необходимости установщик сам скачает и установит **.NET 10 Desktop Runtime (x64)** и обновится поверх `0.3.x`.
2. Запустите WinMim **от обычного пользователя (без прав администратора)**.
3. Выберите **Windows 7** и нажмите **Применить** — WinMim автоматически:
   - вернёт предыдущее конфликтующее оформление WinMim (при переключении с XP или классической темы);
   - скачает и установит **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, проверка SHA-256);
   - скачает и подключит проверенный **пакет ресурсов Windows 7 Aero** (`WinMim-Seven-Pack-0.3.1.zip`, проверка SHA-256 по `content/seven/pack-source.json`) в доступный для DWM каталог `%ProgramData%\WinMim\Packs\Windows7`;
   - скачает и установит **SecureUxTheme 4.0.0** (перезагрузите Windows один раз при запросе);
   - тихо установит и запустит **OpenGlass 3.0.2.3749** (служба `OpenGlassHost`) для настоящего прозрачного стекла Aero и размытия рамок окон;
   - запросит подтверждение UAC для системных параметров `HKLM` (`EnableMtcUvc=0`, `DisableNotificationCenter=1`, `HubMode=1`, `HideSCAMeetNow=1` и журнальных параметров стекла **OpenGlass** в `HKLM\SOFTWARE\Microsoft\Windows\DWM`), перезапустит Проводник и запустит **Open-Shell** (`StartMenu.exe`).
4. Для полного возврата Windows 10 в любой момент нажмите **Восстановить прежнее оформление** в WinMim, удалите WinMim через «Приложения и возможности», запустите **Восстановление рабочего стола WinMim** из «Пуск» или выполните `"C:\Program Files\WinMim\WinMim.exe" --restore-theme`.

## Что преобразуется (нативный стек Aero, полная обратимость)

- **Стекло Aero Glass и визуальный стиль**: `OpenGlass 3.0.2.3749` + `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`) через `SecureUxTheme 4.0.0`, общие machine- и user-параметры DWM (`OpenGlassDwmDefaults`: `GlassType=1`, `RoundRectRadius=12`, `GlassOpacity=49`, `TextGlowMode=1`, `BlurDeviation=30`, `ColorizationGlassReflectionIntensity=15`, цвет `0xC474B8FC`), `SystemUsesLightTheme=0` для чистого стекла панели задач и белых значков трея (светлый стиль всплывающих окон применяется локально в `winmim-seven-taskbar` `0.7.0`), именованный WAL-журнальный `Assets/WinMim-Windows7.theme` + `CurrentTheme` и обои `Harmony.jpg` с сохранением исходного имени файла. Для живого размытия в ВМ требуется аппаратное 3D-ускорение (`SevenSetup.Check` показывает неблокирующую подсказку, если оно отключено).
- **Проводник и классические диалоги**: `aerexplorer` (панель команд Windows 7, классический поиск, восстановленные «Библиотеки» и «Избранное», скрытые «Быстрый доступ» и лишние папки «Этот компьютер»), обратимое отключение XP-панели `ClassicExplorer` (`{553891B7-A0D5-4526-BE18-D3CE461D6310}`) и BHO (`{449D0D6E-2412-4E61-B68F-1CB625CD9E52}`) через `HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings` (`Flags=1`, режим XP не затронут), `old-this-pc-commands`, `legacy-file-copy` (диалог копирования Windows 7), `win7-open-with-dialog` (`darkMode=light`), `msg-box-font-fix` и `eradicate-immersive-menus`.
- **Панель задач и область уведомлений**: стеклянная панель задач `Open-Shell` (`TaskbarLook=Glass`, `TaskbarBordersV=2,0`, `AutoStart=1`, `StartupDelayInMSec=0`) с мгновенным запуском `StartMenu.exe` при применении и после перезагрузки (`--resume-shell`), классическая сфера **«Пуск»** (`6805.png`), собственный модуль **`winmim-seven-taskbar`** (`0.7.0`) для глянцевых кнопок `TaskBand2Composited` и многооконных стопок прямо из `W7Aero-Redstone` с подавлением красного спрайта закрытия (`TaskbandExtendedUI` part 12 через `OpenThemeData`/`OpenThemeDataEx`/`OpenThemeDataForDpi`), без `WS_THICKFRAME` на layered-окне `TaskListThumbnailWnd`, со скруглённой стеклянной рамкой `NotifyIconOverflowWindow` и кликабельной локализованной ссылкой `Настроить...` / `Customize...` (`RGB(0, 84, 180)` при наведении без стирания Aero-подвала) при отсутствии дочернего `SysLink` от `aero-tray`; локализованный `aero-tray` (`composition=aero`), `aero-flyout-fix`, `win32-tray-clock-experience`, `windows-7-clock-spacing`, `classic-taskbar-properties`, `taskbar-show-desktop-button-aero-peek` (`Aero Peek`), классические всплывающие окна сети и Центра поддержки (`win7-network-flyout-recreation`, `win7-action-center-recreation`), старый регулятор громкости (`EnableMtcUvc=0`), скрытие поиска, просмотра задач, «Люди» и «Провести собрание» (`HKLM\...\Policies\Explorer | HideSCAMeetNow=1`).
- **Меню «Пуск»**: `Open-Shell 4.4.198` (`Win7` / скин `Windows Aero`) с полной локализацией RU/EN («Компьютер», «Документы», «Изображения», «Музыка», «Игры», «Панель управления», «Устройства и принтеры», «Программы по умолчанию», «Справка и поддержка» и закреплённые стандартные программы).
- **Иконки, курсоры и звуки (`WinMim-Seven-Pack-0.3.1.zip`, 99 проверенных файлов)**:
  - **56 библиотек иконок Windows 7 без исполняемого кода (`EP == 0`)**: `imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `batmeter.dll`, `stobject.dll`, `basebrd.dll`, `explorerframe.dll` и др., подключаемых в памяти через `icon-resource-redirect` (`allResourceRedirect=1`, включая перенаправление `.mun`).
  - **13 курсоров Aero** (`.cur` и анимированные `.ani`) в `HKCU\Control Panel\Cursors` со схемой `Windows Aero`.
  - **24 оригинальных WAV-звука Windows 7**, привязанных ко всем **25** системным событиям (`HKCU\AppEvents\Schemes\Apps\...`).
- **Маршрутизация Панели управления**: `winmim-shell-behavior` (`0.13.0` — очистка меню панели задач в обоих хуках `TrackPopupMenu` и `TrackPopupMenuEx`, запуск `ThemeWatcherMain` только для режима XP, плюс вызов `SHOpenWithDialog` внутри `explorer.exe`), `settings-to-control-panel` (`RedirectDisplayPages=1` при отсутствии внешнего `display.dll`) и `win7-legacy-applet-restorer` (`inlinePersonalizationNavigation=1`; на Windows 10 автоматически исключается модуль для Windows 11 `control-panel-revival` и опциональный `win7-display-control-panel-restorer`).

## Известные мелкие замечания (`4.0.400 Preview` — план на следующие сборки)

- Миниатюры панели задач (`19`) и Jump List (`20`) теперь имеют чистые верхний и левый края (без артефактов кнопки закрытия и ~15px полосы слева), но остаются тёмно-полупрозрачными при `SystemUsesLightTheme=0` (что сохраняет прозрачность панели задач и белые значки трея).
- «Персонализация» (`23`) по-прежнему отображает «Несохраненная тема» и белую левую панель, так как `themecpl.dll` сопоставляет только темы из `%LOCALAPPDATA%\Microsoft\Windows\Themes`, а в `shellstyle.dll` пакета `W7Aero-Redstone` нет синей левой панели `UIFILE` из Windows 7.
- Alt+Tab в стиле Windows 7 (`09`), мелкие формулировки командной панели Проводника (`04`, `05`, `16`) и ссылки категорий Панели управления (`07`) остаются на `0.4.0`.
- Внешний процесс `OpenWith.exe` Windows 10 (через COM/AppInfo) для несвязанных файлов может по-прежнему открывать современное UWP-окно.
- Окна Проводника, запущенные отдельным процессом через CLI (`explorer.exe <path>`), могут иногда открываться с лентой Win10 до открытия через основную оболочку (меню «Пуск» / панель задач).

## Дополнительно: сборка и подключение своего пакета Windows 7

При желании можно собрать или подключить свой пакет через **Дополнительно → Компоненты → Выбрать пакет Windows 7 (ZIP / manifest.json)…** или через CLI:

```powershell
python tools\pack_seven_theme.py --style D:\Aero\W7Aero-Redstone --wallpaper D:\Aero\Harmony.jpg --start-button D:\Aero\6805.png --icons D:\Aero\W7Icons --cursors D:\Aero\Cursors --sounds D:\Aero\Media --output D:\Out\Win7Pack --zip D:\Out\WinMim-Seven-Pack.zip
.\build\cli\AeroForge.Cli.exe seven-import --zip "D:\Out\WinMim-Seven-Pack.zip"
.\build\cli\AeroForge.Cli.exe seven-pack-info
```
