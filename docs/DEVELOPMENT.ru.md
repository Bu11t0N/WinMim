# Сборка и проверка WinMim

[English](DEVELOPMENT.md) · [Главная](../README.ru.md) · [Архитектурные приоритеты](../AGENTS.md)

Установите в Windows **.NET 10 SDK**, **Python 3.10+** и **7-Zip** (а также **WiX Toolset 6.x** для сборки `.exe`-установщика). В PowerShell из корня репозитория выполните:

```powershell
python -m pip install -r requirements-dev.txt
.\tools\build.ps1 -PrepareNative
python tools/verify_native.py
python -m unittest discover -s tests -p 'test_*.py' -v
```

Скрипт `.\tools\build.ps1` собирает все проекты .NET 10 и запускает полный набор C#-тестов (`tests/AeroForge.Tests`). Флаг `-PrepareNative` нужен при первой сборке или при обновлении нативных компонентов (Windhawk, RetroBar); далее его можно опускать.

## Результаты сборки и установщик (только `.exe`)

- **Настольное приложение:** `build/app/WinMim.exe` (иконка: `assets/branding/WinMim.ico`)
- **CLI:** `build/cli/AeroForge.Cli.exe`
- **Единый `.exe`-установщик (WiX Burn + загрузчик .NET 10):**
  ```powershell
  .\tools\build-installer.ps1 -Wix путь\к\wix.exe -Output build\installer\WinMim-Preview-4.0.400-x64-Setup.exe
  ```
  Релизы WinMim выпускаются только в формате единого `.exe`-установщика (`WinMim-Preview-<Версия>-x64-Setup.exe`): он содержит внутренний пакет установки без публикации отдельного `.msi`, использует локализованную тему RU/EN (`installer/WinMimBundleTheme.xml`, `WinMimBundleTheme*.wxl`), добавляет двуязычный дисклеймер и инструкцию по точке восстановления в `LICENSE.rtf`, задаёт `ARPPRODUCTICON` (`assets/branding/WinMim.ico`), предлагает флажки **«Создать ярлык на рабочем столе»** и **«Запускать WinMim при старте Windows»**, при необходимости сам ставит .NET 10 Desktop Runtime (x64), чисто обновляет предыдущую версию (`MajorUpgrade`) и перед удалением запускает `WinMim.exe --uninstall-restore --ui-level [WINMIM_BUNDLE_UI]` (возвращает оформление и предлагает удалить сторонние программы и файлы после освобождения `_MSIExecute`). Пакеты ресурсов (`content/xp/pack-source.json`, `content/seven/pack-source.json`) собираются скриптами `tools/pack_xp_theme.py` и `tools/pack_seven_theme.py`.

## Структура проекта

| Каталог / файл | Содержимое |
| --- | --- |
| `src/AeroForge.App` | Графический интерфейс, интеграция автообновления, диалоги (`--xp-shutdown`, `--display-properties`, `--retro-files`) и сценарии восстановления (`--restore-theme`, `--uninstall-restore`) |
| `src/AeroForge.Cli` | Командная строка (`AeroForge.Cli.exe`), диагностика, повышенный адаптер `machine-seven-*` и зеркала XP |
| `src/AeroForge.Core` | Профили оформления, транзакционный WAL-движок (`Transactions.cs`), механизмы отката, `AppUpdater`, `WinMimHttp`, `WinMimLog`, `ThemePreparation`, локализация (`Localization/ru.json`, `en.json`) |
| `src/WinMim.Native` и `vendor/windhawk-mods` | Нативные C++-модули Windhawk и исходники сторонних модов |
| `assets/branding` | Иконка приложения (`WinMim.ico` 16–256 px, `WinMim.png`, `WinMim-256.png`) |
| `installer` | Описания WiX (`WinMim.wxs` и `WinMimBundle.wxs`) |
| `tools` и `tests` | Скрипты сборки, упаковки установщика, генерации пакета XP, нативных проверок и тесты C#/Python |

## Архитектурные правила и проверка

При любой разработке соблюдайте строгий порядок **приоритета штатных механизмов** из [AGENTS.md](../AGENTS.md):
1. Восстановление сохранившегося оригинального кода и функциональности Windows.
2. Модификация штатных компонентов (через ресурсы, хуки и механизмы ОС).
3. Расширение штатных компонентов для возврата утраченной функциональности.
4. Создание собственных аналогов только при технической невозможности вариантов 1–3.

Успешная сборка и юнит-тесты не заменяют проверку в живой системе. Проверяйте «Применить», переключение тем XP, «Восстановить», откат перед автообновлением, обновление поверх прошлой версии и удаление в отдельной Windows 10 x64 ВМ (19041–19045) со снимком, включая сбойное восстановление и перезагрузку. Никогда не запускайте движок оболочки и не применяйте профили на основном ПК разработки во время тестов.

## Логи и диагностика

- **Логи приложения и операций пользователя:** `%LOCALAPPDATA%\AeroForge\Logs\winmim-yyyy-MM-dd.log` (ротация по 5 МиБ, хранение 14 дней / до 20 файлов)
- **Логи повышенного CLI и удаления (`--uninstall-restore`):** `%ProgramData%\WinMim\Logs\cli-yyyy-MM-dd.log` (с двойной записью при удалении)
- **Логи установщика:** `%TEMP%\WinMim-Setup*.log` (автоматически копируются в `%LOCALAPPDATA%\AeroForge\Logs\Installer` при запуске) и `%LOCALAPPDATA%\AeroForge\Logs\installer-*.log` при обновлении из приложения
- Быстрый доступ: **О программе → Открыть папку логов**, **Дополнительно → Восстановление → Открыть папку логов** или кнопка **Сохранить диагностику** (JSON включает `recentLogTail`).
