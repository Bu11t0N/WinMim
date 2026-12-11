# Справочник CLI и флагов запуска

[English](CLI-REFERENCE.md) · [Главная](../README.ru.md) · [Руководство пользователя](USER-GUIDE.ru.md)

В поставку WinMim входят два исполняемых файла:
- **`WinMim.exe`** — графический интерфейс, точка аварийного восстановления и встроенные утилиты.
- **`AeroForge.Cli.exe`** — консольный контроллер, диагностика и точечный помощник для повышенных операций.

---

## 1. Флаги запуска `WinMim.exe`

| Команда | Назначение |
| --- | --- |
| `WinMim.exe` | Открывает основное окно **Оформления** |
| `WinMim.exe --advanced` | Открывает окно сразу с развёрнутыми дополнительными вкладками |
| `WinMim.exe --restore-theme` | Восстанавливает любой активный профиль XP, Classic или Windows 7 |
| `WinMim.exe --restore-classic` | Восстанавливает только активный профиль Classic или Windows XP |
| `WinMim.exe --retro-files [папка]` | Запускает файловый менеджер **WinMim Files** (с опциональной стартовой папкой) |
| `WinMim.exe --taskbar-properties` | Открывает классический диалог свойств панели задач |
| `WinMim.exe --switcher` | Открывает встроенный переключатель окон |
| `WinMim.exe --resume-shell` | Вызывается автозапуском (`HKCU\...\Run\AeroForge`) при входе в Windows для проверки и возобновления активного профиля, Windhawk и RetroBar |

---

## 2. Команды `AeroForge.Cli.exe`

Общие опции там, где применимы: `--content DIR`, `--root DIR`, `--state DIR`. Все изменяющие команды требуют флаг `--accept-experimental`.

### Диагностика и проверка целостности
| Команда | Назначение |
| --- | --- |
| `diagnose` | Выводит JSON со сборкой ОС, ревизией, архитектурой, статусом администратора и наличием сторонних Windhawk/Revert8Plus |
| `verify` | Проверяет SHA-256 всех модулей каталога и файлов движка Windhawk (`[]` = ошибок нет) |
| `shell-status` | Показывает, запущен ли движок Windhawk, и живой статус (`Loaded`/`Loading`) модулей в `explorer.exe` |
| `desktop-inspect` | Считывает текущий визуальный стиль и обои без изменения системы |

### Подготовка зависимостей и пакеты XP
| Команда | Назначение |
| --- | --- |
| `prepare-theme --target ID --accept-experimental` | Скачивает, проверяет по SHA-256 и устанавливает зависимости (`Open-Shell`, `SecureUxTheme`) для профиля (`windows-95`, `windows-xp`, `windows-7`, …) |
| `xp-import --zip FILE [--color NormalColor\|Homestead\|Metallic]` | Безопасно импортирует ZIP-пакет Luna в новый неизменяемый подкаталог `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\Imported\`, проверяет ресурсы, при необходимости генерирует `manifest.json` и выбирает пакет |
| `xp-pack-info` | Выводит JSON со сводкой, путём, темой RetroBar и манифестом подключённого пакета XP |
| `prepare-resource --package FILE [--archive FILE]` | Готовит утверждённый `ResourcePackage` (JSON + опциональный локальный ZIP) в постоянный кеш ресурсов |
| `clear-resource-cache --package FILE` | Очищает кешированный ZIP-архив, не затрагивая уже распакованные ресурсы |

### Классические профили и Windows XP
| Команда | Назначение |
| --- | --- |
| `classic-inspect` | Показывает активный профиль Classic/XP и список всех классических тем |
| `classic-check [--target ID]` | Проверяет требования ОС, зависимостей и пакета XP (код возврата `0` — готово, `2` — есть незакрытые требования) |
| `classic-apply --target ID --accept-experimental` | Применяет профиль Classic или Windows XP (`windows-95`, `windows-nt4`, `windows-98`, `windows-98se`, `windows-me`, `windows-2000`, `windows-xp`) |
| `classic-restore --accept-experimental` | Откатывает активный профиль Classic или Windows XP |
| `classic-session-inspect [--session N]` | Считывает текущий SDDL-дескриптор объекта `ThemeSection` |
| `classic-session-apply --session N --accept-experimental` | *(С повышением прав)* Ограничивает чтение `ThemeSection` для включения классической отрисовки |
| `classic-session-restore --session N --accept-experimental` | *(С повышением прав)* Восстанавливает исходный DACL `ThemeSection` из журнала сеанса |

### Windows 7 и системные параметры (HKLM)
| Команда | Назначение |
| --- | --- |
| `seven-check` | Проверяет требования профиля Windows 7 (зависимости, OpenGlass, стиль/обои/кнопка, модули) |
| `seven-apply [--no-restart-explorer] --accept-experimental` | Применяет профиль Windows 7 |
| `seven-restore --accept-experimental` | Откатывает профиль Windows 7 |
| `machine-seven-inspect` | Считывает 3 управляемых параметра HKLM (`DisableNotificationCenter`, `EnableMtcUvc`, `HubMode`) |
| `machine-seven-apply [--profile machine-seven\|machine-xp] --accept-experimental` | *(С повышением прав)* Применяет 3 параметра HKLM от имени указанного владельца |
| `machine-seven-restore [--profile machine-seven\|machine-xp] --accept-experimental` | *(С повышением прав)* Откатывает записи HKLM, принадлежащие указанному владельцу (или все активные записи, если `--profile` не указан) |

### Низкоуровневое управление модулями и панелью задач
| Команда | Назначение |
| --- | --- |
| `plan --profile seven\|vista\|basic\|classic\|windows95\|windowsxp [--modules id,id]` | Строит предпросмотр плана развёртывания Windhawk, блокеров и предупреждений |
| `stage --profile ID --accept-experimental` | Разворачивает файлы/INI Windhawk при остановленном движке (без его запуска) |
| `history` | Показывает историю журналов развёртывания Windhawk |
| `rollback --receipt ABSOLUTE_PATH` | Откатывает последнюю транзакцию Windhawk |
| `taskbar-get` | Считывает текущие настройки панели задач |
| `taskbar-set --preferences FILE --accept-experimental` | Обновляет параметры панели задач для активного профиля Windows 7 |
