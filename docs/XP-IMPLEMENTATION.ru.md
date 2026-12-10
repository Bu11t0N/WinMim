# Профиль Windows XP (Luna)

[English](XP-IMPLEMENTATION.md) · [WinMim на GitHub](https://github.com/Bu11t0N/WinMim)

Профиль Windows XP в WinMim 0.1.7 Preview рассчитан на Windows 10 x64 (19041–19045). Полный цикл применения и восстановления в виртуальной машине для этой сборки ещё предстоит проверить.

## Что преобразуется

- **Рамки окон и контролы**: `winmim-classic-frames` (`basicThemed=1`) + `fix-basic-caption-text` + ваш визуальный стиль `Luna.msstyles` через `SecureUxTheme 4.0.0` (поддерживаются схемы `NormalColor` / Blue, `Homestead` / Olive Green и `Metallic` / Silver).
- **Проводник (Explorer)**: `aerexplorer` (без Ribbon, с классическим заголовком, кнопкой «Вверх», группировкой дисков, старым поиском и без папок Quick Access/3D Objects), `classic-explorer-treeview` (дерево папок XP с градиентным заголовком и hot-tracking), `classic-explorer-statusbar` (классическая строка состояния), `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, всегда включённое меню (`Файл/Правка/Вид`).
- **Панель задач и трей**: `RetroBar` (тема `Windows XP Blue` / `Olive Green` / `Silver` с Quick Launch), `win32-tray-clock-experience`, классический регулятор громкости (`EnableMtcUvc=0`), отключение Центра уведомлений Win10 (`DisableNotificationCenter=1`), скрытие поля поиска, кнопки «Просмотр задач» и панели «Люди».
- **Меню «Пуск»**: `Open-Shell 4.4.198` в двухколоночном стиле XP (`Classic2`, скин `Windows XP Luna` или ваш `.skin` из пакета) с локализованными пунктами под выбранный язык WinMim (RU/EN).
- **Рабочий стол, диалоги и переходы**: нативный XP-переключатель `Alt+Tab` (`AltTabSettings=1`), показ значков «Мой компьютер», «Мои документы» и «Сетевое окружение» на рабочем столе, светлая тема без прозрачности, `msg-box-font-fix` в стиле `xp`, `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel` и `win7-legacy-applet-restorer`, а также обои Bliss, иконки, курсоры и звуки из вашего пакета XP.

## Как подключить пакет ресурсов Windows XP

WinMim не включает проприетарные файлы Microsoft и сторонние `.msstyles`. Подключить свой пакет можно тремя способами:

### Способ 1 — Импорт ZIP прямо в интерфейсе WinMim
1. Подготовьте ZIP-архив с совместимым для Windows 10 файлом `Luna.msstyles` (например, порт Luna10) и, при желании, обоями `Bliss.jpg`, иконками (`computer.ico`, `documents.ico`, `network.ico`, `recycle-empty.ico`, `recycle-full.ico`, `start.ico`, `folder-closed.ico`, `notepad.ico` и др.), курсорами (`.cur`), звуками (`.wav`) и скином Open-Shell (`.skin`).
2. В WinMim выберите **Windows XP** → нажмите **Выбрать пакет XP (ZIP / manifest.json)…** и укажите ZIP-архив.
3. WinMim автоматически проверит все ресурсы (только resource-only PE без исполняемого кода, корректные ICO/CUR/WAV), сгенерирует `manifest.json` с SHA-256 и подключит пакет.

### Способ 2 — Сборка полного пакета из файлов Luna и оригинальной Windows XP
Из корня репозитория запустите `tools/pack_xp_theme.py` (файлы XP читаются строго как данные и никогда не исполняются):

```powershell
python tools/pack_xp_theme.py `
  --luna "D:\MyAssets\Luna10" `
  --wallpaper "D:\MyAssets\Bliss.jpg" `
  --shell32 "D:\MyAssets\XP\shell32.dll" `
  --user32 "D:\MyAssets\XP\user32.dll" `
  --notepad "D:\MyAssets\XP\notepad.exe" `
  --sounds "D:\MyAssets\XP\Media" `
  --color NormalColor `
  --output "$env:LOCALAPPDATA\WinMim\Packs\WindowsXP" `
  --zip "D:\MyAssets\WinMim-XP-Pack.zip"
```

Минимально достаточно только `--luna` (папка или файл `.msstyles`) — иконки, курсоры, звуки, обои и скин меню опциональны.

### Способ 3 — Через CLI
```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip" --color NormalColor
.\build\cli\AeroForge.Cli.exe xp-pack-info
```

## Применение и восстановление

1. Запустите WinMim **от обычного пользователя (без прав администратора)**.
2. Выберите **Windows XP** и нажмите **Подготовить тему** (установит Open-Shell 4.4.198 и SecureUxTheme 4.0.0; после SecureUxTheme перезагрузите Windows).
3. Подключите пакет XP и нажмите **Применить**.
4. Для полного возврата Windows 10 нажмите **Восстановить прежнее оформление** или запустите `WinMim.exe --restore-theme`.
