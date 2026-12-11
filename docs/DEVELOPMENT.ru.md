# Сборка, тестирование и архитектура

[English](DEVELOPMENT.md) · [Главная](../README.ru.md) · [Как помочь проекту](../CONTRIBUTING.ru.md)

---

## 1. Требования к окружению разработки

На 64-разрядной Windows установите:
- **.NET 10 SDK** (см. `global.json` и `Directory.Build.props`)
- **Python 3.10+** (`pip install -r requirements-dev.txt`)
- **7-Zip** (нужен при первом запуске `-PrepareNative` для распаковки закреплённого тулчейна LLVM и движка Windhawk)
- *(Опционально, для MSI)* **WiX Toolset 6.0.2** (`WixToolset.UI.wixext` и `WixToolset.Netfx.wixext`, см. [`.github/workflows/validate.yml`](../.github/workflows/validate.yml))

---

## 2. Команды сборки и проверки

В PowerShell из корня репозитория:

```powershell
python -m pip install -r requirements-dev.txt

# Первая сборка: готовит закреплённые Windhawk 1.7.3 и RetroBar v1.22.122,
# компилирует все C++ модули, собирает .NET 10 Release, гоняет Core-тесты и публикует app/cli.
.\tools\build.ps1 -PrepareNative

# Последующие сборки (если нативные DLL не менялись):
.\tools\build.ps1

# Python-тесты инструментов и сборщика XP-паков:
python -m unittest discover -s tests -p 'test_*.py'

# Проверка SHA-256, PE-архитектур и экспортов Wh_ModInit для всех 58 нативных DLL:
python tools/verify_native.py
```

### Перекомпиляция одного нативного C++ модуля
После правок в `src/WinMim.Native/winmim-classic-frames.wh.cpp` или `winmim-shell-behavior.wh.cpp` (и обновления версии в `tools/own_modules.py`, если она менялась):

```powershell
python tools/build_modules.py --only winmim-classic-frames
python tools/verify_native.py
```

Результаты сборки:
- Приложение: `build/app/WinMim.exe`
- CLI и elevated-помощник: `build/cli/AeroForge.Cli.exe`
- Логи компиляции C++: `build/native-logs/`
- Установщик MSI (через `tools/build-installer.ps1`): `build/installer/*.msi`

---

## 3. Структура репозитория

| Каталог | Назначение |
| --- | --- |
| `src/AeroForge.Core` | Ядро: профили (`AppearanceCatalog`, `ClassicThemes`, `Classic95Profile`, `DesktopProfile`), WAL `TransactionManager`, бэкенды (`WindowsBackend`, `DesktopBackend`, `RetroBarSettingsBackend`, `ClassicSession`, `MachineSeven`), `ShellHost` (portable Windhawk 1.7.3), `ThemePreparation`, `XpThemePack`, `XpCompatibility`, локализация `UiText` (RU/EN) |
| `src/AeroForge.App` | Графическое приложение WinForms + WPF (`WinMim.exe`), `NativeMainForm`, `RetroFileBrowser` (`WinMim Files`), `NativeTaskbarProperties`, `WindowSwitcher`, `ExtrasWindow` |
| `src/AeroForge.Cli` | Консольный интерфейс и точечный UAC-помощник (`AeroForge.Cli.exe`) |
| `src/WinMim.Native` | Собственные GPL-3.0 C++ модули Windhawk (`winmim-classic-frames.wh.cpp`, `winmim-shell-behavior.wh.cpp`) и сборочные `.inc.cpp`-дополнения |
| `vendor/windhawk-mods` | 38 закреплённых по коммиту (`3f110694...`) и SHA-256 сторонних исходников `.wh.cpp` |
| `content/` | Сгенерированный `catalog.json`, собранные `modules/{32,64}/*.dll`, закреплённые `runtime/` и `classic-runtime/`, эталонные манифесты (`content/xp/`, `content/classic95/`), тексты лицензий |
| `tools/` | Сборка и верификация (`build.ps1`, `build-installer.ps1`, `build_modules.py`, `prepare.py`, `own_modules.py`, `verify_native.py`) и утилиты сборки паков (`pack_xp_theme.py`, `import_xp_assets.py`, `import_classic95_icons.py`) |
| `tests/` | Юнит-тесты C# (`tests/AeroForge.Tests`), Python-тесты (`tests/test_*.py`), VM smoke-раннер (`tests/AeroForge.VmSmoke`) и нативные Win32-зонды (`tests/native/*.cpp`) |
| `installer/` | Манифест WiX v6 MSI (`WinMim.wxs`) |

---

## 4. Ключевые архитектурные решения

- **Журнал с опережающей записью (`Transactions.cs`):** каждая мутация файла, ключа реестра, визуального стиля, обоев, состояния панели задач или ACL сначала сохраняет `Before` в JSON, после записи сверяет результат с `ExpectedAfter`, а при откате не затирает внешние правки, помечая их как `Conflict`.
- **Изолированный движок Windhawk (`ShellHost.cs`, `ProfilePlanner.cs`):** portable Windhawk 1.7.3 разворачивается в `%LOCALAPPDATA%\AeroForge\Host`, перед запуском проверяет SHA-256 всех DLL/файлов движка, исключает критические системные процессы (`dwm.exe`, `winlogon.exe`, `consent.exe`, `LogonUI.exe` и др.) и процессы восстановления WinMim, а на время переходов останавливает `explorer.exe`.
- **Нативные классические и XP-рамки (`winmim-classic-frames.wh.cpp` v0.4.0):** отключает неклиентский рендеринг DWM (`DWMNCRP_DISABLED`) для видимых верхнеуровневых окон с заголовком на Windows 10 x64 (`19041–19045`). В режиме XP (`basicThemed=1`) предварительно проверяет `IsThemeActive()` и `STAP_ALLOW_NONCLIENT`, а в `explorer.exe` перехватывает `DwmIsCompositionEnabled`, `DwmExtendFrameIntoClientArea` и `SetWindowTheme` для навигационного ReBar.
- **Классическая тема без инъекции в `winlogon` (`ClassicSession.cs`):** для профилей 95–2000 меняется только DACL объекта ядра `\Sessions\<id>\Windows\ThemeSection` текущего сеанса входа с привязкой резервной копии SDDL к SID сессии (`S-1-5-5-...`).
- **Разделение владельцев системных настроек (`MachineSeven.cs`):** управляет 3 разрешёнными ключами HKLM (`DisableNotificationCenter`, `EnableMtcUvc`, `HubMode`) в `C:\ProgramData\WinMim\MachineState` с раздельными идентификаторами `machine-xp` и `machine-seven`, благодаря чему откат XP никогда не затрагивает настройки Windows 7 или CLI.
- **Неизменяемое хранилище импортированных XP-паков (`XpThemePack.cs`):** `ImportZip` сохраняет каждый импорт в уникальный каталог `Imported\pack-<sha12>-<guid8>`, проверяет resource-only PE (`AddressOfEntryPoint == 0`) и обновляет `selected-pack.json` только после полной валидации, не удаляя активный `.msstyles`.

---

## 5. Регламент проверки в ВМ

Автоматическая сборка и тесты никогда не применяют темы и не запускают Windhawk на машине разработчика. Любое изменение оболочки проверяется в отдельной ВМ Windows 10 x64 со снимком:
1. Зафиксируйте сборку/UBR, редакцию Windows, DPI, разрешение, версии зависимостей и коммит WinMim.
2. Пройдите цикл **Подготовка → Перезагрузка (после SecureUxTheme) → Импорт/выбор XP-пака → Применение → Повторное применение / Повторный импорт → Перезагрузка (`--resume-shell`) → Восстановление (`--restore-theme`)**.
3. Проверьте журнал событий `Application` на отсутствие падений `explorer.exe` (`Event ID 1000`) за весь цикл.
4. Для проверки рамок окон используйте `tests/native/xp-controls-probe.cpp` (x86 и x64, обычный режим и `--client-theme-only`) и сравните с эталоном `--xp-reference` на Windows XP SP3.
