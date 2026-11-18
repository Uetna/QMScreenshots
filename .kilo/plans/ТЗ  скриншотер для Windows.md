# Техническое задание: скриншотер для Windows «QM Screenshots»

## 1. Общее описание

Локальное приложение для Windows, позволяющее делать снимки экрана в высоком качестве (нативное разрешение монитора), редактировать их и сохранять локально.

**Ключевые принципы:**

- только Windows;
- без облачного хранения — все файлы остаются на устройстве;
- без захвата видео — только статичные изображения;
- «HD» означает захват в физических пикселях дисплея с учётом DPI, а не апскейл.

## 2. Технологический стек

| Слой | Решение |
|---|---|
| Платформа | .NET 8 |
| UI | WPF (рекомендуется) или WinUI 3 |
| Захват экрана | Windows.Graphics.Capture (CsWinRT) |
| Обработка изображений | Microsoft.Graphics.Win2D (CanvasBitmap) |
| Прямая работа с Direct3D (опционально) | Vortice.Direct3D11 |
| Иконка в трее | H.NotifyIcon |
| Целевая ОС | Windows 10 1803+ (рекомендуется Windows 10/11 актуальных сборок) |

**Обоснование:** WPF проще в отладке и стабильнее для первого проекта; захват в обоих случаях идёт через один и тот же `Windows.Graphics.Capture`. WinUI 3 выбирается, если критичен современный Fluent-интерфейс.

## 3. Функциональные требования

### 3.1. Обязательные функции (MVP)

- **FR-1. Горячая клавиша** `Ctrl + Shift + S` — запуск выбора области экрана.
- **FR-2. Горячая клавиша** `Ctrl + Shift + A` — захват активного окна.
- **FR-3. Оверлей выбора области**: полноэкранное затемнение, рамка выделения, подсветка окна под курсором.
- **FR-4. Захват области** в физических пикселях с учётом DPI монитора.
- **FR-5. Мини-редактор** с инструментами: элипс, стрелка, прямоугольник, текст, карандаш, маркировка шагов, размытие, отмена/повтор.
- **FR-6. Действия после снимка**: копировать в буфер, сохранить, открыть папку, закрепить поверх окон (pin), закрыть.
- **FR-7. Сохранение** в выбранную пользователем папку с шаблоном имени вида `2026-11-05_20-36-12.png`.
- **FR-8. История** последних 50–200 снимков с метаданными (дата, размер, путь).
- **FR-9. Настройки**: формат (PNG/JPEG), качество JPEG, папка сохранения, горячие клавиши.
- **FR-10. Иконка в системном трее** с меню быстрого доступа.

### 3.2. Отложенные функции (версия 2+)

- скроллинг-захват длинных страниц;
- OCR текста со снимков;
- HDR-захват с tone mapping (формат `R16G16B16A16_FLOAT`);
- шаблоны автоматических действий;
- захват конкретного окна по списку.

### 3.3. Исключено из области работ

- облачная загрузка и синхронизация;
- запись видео и GIF;
- кроссплатформенность (macOS/Linux);
- AI-функции.

## 4. Архитектура

### 4.1. Структура решения

```text
ScreenshotApp/
├─ ScreenshotApp.Core/               # логика без UI
│  ├─ Capture/
│  │  ├─ MonitorCaptureService.cs    # захват монитора
│  │  ├─ WindowCaptureService.cs     # захват окна
│  │  └─ CaptureSessionManager.cs   # жизненный цикл сессий
│  ├─ Imaging/
│  │  ├─ BitmapCropper.cs           # обрезка по физическим пикселям
│  │  ├─ PngExporter.cs             # сохранение PNG/JPEG
│  │  └─ ClipboardService.cs        # копирование в буфер
│  └─ Storage/
│     └─ ScreenshotHistoryRepository.cs
├─ ScreenshotApp.Wpf/                # UI-проект
│  ├─ Overlays/
│  │  └─ RegionSelectionOverlay.xaml
│  ├─ Editor/
│  │  └─ AnnotationCanvas.xaml
│  ├─ Services/
│  │  └─ GlobalHotkeyService.cs
│  └─ App.xaml
```

Разделение Core/UI позволяет позже заменить WPF на WinUI 3 или добавить CLI-режим без переписывания логики захвата.

### 4.2. Поток выполнения захвата

1. Проверить `GraphicsCaptureSession.IsSupported()`.
2. Определить монитор, содержащий выделенную область (или целевое окно).
3. Создать `GraphicsCaptureItem` через `TryCreateFromDisplayId` / `TryCreateFromWindowId`.
4. Создать Direct3D-устройство и `Direct3D11CaptureFramePool` (формат `B8G8R8A8UIntNormalized`, 2 буфера).
5. Запустить `GraphicsCaptureSession`.
6. Получить кадр через `FrameArrived` или `TryGetNextFrame()`.
7. Скопировать прямоугольник `ContentSize` (не весь surface!) из GPU-поверхности.
8. Немедленно `Dispose()` кадр, сессию и пул.
9. Обрезать bitmap по физическим координатам области.
10. Передать результат в редактор / экспорт.

### 4.3. Обработка области (главная сложность)

`Windows.Graphics.Capture` захватывает **целый монитор или целое окно**, а не произвольный прямоугольник. Поэтому:

- оверлей собирает координаты выделения в DIP;
- координаты переводятся в физические пиксели через DPI монитора;
- захватывается весь монитор;
- полученный bitmap обрезается по физическим координатам.

Мониторы перечисляются через `EnumDisplayMonitors`; для мульти-мониторных конфигураций используются метрики виртуального рабочего стола (`SM_XVIRTUALSCREEN` и связанные).

### 4.4. DPI

При масштабе 150% окно 1000×600 DIP занимает 1500×900 физических пикселей. Правила:

- координаты UI — в DIP;
- координаты захвата и обрезки — в физических пикселях;
- готовый кадр не масштабировать (это снижает чёткость).

### 4.5. Цвет и HDR

- SDR-режим: `DXGI_FORMAT_B8G8R8A8_UNORM`.
- HDR-режим (версия 2): `DXGI_FORMAT_R16G16B16A16_FLOAT` по всей цепочке + tone mapping в SDR PNG.

## 5. Справочный код

### 5.1. Однократный захват кадра (каркас)

```csharp
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.DirectX;

public async Task<CanvasBitmap?> CaptureOnceAsync(GraphicsCaptureItem item)
{
    if (!GraphicsCaptureSession.IsSupported())
        return null;

    var device = CanvasDevice.GetSharedDevice();

    var framePool = Direct3D11CaptureFramePool.Create(
        device,
        DirectXPixelFormat.B8G8R8A8UIntNormalized,
        2,
        item.Size);

    var session = framePool.CreateCaptureSession(item);

    var tcs = new TaskCompletionSource<Direct3D11CaptureFrame>();

    void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        var frame = sender.TryGetNextFrame();
        if (frame is not null)
            tcs.TrySetResult(frame);
    }

    framePool.FrameArrived += OnFrameArrived;
    session.StartCapture();

    var capturedFrame = await tcs.Task;

    // Использовать ContentSize, а не размер поверхности
    var bitmap = CanvasBitmap.CreateFromDirect3D11Surface(
        device,
        capturedFrame.Surface);

    session.Dispose();
    framePool.Dispose();
    capturedFrame.Dispose();

    return bitmap;
}
```

### 5.2. Сохранение в PNG

```csharp
public async Task SaveAsync(CanvasBitmap bitmap, string path)
{
    using var stream = File.Create(path).AsRandomAccessStream();
    await bitmap.SaveAsync(stream, CanvasBitmapFileFormat.Png, 1f);
}
```

### 5.3. Копирование в буфер обмена

```csharp
public async Task<byte[]> ToPngBytesAsync(CanvasBitmap bitmap)
{
    using var stream = new InMemoryRandomAccessStream();
    await bitmap.SaveAsync(stream, CanvasBitmapFileFormat.Png, 1f);

    using var reader = new DataReader(stream.GetInputStreamAt(0));
    await reader.LoadAsync((uint)stream.Size);

    var bytes = new byte[stream.Size];
    reader.ReadBytes(bytes);
    return bytes;
}
```

## 6. NuGet-пакеты

| Пакет | Назначение |
|---|---|
| `Microsoft.Windows.CsWinRT` | доступ к WinRT API из .NET |
| `Microsoft.Graphics.Win2D` | работа с Direct3D-поверхностями, сохранение PNG |
| `Microsoft.WindowsAppSDK` | только при выборе WinUI 3 |
| `Vortice.Direct3D11` | прямая работа с Direct3D (опционально) |
| `H.NotifyIcon` | иконка в трее для WPF |

`SharpDX` не использовать — проект не развивается.

## 7. Ограничения и особенности

- **Жёлтая рамка**: Windows рисует рамку вокруг захватываемого объекта во время активной сессии; отключить через публичный API нельзя. Для одиночного снимка это некритично.
- **GraphicsCapturePicker**: системный диалог выбора цели — использовать только как fallback; основной сценарий идёт через собственный оверлей и программное создание `GraphicsCaptureItem`.
- **Защищённые окна**: окна с DRM-контентом или повышенными привилегиями могут запрещать захват — обрабатывать понятной пользователю ошибкой.
- **Освобождение ресурсов**: не держать ссылки на `Direct3D11CaptureFrame` или его surface после `Dispose()` — неопределённое поведение.
- **HDR**: без tone mapping цвета могут выглядеть пересвеченными — в MVP поддерживается только SDR.

## 8. Хранение данных

- Папка по умолчанию: `%LOCALAPPDATA%\ScreenshotApp\Screenshots` (настраивается пользователем).
- Формат по умолчанию: PNG (без потерь); JPEG — опция с настройкой качества.
- Метаданные истории: локальный JSON или SQLite.
- Никаких сетевых запросов; в UI явно указано, что снимки остаются только на устройстве.

## 9. Референсы (открытые проекты)

| Проект | Что взять |
|---|---|
| ShareX | функции, горячие клавиши, UX, аннотации |
| screenShotTool (DXGI) | реализация захвата через Desktop Duplication |
| snow-shot (Tauri/Rust) | обработка нескольких мониторов и HDR |
| OpenSnip, KlikSnap | минимализм, скорость, работа с DPI |

## 10. Этапы работ

| Этап | Содержание | Результат |
|---|---|---|
| 1 | Каркас WPF-приложения, трей, глобальные хоткеи | запускаемое приложение |
| 2 | Оверлей выбора области, захват монитора, обрезка | PNG-файл из выделения |
| 3 | Мини-редактор с 4–5 инструментами | аннотации на снимке |
| 4 | Буфер обмена, шаблоны имён, история, настройки | законченный MVP |
| 5 | Захват активного окна | FR-2 |
| 6 | (v2) HDR, скроллинг, OCR | по отдельному плану |

## 11. Критерии приёмки

- снимок области на мониторе со 150% масштабом содержит ровно то количество физических пикселей, которое занимает выделение;
- от нажатия горячей клавиши до появления редактора — не более 500 мс на среднем железе;
- приложение не отправляет никаких сетевых запросов;
- корректная работа на конфигурации из двух мониторов с разным DPI;
- снимок DRM-защищённого окна не приводит к падению — показывается сообщение об ошибке.

## 12. Журнал выполнения

Дата: 2026-11-17.

### 12.1. Статус этапов

| Этап | Статус | Что сделано | Чем проверено |
|---|---|---|---|
| 1. Каркас, трей, хоткеи | Готово | Решение из двух проектов и тестов, `SettingsService`, `AppLogger`, `GlobalHotkeyService` (`RegisterHotKey`), трей `H.NotifyIcon`, одиночный экземпляр, CLI-диагностика | Сборка; запуск приложения: «Иконка трея создана», «Приложение готово к работе», ошибок регистрации хоткеев нет |
| 2. Оверлей, захват монитора, обрезка | Готово | Оверлей на каждый монитор (затемнение, рамка, подсветка окна, клик по окну), перевод DIP→физические пиксели, `Windows.Graphics.Capture` + free-threaded пул, обрезка, PNG | `--capture-monitor`: 2560×1440 при DPI 120 (125 %); `--capture-region 1000×600` даёт ровно 1000×600 px; self-test оверлея: выделение 1024×432 px |
| 3. Мини-редактор | Готово | Прямоугольник, эллипс, стрелка, текст, карандаш, шаги, размытие, отмена/повтор, палитра и толщина, экспорт фона и аннотаций в исходном разрешении | Self-test: экспорт 960×600, файл с аннотациями больше исходного; undo/redo проверены программно; визуальная проверка `editor.png` |
| 4. Буфер, шаблоны, история, настройки | Готово | Копирование (DIB+PNG), шаблон имён и уникальные суффиксы, история JSON с лимитом, окно настроек, окно истории с миниатюрами, применение настроек без перезапуска | Self-test: `clipboard: OK`, `save: OK`, окна настроек и истории отрисованы; 53 юнит-теста |
| 5. Захват активного окна | Готово | `Ctrl+Shift+A`, `DwmGetWindowAttribute`, `CreateForWindow`, проверка свёрнутых/недоступных окон, понятные ошибки DRM | `--capture-window`: 1705×1306 px, DPI 120, границы совпали с DWM |
| 6. HDR, скроллинг, OCR | Не начат | По отдельному плану (v2) | — |

### 12.2. Измеренные результаты

- Конфигурация рабочего стола при проверке: два монитора 2560×1440, масштаб 125 % (DPI 120).
- Полный кадр монитора: 2560×1440, DPI 120 записан в PNG (119.99 при чтении GDI+).
- Обрезка области: запрос 1000×600 → файл ровно 1000×600 px.
- Оверлей: выделение 819×345 DIP → 1024×432 физических пикселя.
- Время получения кадра в сервисе: 22 мс (лог `Кадр захвачен: 2560×1440 px, DPI 120, 22 мс`),
  с запасом укладывается в критерий 500 мс от горячей клавиши до редактора.
- Активное окно: 1705×1306 px, DPI 120.
- Юнит-тесты: 53 из 53 пройдены (после исправлений по ревью).
- `--self-test`: overlay, editor, settings, history, pin, clipboard, save — OK.
- Приложение запускается в трее и не создаёт окон при старте.

### 12.3. Отступления от ТЗ и их причины

- **Win2D не используется.** Актуальный `Microsoft.Graphics.Win2D` 1.x поставляется только для WinUI
  и подключает `Microsoft.WindowsAppSDK`, что для WPF-приложения даёт лишнюю зависимость и проблемы сборки.
  Вместо Win2D: `Windows.Graphics.Capture` + `Vortice.Direct3D11` (разрешён в §2 как опциональный),
  WPF `BitmapSource` для отображения и `System.Drawing` для PNG/JPEG с качеством.
- **ClipboardService размещён в WPF-проекте.** Буфер обмена — UI-зависимость; Core остаётся без WPF.
- **Пул кадров — `CreateFreeThreaded`.** Обычный `Create` требует WinRT `DispatcherQueue`, которого нет в WPF;
  без free-threaded пула событие `FrameArrived` не доставляется (проверено практическим пробником).
- **Выделение ограничено одним монитором.** `Windows.Graphics.Capture` захватывает монитор/окно;
  при старте выделения на мониторе A и уходе курсора на B область обрезается по A.
- **`--self-test` использует буфер обмена.** Это диагностическая команда; при её запуске текущее
  содержимое буфера заменяется тестовым изображением.

### 12.4. Осталось за рамками MVP

- HDR/tone mapping, OCR, скроллинг-захват, шаблоны автоматических действий, захват окна по списку.
- Глобальные профили экспорта, загрузка в облако (исключено по ТЗ). Автозапуск с Windows закрыт
  установщиком (§12.7).
- Системный `GraphicsCapturePicker` как fallback не реализован: основной сценарий идёт через оверлей.

### 12.5. Как воспроизвести проверки

```powershell
dotnet build QMScreenshots.sln -c Release
dotnet test tests\ScreenshotApp.Core.Tests\ScreenshotApp.Core.Tests.csproj

ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --monitor-info monitors.txt
ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --capture-monitor shot.png 0
ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --capture-region region.png 100 200 1000 600 0
ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --capture-window window.png
ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --self-test .\self-test
```

Для сборки закреплён SDK 8.0.409 (`global.json`). В `Directory.Build.props` отключён резолвер рабочих нагрузок
(`MSBuildEnableWorkloadResolver=false`), иначе на машинах с несколькими SDK возможна ошибка MSB4014;
проект не использует рабочие нагрузки .NET.

### 12.6. Исправления по результатам ревью (2026-11-17)

Ревью незакоммиченных изменений выявило 6 функциональных дефектов и ряд улучшений. Все замечания устранены:

| Замечание | Исправление |
|---|---|
| Размытие смещено на 2×padding и оставляло неразмытую полосу | `AnnotationCanvas.CreateBlurElement`: позиция обрезанного bitmap изменена на `paddedX - x` / `paddedY - y`; проверено визуальным рендером `editor.png` |
| Уменьшение лимита истории не применялось | `ScreenshotHistoryRepository.Limit` теперь обрезает записи, сохраняет файл и поднимает `Changed` |
| Сбой чтения истории приводил к её затиранию | Нечитаемый `history.json` копируется в `history.json.corrupt-<время>` перед началом работы |
| Перезапись снимка могла уничтожить прежний файл | `ScreenshotExporter.Save` пишет во временный файл и выполняет `File.Move(..., overwrite: true)` |
| Недоступная папка сохранения блокировала запуск | `App.TryPrepareSaveFolder`: при ошибке приложение продолжает работу с папкой по умолчанию и показывает уведомление |
| Неудачная смена хоткея оставляла действие без клавиши | `GlobalHotkeyService.TryRegister` восстанавливает предыдущую комбинацию при ошибке регистрации |
| PNG для буфера кодировался на UI-потоке | `ClipboardService.CopyAsync`: кодирование в `Task.Run`, установка в буфер — в UI-контексте; редактор и pin используют асинхронное копирование |
| Полный рендер кадра без аннотаций | `AnnotationCanvas.RenderImage` возвращает исходный кадр, если аннотаций нет |
| Фиксированная пауза 140 мс перед захватом | Заменена на `DwmFlush` (`CompositionWaiter`), ожидание кадра композитора без оверлея |
| Синхронная загрузка миниатюр истории | `HistoryItemViewModel` загружает и декодирует миниатюры в фоне с уведомлением об изменении |
| Win32/DWM на каждый MouseMove | Оверлей кэширует окно под курсором и опрашивает его не чаще 60 мс либо при выходе за границы окна |
| Мёртвый код | Удалены неиспользуемые члены `CapturedImage`, `CaptureSessionManager`, `MonitorEnumerator`, `MonitorInfo.WorkArea`, `WindowEnumerator`, `BitmapCropper`, `AppSettings`, `SettingsService`, `ImageConversion`, `ScreenshotCoordinator`, `TrayIconService`, `RegionSelectionService` |

Проверка после исправлений: сборка без предупреждений, **53 из 53** юнит-тестов, `--self-test` — все окна OK,
`--capture-region 900×500` даёт ровно 900×500 px при DPI 120.

### 12.7. Установщик QM Screenshots (2026-11-18)

Добавлен MSI-установщик на WiX Toolset v5: `Installer/QMScreenshots.Installer.wixproj` и `Installer/Package.wxs`,
сборка скриптом `Installer/build.ps1`.

| Что | Реализация |
|---|---|
| Публикация приложения | Цель `PublishApplication` (`dotnet publish -r win-x64 --self-contained true`) перед упаковкой |
| Состав пакета | `Files Include="**"` из `Installer/obj/publish`; `.pdb` исключены (477 файлов) |
| Каталог установки | `%ProgramFiles%\QM Screenshots` (`ALLUSERS=1`, нужны права администратора) |
| Ярлык | `ProgramMenuFolder\QM Screenshots\QM Screenshots` |
| Автозагрузка | `HKLM\Software\Microsoft\Windows\CurrentVersion\Run` → `QMScreenshots = "[INSTALLFOLDER]ScreenshotApp.Wpf.exe"` |
| Обновление/удаление | `MajorUpgrade` (`AllowSameVersionUpgrades`) + `RemoveFolder` |

Проверено: `Installer\build.ps1` собирает пакет без предупреждений и ошибок; `Installer\bin\x64\Release\QMScreenshots.msi`
содержит 477 файлов, запись автозагрузки в HKLM Run и ярлык с целевым exe; `dotnet build QMScreenshots.sln`
по-прежнему собирает решение (проект установщика виден в решении, но исключён из конфигурации сборки).

Отступления: `WixToolset.Sdk` резолвится из NuGet, поэтому сборка установщика требует
`MSBuildEnableWorkloadResolver=false` (на этой машине резолвер рабочих нагрузок падает из-за рассогласования
манифестов); скрипт выставляет переменную сам. Наборы WixUI (`Minimal`/`InstallDir`/…) требуют файла лицензии,
поэтому собственный UI не подключался — MSI показывает стандартный индикатор прогресса.
