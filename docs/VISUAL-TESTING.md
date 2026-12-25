# OwnersClub — визуальная проверка

## Статус среды (W12B)

**Подтверждено:** W12 получил реальные WebApp PNG через браузер агента, локальный Vite и действующий Backend. Исторические материалы Android фиксируют запуск стандартного Android Emulator Pixel_7, устройство emulator-5554, Android 15 / x86_64, установку app-x86_64-debug.apk; архив HANDOFF также фиксирует replay fixture локального API. Документ ANDROID-RELEASE-ACCEPTANCE описывает последующий автономный холодный запуск внутреннего APK. Точный способ фонового запуска и принадлежность к конкретной модели в архиве не установлены.

**Текущая конфигурация Windows:** ANDROID_HOME и ANDROID_SDK_ROOT указывают на `C:\Users\Leonid\AppData\Local\Android\Sdk`. ADB — `platform-tools\adb.exe`, Emulator — `emulator\emulator.exe` внутри SDK. AEHD 2.2 доступен, platforms android-35/36, build-tools 35.0.0/35.0.1/37.0.0. ANDROID_AVD_HOME не задан; стандартный каталог `C:\Users\Leonid\.android\avd` и SDK\system-images отсутствуют. cmdline-tools отсутствуют. AVD не перечисляются, подключённых устройств в W12 не было.

**Не проверено:** следующий рецепт фонового AVD. LDPlayer установлен в `C:\LDPlayer\LDPlayer14` (adb.exe, ldconsole.exe, существующие виртуальные диски), но его совместимость, отсутствие видимого окна и изоляция не установлены. Не запускать существующий экземпляр владельца. Специализированный Android-инструмент не обнаружен в доступном каталоге средств; при наличии у будущего агента проверить его документацию, изоляцию, ABI, безопасность доступа и реальные PNG. Удалённые устройства требуют отдельного разрешения, особенно если APK содержит локальные тестовые логины.

## WebApp

1. Прочитать AGENTS.md, зафиксировать HEAD обеих копий и доступность API. Из `C:\App\WebApp` запустить `npm run dev -- --host localhost --port 5173 --strictPort` в собственной фоновой сессии. API по умолчанию https://sell-estate.onrender.com/api; при согласованной изолированной среде использовать VITE_API_BASE_URL. В W12 localhost:5173 прошёл CORS, 127.0.0.1 на другом порту — нет.
2. Использовать браузер агента или доступный headless Playwright. Открыть http://localhost:5173, штатно войти разрешённым тестовым аккаунтом или Demo; при необходимости попросить владельца выполнить вход в агентском окне. Не извлекать токены. Production — только чтение.
3. Через доступные роли/подписи нажимать элементы, проверять состояние после переходов, менять только сценарные параметры. Desktop 1920×1080 либо 1440×900; mobile 390×844. Playwright — viewport контекста и page.screenshot({path, type:'png'}), page.on('pageerror',...) и page.on('console',...) для ошибок, page.on('response',...) для неожиданных 4xx/5xx. В агентском браузере использовать его документированные screenshot/dev.logs/viewport, если доступны. Сбросить временный viewport. Не записывать секреты из консоли.
4. Проверить реально отображённые графики, загрузку, пустые данные, навигацию, Normal/Demo в отдельных разрешённых сессиях. Остановить собственный сервер после завершения.

## Android — рекомендуемая подготовка (требует разрешения)

Установить только Android SDK Command-Line Tools (Windows, около 150–200 MB загрузки) и `system-images;android-35;google_apis;x86_64` (ориентировочно 1–2 GB загрузки). Предусмотреть 10–20 GB свободного места с AVD и сборкой, уточнить размеры перед установкой. Emulator, platform-tools и AEHD уже доступны. Устанавливать из официального источника https://developer.android.com/studio#command-tools; распаковать так, чтобы существовал SDK\cmdline-tools\latest\bin\sdkmanager.bat; не перезаписывать другие SDK. Для лицензий/установки получить согласие владельца.

Официальные инструкции: [SDK Manager](https://developer.android.com/tools/sdkmanager), [AVD Manager](https://developer.android.com/tools/avdmanager), [Emulator CLI](https://developer.android.com/studio/run/emulator-commandline), [переменные](https://developer.android.com/tools/variables/).

Предварительная проверка и создание **собственного** постоянного тестового AVD (после разрешения; команды PowerShell):

```powershell
$sdk = 'C:\Users\Leonid\AppData\Local\Android\Sdk'
$adb = "$sdk\platform-tools\adb.exe"
$emu = "$sdk\emulator\emulator.exe"
$sm = "$sdk\cmdline-tools\latest\bin\sdkmanager.bat"
$am = "$sdk\cmdline-tools\latest\bin\avdmanager.bat"
& $emu -accel-check
& $emu -list-avds
& $adb devices -l
& $sm --sdk_root=$sdk --list
# После согласия владельца на установку и условия лицензий
& $sm --sdk_root=$sdk --install 'system-images;android-35;google_apis;x86_64'
& $am list device
# Использовать отдельный каталог; имя pixel_7 сверить с list device.
$env:ANDROID_AVD_HOME = 'C:\Users\Leonid\.android\ownersclub-avd'
New-Item -ItemType Directory -Force $env:ANDROID_AVD_HOME | Out-Null
'no' | & $am create avd -n OwnersClub_QA_API35 -k 'system-images;android-35;google_apis;x86_64' -d pixel_7
& $emu -list-avds
```

Повторно использовать AVD, не пересоздавать и не применять -wipe-data. Перед запуском сверить занятые порты и список устройств; пример использует свободные 5560/5561. Проверить, что имя AVD собственное.

```powershell
$serial = 'emulator-5560'
$env:ANDROID_AVD_HOME = 'C:\Users\Leonid\.android\ownersclub-avd'
$run = Start-Process -FilePath $emu -ArgumentList @('-avd','OwnersClub_QA_API35','-port','5560','-no-window','-no-audio','-no-boot-anim','-no-snapshot','-gpu','swiftshader_indirect') -WindowStyle Hidden -PassThru
& $adb devices -l
# Повторять каждые 5–10 секунд, ограничить ожидание 5 минут:
& $adb -s $serial shell getprop sys.boot_completed
& $adb -s $serial shell getprop ro.product.cpu.abilist
& $adb -s $serial shell wm size
```

Если GPU-режим отсутствует, сверить `& $emu -help-gpu` и попробовать поддерживаемый software-режим. Если запуск не удался, проверить журнал запуска и свободный порт, AEHD и образ. Не менять драйверы или гипервизор самостоятельно. Offline — дождаться boot; при сохранении ошибки завершить только свой экземпляр и повторить холодный запуск. Не использовать adb kill-server, который может затронуть чужие устройства.

## APK и управление

Текущий ARM64 InternalQA — `C:\App\InvestorApp\android\app\build\outputs\apk\internalQa\app-arm64-v8a-internalQa.apk`, 30.9.6-internal, code 17, package com.investorapp. ARM64-only нельзя считать совместимым с x86_64; native bridge зависит от образа. Для надёжности после разрешения на тестовую сборку использовать из `C:\App\InvestorApp\android`:

```powershell
.\gradlew.bat :app:assembleInternalQa -PreactNativeArchitectures=x86_64
```

Ожидаемый файл app\build\outputs\apk\internalQa\app-x86_64-internalQa.apk. Проверить output-metadata.json, SHA-256, aapt dump badging, наличие lib/x86_64 и assets/index.android.bundle в ZIP APK, подпись через apksigner verify. Сборка x86_64 для теста, не релизный APK. Существующий ARM64 APK при необходимости сохранить вне каталога сборки с проверкой SHA; локальная подпись и быстрые входы остаются под управлением владельца. Внутренний вариант содержит bundle, Metro не нужен.

```powershell
& $adb -s $serial install -r 'C:\App\InvestorApp\android\app\build\outputs\apk\internalQa\app-x86_64-internalQa.apk'
& $adb -s $serial shell monkey -p com.investorapp -c android.intent.category.LAUNCHER 1
& $adb -s $serial shell uiautomator dump /sdcard/ownersclub-ui.xml
# Только после входа/на экранах без секретов:
& $adb -s $serial pull /sdcard/ownersclub-ui.xml "$env:TEMP\ownersclub-ui.xml"
# Координаты брать из текущего PNG или bounds XML, не угадывать.
& $adb -s $serial shell input tap <X> <Y>
& $adb -s $serial shell input swipe <X1> <Y1> <X2> <Y2> 350
& $adb -s $serial shell input keyevent 4
```

Войти штатно разрешённым тестовым аккаунтом; использовать существующий разрешённый быстрый вход, если он есть. Если нет, согласовать защищённый ввод с владельцем; не выводить пароль в shell/ADB аргументах или журнале. Ошибка INSTALL_FAILED_NO_MATCHING_ABIS означает несовпадение ABI; INSTALL_FAILED_UPDATE_INCOMPATIBLE — несовпадение подписи, не удалять данные без разрешения. Unable to load script — проверить встроенный bundle/вариант. При сетевой ошибке проверить доступность HTTPS, DNS и дату эмулятора; не обходить TLS. Ошибки приложения — `adb -s <serial> logcat -d -s AndroidRuntime ReactNativeJS` с фильтрацией секретов.

Сохранять бинарный PNG без PowerShell-перекодирования, например Python:

```python
import subprocess
from pathlib import Path
adb = r"C:\Users\Leonid\AppData\Local\Android\Sdk\platform-tools\adb.exe"
png = subprocess.check_output([adb, "-s", "emulator-5560", "exec-out", "screencap", "-p"])
assert png.startswith(b"\x89PNG\r\n\x1a\n")
Path(r"C:\App\docs\reviews\W12\screenshots\android\01-planner.png").write_bytes(png)
```

Просмотреть каждый PNG инструментом просмотра локальных изображений; проверить читаемость, отсутствие клавиатуры, ошибок, секретов. Сохранять оригинальное портретное разрешение. После проверки выйти из тестовой сессии при необходимости и завершить только свой экземпляр `& $adb -s $serial emu kill`; проверить исчезновение serial, при необходимости остановить только известный PID своего запуска. AVD оставить для следующих задач.

## Общие правила приёмки

- Не открывать окна на рабочем столе владельца и не использовать его телефон без разрешения.
- С главного экрана пройти фактический пользовательский маршрут. Проверить графики и интерактивность, состояние закрытой покупки, неполные данные и ошибки. Компиляция, Jest и Metro bundle не доказывают визуальную доступность.
- Реальные PNG, без макетов и искусственных финансовых данных. Сохранять исходные пропорции и оригиналы; PDF должен встраивать изображения без растягивания. Проверить PDF и ZIP.
- Исключить пароли, токены, персональные сведения, административную информацию. При необходимости безопасно обрезать копию PNG и документировать это.
- При недоступности основного инструмента проверить документированные альтернативы. Указать фактические команды, версию, SHA, источник данных и статус PASS/PARTIAL/BLOCKED.
- После запуска Luna дополнить этот документ фактически проверенными командами, AVD, ABI, результатами и ограничениями.

## Проверено в W12A

Установлены Command-Line Tools и system-images;android-35;google_apis;x86_64. Новый android.exe --no-metrics sdk --sdk=<SDK> install "<package>" установил образ. Старый sdkmanager --install разделил идентификатор по точкам с запятой. Использован прямой вызов android.exe. AVD OwnersClub_QA_API35 хранится в C:\Users\Leonid\.android\ownersclub-avd.

Из C:\App\tools\android-visual запустить Start-OwnersClubEmulator.ps1, сохранить PNG через Save-OwnersClubScreenshot.ps1 -Path <путь>, завершить Stop-OwnersClubEmulator.ps1. Проверены два холодных запуска с -no-snapshot, установка x86_64 InternalQA и шесть маршрутов. Stop исправлен для JSON дат PowerShell. Снимки и отчёт находятся в C:\App\docs\reviews\W12. Скрипты используют собственный serial emulator-5560 и проверку PID. Для сборки x86_64 использована команда Gradle выше.
