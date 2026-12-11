# Режим Windows XP

[English](XP-IMPLEMENTATION.md) · [WinMim на GitHub](https://github.com/Bu11t0N/WinMim)

Режим Windows XP в WinMim 0.1.8 Preview полностью преобразует Windows 10 x64 (19041–19045) в аутентичную Windows XP «из коробки» — без ручного поиска пакетов Luna, без сборки ZIP-архивов и без костыльных переключателей цветов внутри WinMim.

> Перед выпуском тега `v0.1.8` рекомендуется проверить полный цикл `Применить → переключение тем в Панели управления → Восстановить` в чистой ВМ Windows 10.

## Быстрый старт (без ручных действий)

1. Установите WinMim через **`WinMim-Preview-0.1.8-x64-Setup.exe`** — установщик сам проверит наличие **Microsoft .NET 10 Desktop Runtime (x64)** и автоматически скачает/установит его при необходимости.
2. Запустите WinMim **от обычного пользователя (без прав администратора)**.
3. Выберите **Windows XP** и нажмите **Подготовить тему**:
   - скачается и установится **Open-Shell 4.4.198** (официальный релиз, проверка SHA-256);
   - автоматически скачается и подключится проверенный **пакет ресурсов Windows XP** (`WinMim-XP-Pack-0.1.8.zip`, проверка SHA-256 по `content/xp/pack-source.json`);
   - скачается и установится **SecureUxTheme 4.0.0** (после установки один раз перезагрузите Windows).
4. После перезагрузки откройте WinMim и нажмите **Применить**.
5. Переключаться между темами **Windows XP (Синяя)**, **Windows XP (Оливковая)** и **Windows XP (Серебристая)** нужно так же, как в настоящей Windows XP — через **Панель управления Windows → Персонализация** (WinMim автоматически регистрирует все стили XP как стандартные `.theme`-файлы в `%LOCALAPPDATA%\Microsoft\Windows\Themes\`).
6. Для полного и чистого возврата Windows 10 нажмите **Восстановить прежнее оформление** или выполните `WinMim.exe --restore-theme`.

## Что преобразуется

- **Рамки окон и визуальные стили**: `winmim-classic-frames` v0.4.0 (`basicThemed=1`) + `fix-basic-caption-text` + `Luna.msstyles` (Синяя), `Homestead.msstyles` (Оливковая) и `Metallic.msstyles` (Серебристая) через `SecureUxTheme 4.0.0`, зарегистрированные в Панели управления Windows (`WinMim-XP-*.theme`).
- **Проводник (Explorer)**: `aerexplorer` (без Ribbon, классический заголовок, кнопка «Вверх», группировка дисков, старый поиск, скрыты «Быстрый доступ» и лишние папки «Этот компьютер»), `classic-explorer-treeview` (дерево папок XP с градиентным заголовком и hot-tracking), `classic-explorer-statusbar`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, `classic-file-picker-dialog` (классические диалоги «Открыть / Сохранить» XP) и строка меню (`Файл/Правка/Вид`).
- **Рабочий стол**: `classic-desktop-icons` (классическое выделение и отступы значков XP), классические значки рабочего стола («Мой компьютер», «Мои документы», «Сетевое окружение», «Корзина»), обои Bliss, курсоры и звуки Windows XP.
- **Панель задач и трей**: `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver` с Quick Launch), `win32-tray-clock-experience`, классический регулятор громкости (`EnableMtcUvc=0`), отключение Центра уведомлений Win10 (`DisableNotificationCenter=1`), скрытие поля поиска, кнопки «Просмотр задач» и панели «Люди».
- **Меню «Пуск»**: `Open-Shell 4.4.198` в двухколоночном стиле XP (`Classic2`, скин `WinMim XP.skin`) с локализацией RU/EN.
- **Диалоги и Панель управления**: нативный `Alt+Tab` XP (`AltTabSettings=1`), `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel`, `win7-legacy-applet-restorer` и `winmim-shell-behavior` v0.2.0 (перенаправление `ms-settings:` для Персонализации, Тем, Экрана, Мыши, Питания, Языка, Учётных записей и «О системе» в классические апплеты Панели управления).

## Дополнительно: свой пользовательский пакет XP

Обычным пользователям это не требуется — **Подготовить тему** скачивает полный пакет автоматически. При желании подключить свой пакет можно через **Дополнительно → Компоненты → Заменить пакет XP (ZIP / manifest.json)…** или через CLI:

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip"
.\build\cli\AeroForge.Cli.exe xp-pack-info
```
