# Режим Windows 7 Aero

[English](SEVEN-IMPLEMENTATION.md) · [Режим Windows XP](XP-IMPLEMENTATION.ru.md) · [WinMim на GitHub](https://github.com/Bu11t0N/WinMim)

Режим Windows 7 в **WinMim 0.3.3 Preview** преобразует Windows 10 x64 (19041–19045) в полноценную **Windows 7 Aero** «из коробки» — без ручного поиска файлов и без лабораторных блокировок. В соответствии с архитектурой **приоритета штатных механизмов** режим объединяет Windhawk-хуки (включая собственный модуль `winmim-seven-taskbar` `0.2.0` для глянцевых кнопок панели задач, исправления миниатюр и рамок Aero), подписанный **OpenGlass** (настоящее прозрачное стекло Aero в DWM), **SecureUxTheme**, **Open-Shell** (меню `Win7` + сфера «Пуск» и стеклянная панель задач) и единый пакет ресурсов **Windows 7 Aero (`WinMim-Seven-Pack-0.3.1.zip`)**, с полной записью в WAL-журнал и возвратом в один клик.

## Быстрый старт (без ручных действий)

1. Установите WinMim через **`WinMim-Preview-0.3.3-x64-Setup.exe`** — при необходимости установщик сам скачает и установит **.NET 10 Desktop Runtime (x64)** и обновит прошлую версию.
2. Запустите WinMim **от обычного пользователя (без прав администратора)**.
3. Выберите **Windows 7** и нажмите **Подготовить тему**:
   - скачается и установится **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, проверка SHA-256);
   - автоматически скачается и подключится проверенный **пакет ресурсов Windows 7 Aero** (`WinMim-Seven-Pack-0.3.1.zip`, проверка SHA-256 по `content/seven/pack-source.json`) в доступный для DWM каталог `%ProgramData%\WinMim\Packs\Windows7`;
   - скачается и установится **SecureUxTheme 4.0.0** (перезагрузите Windows один раз при запросе);
   - тихо установится и запустится **OpenGlass 3.0.2.3749** (служба `OpenGlassHost`) для настоящего прозрачного стекла Aero и размытия рамок окон.
4. Нажмите **Применить** и подтвердите UAC для системных параметров `HKLM` (`EnableMtcUvc=0`, `DisableNotificationCenter=1`, `HubMode=1` и журнальных параметров стекла **OpenGlass** в `HKLM\SOFTWARE\Microsoft\Windows\DWM`). WinMim корректно остановит Проводник, очистит заблокированный кэш иконок, запустит хуки Windhawk (`winmim-seven-taskbar`), перезапустит Проводник и запустит **Open-Shell** (`StartMenu.exe`).
5. Для полного возврата Windows 10 в любой момент нажмите **Восстановить прежнее оформление** в WinMim, удалите WinMim через «Приложения и возможности», запустите **Восстановление рабочего стола WinMim** из «Пуск» или выполните `"C:\Program Files\WinMim\WinMim.exe" --restore-theme`.

## Что преобразуется (нативный стек Aero, полная обратимость)

- **Стекло Aero Glass и визуальный стиль**: `OpenGlass 3.0.2.3749` + `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`) через `SecureUxTheme 4.0.0`, machine- и user-параметры DWM (`GlassType=1`, `RoundRectRadius=12`, `GlassOpacity=49`, `TextGlowMode=1`, `BlurDeviation=30`, `ColorizationGlassReflectionIntensity=100`, цвет `0xC474B8FC`) и обои `Harmony.jpg`.
- **Проводник и классические диалоги**: `aerexplorer` (панель команд Windows 7, классический поиск, восстановленные «Библиотеки» и «Избранное», скрытые «Быстрый доступ» и лишние папки «Этот компьютер»), `old-this-pc-commands`, `legacy-file-copy` (диалог копирования Windows 7), `win7-open-with-dialog`, `msg-box-font-fix` и `eradicate-immersive-menus`.
- **Панель задач и область уведомлений**: стеклянная панель задач `Open-Shell` (`TaskbarLook=Glass`, `TaskbarBordersV=2,0`, `AutoStart=1`, `StartupDelayInMSec=0`) с мгновенным запуском `StartMenu.exe` при применении и после перезагрузки (`--resume-shell`), классическая сфера **«Пуск»** (`6805.png`), собственный модуль **`winmim-seven-taskbar`** (`0.2.0`) для глянцевых кнопок `TaskBand2Composited` и многооконных стопок прямо из `W7Aero-Redstone` с исправлением оверлея закрытия миниатюр (`TaskbandExtendedUI` part 12) и стеклянными рамками для `TaskListThumbnailWnd` / `NotifyIconOverflowWindow`, локализованный `aero-tray` (`composition=aero`), `aero-flyout-fix`, `win32-tray-clock-experience`, `windows-7-clock-spacing`, `classic-taskbar-properties`, `taskbar-show-desktop-button-aero-peek` (`Aero Peek`), классические всплывающие окна сети и Центра поддержки (`win7-network-flyout-recreation`, `win7-action-center-recreation`), старый регулятор громкости (`EnableMtcUvc=0`), скрытие поиска, просмотра задач, «Люди» и «Провести собрание» (`HideSCAMeetNow=1`).
- **Меню «Пуск»**: `Open-Shell 4.4.198` (`Win7` / скин `Windows Aero`) с полной локализацией RU/EN («Компьютер», «Документы», «Изображения», «Музыка», «Игры», «Панель управления», «Устройства и принтеры», «Программы по умолчанию», «Справка и поддержка» и закреплённые стандартные программы).
- **Иконки, курсоры и звуки (`WinMim-Seven-Pack-0.3.1.zip`, 99 проверенных файлов)**:
  - **56 библиотек иконок Windows 7 без исполняемого кода (`EP == 0`)**: `imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `batmeter.dll`, `stobject.dll`, `basebrd.dll`, `explorerframe.dll` и др., подключаемых в памяти через `icon-resource-redirect` (`allResourceRedirect=1`, включая перенаправление `.mun`).
  - **13 курсоров Aero** (`.cur` и анимированные `.ani`) в `HKCU\Control Panel\Cursors` со схемой `Windows Aero`.
  - **24 оригинальных WAV-звука Windows 7**, привязанных ко всем **25** системным событиям (`HKCU\AppEvents\Schemes\Apps\...`).
- **Маршрутизация Панели управления**: `winmim-shell-behavior`, `settings-to-control-panel` и `win7-legacy-applet-restorer` (на Windows 10 автоматически исключается модуль для Windows 11 `control-panel-revival` и опциональный `win7-display-control-panel-restorer` при отсутствии внешнего `display.dll`).

## Дополнительно: сборка и подключение своего пакета Windows 7

При желании можно собрать или подключить свой пакет через **Дополнительно → Компоненты → Выбрать пакет Windows 7 (ZIP / manifest.json)…** или через CLI:

```powershell
python tools\pack_seven_theme.py --style D:\Aero\W7Aero-Redstone --wallpaper D:\Aero\Harmony.jpg --start-button D:\Aero\6805.png --icons D:\Aero\W7Icons --cursors D:\Aero\Cursors --sounds D:\Aero\Media --output D:\Out\Win7Pack --zip D:\Out\WinMim-Seven-Pack.zip
.\build\cli\AeroForge.Cli.exe seven-import --zip "D:\Out\WinMim-Seven-Pack.zip"
.\build\cli\AeroForge.Cli.exe seven-pack-info
```
