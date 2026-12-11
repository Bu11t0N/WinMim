# Профиль Windows XP (Luna)

[English](XP-IMPLEMENTATION.md) · [Главная](../README.ru.md) · [Руководство пользователя](USER-GUIDE.ru.md) · [Восстановление](RECOVERY-AND-TROUBLESHOOTING.ru.md)

Профиль **Windows XP** превращает рабочий стол **Windows 10 x64 (сборки 19041–19045: 2004–22H2 и LTSC 2021)** в цельное окружение Windows XP Luna с полным откатом через транзакционный журнал.

---

## 1. Что именно преобразуется

| Область системы | Компоненты и настройки |
| --- | --- |
| **Рамки окон и Win32-контролы** | `winmim-classic-frames` (`0.4.0`, `basicThemed=1`, проверяет `IsThemeActive()` и `STAP_ALLOW_NONCLIENT`) + `fix-basic-caption-text` + ваш совместимый с Windows 10 стиль `Luna.msstyles` через `SecureUxTheme 4.0.0`. Выставляются шрифты `Trebuchet MS` (заголовки) и `Tahoma` (интерфейс), метрики XP (`PaddedBorderWidth=0`) и системная палитра XP. |
| **Цветовые схемы** | Поддержаны **Luna Blue** (`NormalColor`), **Olive Green / Оливковая** (`Homestead`) и **Silver / Серебристая** (`Metallic`) — синхронно в палитре (`XpAppearance`), теме панели задач `RetroBar` и вариации `Open-Shell`. |
| **Проводник (Explorer)** | `aerexplorer` (без Ribbon, с классическим заголовком и значком окна, кнопкой «Вверх», старым поиском, компактной адресной строкой, классической группировкой дисков, без закреплений Quick Access и 6 лишних папок в «Моём компьютере»), `classic-explorer-treeview` (дерево папок XP с градиентным заголовком и hot-tracking), `classic-explorer-statusbar`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, всегда включённая строка меню (`AlwaysShowMenus=1`), открытие в «Мой компьютер» (`LaunchTo=1`). |
| **Панель задач и трей** | `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver`) с панелью быстрого запуска (`explorer.exe`, `notepad.exe`), `win32-tray-clock-experience`, классический ползунок громкости (`EnableMtcUvc=0`), отключение Центра уведомлений Win10 (`DisableNotificationCenter=1`), скрытие Quick Access (`HubMode=1`), скрытие поля поиска, кнопки «Просмотр задач» и панели «Люди». |
| **Меню «Пуск»** | `Open-Shell 4.4.198` в двухколоночном режиме XP (`Classic2`, встроенный скин `Windows XP Luna` или ваш `.skin` из пакета) с локализацией под язык WinMim (RU/EN: Программы, Мои документы, Недавние документы, Мои рисунки, Моя музыка, Мой компьютер, Сетевое окружение, Панель управления, Принтеры и факсы, Справка и поддержка, Поиск, Выполнить, Выход из системы, Выключение). |
| **Рабочий стол, Alt+Tab и диалоги** | Нативный XP-переключатель `Alt+Tab` (`AltTabSettings=1`), автоматический показ значков «Мой компьютер», «Мои документы» и «Сетевое окружение» на рабочем столе, тени подписей значков XP (`ListviewShadow=1`), светлая тема без прозрачности, `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, `disable-office-hotkeys`, а также обои Bliss, иконки (`icon-resource-redirect`), курсоры и звуки XP из вашего пакета. |

### Честные ограничения (что остаётся от Windows 10)
- **Экран загрузки, экран входа (`LogonUI.exe`) и `Ctrl+Alt+Del`:** не затрагиваются ради стабильности загрузки ОС.
- **Современные приложения со своими рамками и UWP:** браузеры Chromium/Electron, приложения Microsoft Store и отдельные страницы «Параметров» Win10 рисуют собственный интерфейс.
- **Синяя панель задач Проводника XP (Common Tasks) и старая панель кнопок:** Проводник использует классическое дерево папок и строку меню вместо WebView-панели задач XP.
- **Диспетчер задач и диалог выключения:** остаются штатными от Windows 10.

---

## 2. Как подключить пакет ресурсов Windows XP

WinMim **не включает** проприетарные файлы Microsoft и сторонние порты `.msstyles`. Обязательно нужен только совместимый с Windows 10 файл `.msstyles` (например, порт Luna10) — обои, иконки, курсоры, звуки, скин меню `.skin` и библиотеки иконок `Resources/` **опциональны** (чем полнее пакет, тем ближе итог к оригинальной XP).

### Способ 1 — Прямой импорт ZIP в интерфейсе (самый простой)

1. Положите совместимый с Windows 10 файл `Luna.msstyles` (и, при желании, `Bliss.jpg`, `.ico`, `.cur`, `.wav`, `.skin`) в обычный `.zip`-архив.
2. В **WinMim Preview** выберите **Windows XP** и нажмите **Выбрать пакет XP (ZIP / manifest.json)…**.
3. Укажите ваш `.zip`-файл. WinMim автоматически:
   - проверит все файлы (только resource-only PE с `AddressOfEntryPoint == 0`, корректные ICO/CUR/WAV, защита от выхода за пределы каталога и лимиты размера);
   - сгенерирует `manifest.json` с контрольными суммами SHA-256 (если его нет в архиве);
   - сохранит пакет в новый неизменяемый подкаталог `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\Imported\pack-<hash>-<id>` (не удаляя ранее импортированный активный `.msstyles`);
   - обновит `selected-pack.json` только после успешной полной проверки.

### Способ 2 — Сборка полного пакета через `tools/pack_xp_theme.py`

Если у вас есть порт `Luna.msstyles` под Windows 10 и файлы оригинальной Windows XP (`shell32.dll`, `user32.dll`, `notepad.exe`, `C:\Windows\Media\*.wav`, `Bliss.jpg`), запустите `tools/pack_xp_theme.py` из корня репозитория. Файлы XP читаются строго как данные и **никогда не исполняются**.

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

| Параметр | Обязателен | Назначение |
| --- | --- | --- |
| `--luna PATH` | Да | Файл `.msstyles` или распакованная папка с темой Luna |
| `--output DIR` | Да | Выходная папка для готового пакета и `manifest.json` |
| `--zip FILE` | Нет | Дополнительно создать `.zip` для импорта через GUI/CLI |
| `--color NAME` | Нет | `NormalColor` (Синяя, по умолчанию), `Homestead` (Оливковая) или `Metallic` (Серебристая) |
| `--size NAME` | Нет | Размер стиля (по умолчанию `NormalSize`) |
| `--wallpaper FILE` | Нет | Файл обоев (`.jpg`, `.png`, `.bmp`) |
| `--menu-skin FILE` | Нет | Скин меню Open-Shell `.skin` (resource-only PE) |
| `--icons DIR` | Нет | Папка с именованными `.ico` (`computer.ico`, `documents.ico`, `network.ico`, `recycle-empty.ico`, `recycle-full.ico`, `programs.ico`, `settings.ico`, `search.ico`, `help.ico`, `run.ico`, `shutdown.ico`, `start.ico`, `printers.ico`, `folder-closed.ico`, `notepad.ico` и др.) |
| `--cursors DIR` | Нет | Папка с именованными `.cur` (`Arrow.cur`, `Wait.cur`, `Hand.cur`, `IBeam.cur`, …) |
| `--sounds DIR` | Нет | Папка со звуками `Windows XP *.wav` |
| `--shell32 FILE` | Нет | Извлечь стандартные значки XP из вашего XP `shell32.dll` |
| `--user32 FILE` | Нет | Извлечь стандартные курсоры XP из вашего XP `user32.dll` |
| `--notepad FILE` | Нет | Извлечь значок Блокнота из вашего XP `notepad.exe` |

### Способ 3 — Импорт через CLI

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip" --color NormalColor
.\build\cli\AeroForge.Cli.exe xp-pack-info
```

---

## 3. Порядок поиска пакета и формат `manifest.json`

При выборе Windows XP WinMim ищет пакет в следующем порядке:
1. Путь из `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\selected-pack.json` (задаётся через GUI/CLI).
2. `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\manifest.json`.
3. `%LOCALAPPDATA%\WinMim\Packs\WindowsXP` по встроенному эталонному манифесту (`content/xp/pack-reference.json`).
4. `C:\AeroForgeLab\PrivateAssets\WindowsXP` (совместимость со старым стендом, если папка существует).

Минимальный пример корректного `manifest.json`:
```json
{
  "schemaVersion": 1,
  "build": 0,
  "source": "Personal Luna pack",
  "license": "Personal use only",
  "style": "Luna/Luna.msstyles",
  "color": "NormalColor",
  "size": "NormalSize",
  "wallpaper": "Luna/Bliss.jpg",
  "icons": {},
  "sounds": {},
  "cursors": {},
  "files": [
    { "name": "Luna/Luna.msstyles", "sha256": "<64-символьный sha256>" },
    { "name": "Luna/Bliss.jpg", "sha256": "<64-символьный sha256>" }
  ]
}
```

---

## 4. Применение и откат XP

1. Запустите **WinMim Preview** от обычного пользователя.
2. Выберите **Windows XP** → нажмите **Подготовить тему** для установки `Open-Shell 4.4.198` и `SecureUxTheme 4.0.0`.
3. **Перезагрузите Windows** после установки `SecureUxTheme`.
4. Выберите или импортируйте пакет XP, нажмите **Проверить требования**, затем **Применить**.
   - Если системные параметры (`machine-xp`: классическая громкость, отключение Центра уведомлений, `HubMode=1`) ещё не были настроены ранее, WinMim применит их с запросом UAC.
5. Для полного возврата нажмите **Восстановить прежнее оформление** или выполните `WinMim.exe --restore-theme`. Откат XP удаляет только записи владельца `machine-xp` и не трогает чужие записи `machine-seven`.
