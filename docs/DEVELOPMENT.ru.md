# Сборка и проверка WinMim

[English](DEVELOPMENT.md) · [Главная](../README.ru.md)

Установите в Windows .NET 10 SDK, Python 3.10 или новее и 7-Zip. В PowerShell из корня репозитория выполните:

```powershell
python -m pip install -r requirements-dev.txt
.\tools\build.ps1 -PrepareNative
python -m unittest discover -s tests -p 'test_*.py'
python tools/verify_native.py
```

Первая сборка подготавливает закреплённые версии Windhawk и RetroBar. При следующих сборках можно не указывать `-PrepareNative`, если подготовленные файлы не менялись.

Приложение собирается в `build/app/WinMim.exe`, а CLI — в `build/cli/AeroForge.Cli.exe`. Сборка MSI x64 с помощью WiX описана в [процессе Validate](../.github/workflows/validate.yml).

| Каталог | Содержимое |
| --- | --- |
| `src/AeroForge.App` и `src/AeroForge.Cli` | Графический и командный интерфейсы |
| `src/AeroForge.Core` | Профили, журнал состояния и восстановление |
| `src/WinMim.Native` и `vendor/windhawk-mods` | Модули оболочки и сторонние исходники |
| `tools` и `tests` | Сборка, упаковка и проверки |

Успешная сборка не означает, что тема работает. Применение и восстановление проверяйте в Windows-ВМ со снимком. При изменениях оболочки проверьте также восстановление после прерванного применения и после перезагрузки. Укажите номер сборки Windows, профиль и версии зависимостей.
