# Режим Windows XP

[English](XP-IMPLEMENTATION.md) · [WinMim на GitHub](https://github.com/Bu11t0N/WinMim)

Режим Windows XP в **WinMim 4.0 Preview (сборка 400 — `4.0.400`)** полностью преобразует Windows 10 x64 (19041–19045) в аутентичную Windows XP «из коробки» — в соответствии с архитектурой **приоритета штатных механизмов** (`control.exe`, Проводник, Рабочий стол, Open-Shell, RetroBar, SecureUxTheme), с полной записью всех изменений в WAL-журнал и откатом в один клик.

## Быстрый старт (без ручных действий)

1. Установите WinMim через **`WinMim-Preview-4.0.400-x64-Setup.exe`** — установщик при необходимости сам скачает и поставит **Microsoft .NET 10 Desktop Runtime (x64)**, аккуратно обновится поверх `0.3.x` и обеспечит автоматический возврат стандартного вида при удалении.
2. Запустите WinMim **от обычного пользователя (без прав администратора)**.
3. Выберите **Windows XP** и нажмите **Подготовить тему**:
   - скачается и установится **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, проверка SHA-256);
   - автоматически скачается и подключится проверенный **пакет ресурсов Windows XP SP3** (`WinMim-XP-Pack-0.2.9.zip`, проверка SHA-256 по `content/xp/pack-source.json`) в общедоступный для DWM каталог `%ProgramData%\WinMim\Packs\WindowsXP` (зеркалируется в `%SystemRoot%\Resources\Themes\WinMimXP` при применении);
   - скачается и установится **SecureUxTheme 4.0.0** (после установки один раз перезагрузите Windows).
4. После перезагрузки откройте WinMim и нажмите **Применить** (подтвердите UAC для записи системных ключей `HKLM` и `%SystemRoot%\Resources\Themes\WinMimXP`).
5. Переключаться между темами **Windows XP (Синяя)**, **Windows XP (Оливковая)** и **Windows XP (Серебристая)** нужно так же, как в настоящей Windows XP — через **Панель управления → Персонализация** или **Свойства: Экран**: рамки окон, цвет панели задач RetroBar и скин меню «Пуск» синхронизируются автоматически.
6. Для полного возврата Windows 10 в любой момент нажмите **Восстановить прежнее оформление** в WinMim, удалите WinMim через «Приложения и возможности», запустите **Восстановление рабочего стола WinMim** из меню «Пуск» или выполните:
   ```powershell
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```

## Что преобразуется

- **Рамки окон и визуальные стили**: `winmim-classic-frames` v0.5.0 (`basicThemed=1`) + `fix-basic-caption-text` + `Luna.msstyles` (Синяя), `Homestead.msstyles` (Оливковая) и `Metallic.msstyles` (Серебристая) через `SecureUxTheme 4.0.0`, зарегистрированные в Панели управления Windows (`WinMim-XP-*.theme`).
- **Штатная Панель управления (`control.exe`)**: основная Панель управления строится напрямую на ресурсах DirectUI ОС (`UIFILE 17/18/23/24` в `Resources/shell32.dll` + `Luna/Shell/NormalColor/shellstyle.dll`, локали `1049` RU и `1033` EN): **10 аутентичных категорий XP** с иконками `48×48` из XP SP3 (`3901`–`3910`), левая панель задач под каждый режим и классический вид в виде **сетки `75×75` на белом фоне** (`UIFILE 24`).
- **Проводник (Explorer)**: `aerexplorer` (без Ribbon, классический заголовок, кнопка «Вверх», группировка дисков, старый поиск, скрыты «Быстрый доступ» и лишние папки «Этот компьютер»), `classic-explorer-treeview`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, `classic-file-picker-dialog` (классические диалоги «Открыть / Сохранить» XP), скрытая по умолчанию современная панель навигации (`PageSpaceControlSizer`, переключается кнопкой **Папки**), строка состояния по выбору пользователя (**Вид → Строка состояния**), строка меню (`AlwaysShowMenus=1`), блок «Другие места» (`UIFILE 3`/`6`/`19`/`20`) и панель инструментов Open-Shell **Стандартные кнопки** с подлинными иконками `shell32.dll` XP SP3.
- **Рабочий стол и системные значки**: `classic-desktop-icons` (классическое выделение и сетка `32×32`), `icon-resource-redirect` (`allResourceRedirect=1` с перенаправлением `.mun` для `imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `stobject.dll`, `basebrd.dll`), «Мой компьютер», «Мои документы», «Сетевое окружение», «Корзина», обои Bliss, курсоры и звуковая схема Windows XP.
- **Панель задач и трей**: `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver`), `win32-tray-clock-experience`, оригинальные 3D-иконки трея XP SP3, классический регулятор громкости (`EnableMtcUvc=0`), отключение Центра уведомлений Win10 (`DisableNotificationCenter=1`), скрытие поля поиска, кнопки «Просмотр задач» и панели «Люди».
- **Меню «Пуск»**: `Open-Shell 4.4.198` (`Classic2`, скин `WinMim XP.skin`, локализация RU/EN), расширенный модулем `winmim-shell-behavior` `0.13.0` для отрисовки `42px` глянцевой нижней панели с `24×24` кнопками **«Выход из системы»** (`--xp-logoff`) и **«Выключение»** (`--xp-shutdown`), пунктом «Выбор программ по умолчанию», оригинальными иконками XP SP3 и авто-закреплением браузера и почтового клиента.
- **Диалоги и маршрутизация**: нативный `Alt+Tab` XP (`AltTabSettings=1`), `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `winmim-classic-winver`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, 5-вкладочное окно **Свойства: Экран** (`--display-properties`) и `winmim-shell-behavior` `0.13.0` (перенаправление `ms-settings:` в штатные апплеты `control.exe`).

## Транзакционный откат и надёжность восстановления (`4.0.400`)

WinMim сохраняет снимки «до / после» каждого файла, параметра реестра, визуального стиля, обоев, метрик шрифтов и системных изменений `HKLM` / `%SystemRoot%\Resources\Themes\WinMimXP` в WAL-журналах в `%LOCALAPPDATA%\AeroForge` и `%ProgramData%\WinMim`:

- **Штатные рабочие изменения ОС больше не вызывают ложных конфликтов**: обычная работа Проводника, Панели управления, Open-Shell и переключение между темами XP (Синяя / Оливковая / Серебристая) (`ShowedToolbar`, `ShowedStyle2`, `PageSpaceControlSizer`, `AllItemsIconView`, `StartupPage`, `IconSize`, `ShowStatusBar`, активный `.msstyles` из `WinMimXP`) автоматически принимаются при откате даже в автономном режиме восстановления и без исходного каталога (`ForRecovery`).
- **Карантин заблокированных PE/скин-файлов**: если во время отката или обновления файл (`windhawk*.dll`, `*.whl`, `*.msstyles`, `*.mui`, `.skin`, `RetroBar.exe` или файлы зеркала `WinMimXP`) ещё удерживается процессом в памяти, `WindowsBackend` безопасно переносит его в карантин и удаляет после освобождения.
- **Fallback при удалённых исходных обоях или стиле**: если временный файл обоев (например, Windows Spotlight) или старая тема пользователя были удалены после применения XP, при восстановлении `DesktopBackend` аккуратно подставляет стандартные обои Windows (`img0.jpg`/сплошной цвет) и `aero.msstyles` вместо остановки отката.
- **Автовозврат перед обновлением и удалением**: встроенное обновление и деинсталлятор WinMim автоматически восстанавливают стандартное оформление Windows перед заменой или удалением файлов программы.

## Дополнительно: свой пользовательский пакет XP

Обычным пользователям это не требуется — **Подготовить тему** скачивает проверенный пакет `WinMim-XP-Pack-0.2.9.zip` автоматически. При желании подключить свой пакет можно через **Дополнительно → Компоненты → Выбрать пакет XP (ZIP / manifest.json)…** или через CLI:

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip"
.\build\cli\AeroForge.Cli.exe xp-pack-info
```
