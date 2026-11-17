# План: оверлей выбора области в стиле Snipping Tool (Windows 11)

## Цель

Переделать оверлей `Ctrl+Shift+S` так, чтобы он сразу открывался с выделением и нижней панелью,
визуально и функционально повторяя Snipping Tool Windows 11 без видеозахвата:

- убрать оконную рамку и сплошную синюю рамку выделения;
- сразу показывать выделение (окно под курсором, иначе весь монитор) с белым пунктиром и уголками;
- снизу — тёмная панель `Захват ▾` + режимы + быстрая разметка + undo/redo + корзина;
- сохранить существующий конвейер захвата, DPI и мультимониторность (выделение в пределах одного монитора).

Скриншоты-ориентиры: `C:\Users\77710\Pictures\Screenshot 2026-11-17 233701.png` (рамка выделения)
и `C:\Users\77710\Pictures\Screenshot 2026-11-17 233904.png` (нижняя панель Quick markup).

## Принятые решения

- Объём: полный аналог без видео — `Прямоугольник`, `Произвольная форма`, `Окно`, `Весь экран`,
  быстрая разметка (перо, маркер, фигуры, ластик, undo/redo, очистка) и `Захват ▾`
  (`Захват`, `Сохранить в…`, `Только копировать`).
- При открытии оверлея выделение уже есть: DWM-границы окна под курсором (если окно доступно),
  иначе весь монитор. Активный монитор — тот, где курсор; панель только на нём.
- Режим по умолчанию — «Прямоугольник», быстрая разметка включена.
- Быстрая разметка запекается в снимок (редактор получает уже размеченное изображение).
- Разметка доступна только в режиме «Прямоугольник»; в «Окно», «Произвольная форма»
  и «Весь экран» инструменты отключены (как в Snipping Tool).
- Freeform сохраняется в PNG с прозрачностью; при выбранном JPEG принудительно используется PNG.
- Видео, GIF, звук, OCR, color picker, text extractor, delay — вне объёма.

## UX-спецификация

### Окно оверлея

- Без заголовка, рамки, тени и скруглений: `WindowStyle=None`, `ResizeMode=NoResize`,
  `AllowsTransparency=True`, `Background=Transparent`, `ShowInTaskbar=False`, `Topmost=True`.
- Дополнительно в Win32: убрать `WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME`,
  выставить `WS_EX_TOOLWINDOW`, `DwmSetWindowAttribute(DWMWA_NCRENDERING_POLICY, DWMNCRP_DISABLED)`
  и вызвать `SetWindowPos` с `SWP_FRAMECHANGED`. Это гарантирует отсутствие системной рамки.
- Затемнение — `#66000000` (мягче текущего `#99000000`), «дыра» под выделением.

### Выделение

- Граница: белый пунктир 1 DIP (`#FFFFFFFF`, `StrokeDashArray=4 3`) с тёмной тенью для контраста.
- Уголки: 4 белых L-образных маркера ~16×16 DIP, толщина 2 DIP (как на скриншоте 1).
- Дополнительно 4 маркера-полоски по серединам сторон для resize.
- Внутри выделения — тёмная плашка размера `1920 × 1080 px` (белый текст, 12 SemiBold).
- Подсветка окна под курсором: белая рамка 1.5 DIP, без синего; нужна в режиме «Окно».
- Сверху по центру — маленькая подсказка `Esc — отмена · Ctrl+Enter — захват`, исчезает через ~2.5 с.

### Нижняя панель

Тёмная скруглённая плашка (`#F21C1C1C`, радиус 10, рамка `#33FFFFFF`, тень), высота ~48 DIP,
размещается под выделением; если не помещается — над ним, затем у нижнего края монитора.
Порядок элементов как на скриншоте 2:

1. `Захват ▾` — синяя primary-кнопка; шеврон открывает встроенный флайаут:
   `Захват (Ctrl+Enter)`, `Сохранить в… (Ctrl+S)`, `Только копировать (Ctrl+C)`.
2. Разделитель.
3. Режимы: `Прямоугольник`, `Произвольная форма`, `Окно`, `Весь экран` (toggle, активный — accent).
4. Разделитель.
5. Разметка: `Перо`, `Маркер`, `Фигуры ▾` (прямоугольник/эллипс/стрелка), `Ластик`.
6. `Отменить`, `Повторить`.
7. `Корзина` — очистить разметку.
8. `Esc` — отмена захвата (обрабатывается на уровне окна, отдельной кнопки можно не делать).

Флайауты делать внутри окна оверлея (`Border` над панелью), а не через OS `Popup`,
чтобы не было конфликтов с topmost-оверлеем. Иконки — векторные `Path`/`Geometry`
(не зависеть от Segoe Fluent Icons), стили — в `Themes/Theme.xaml` или отдельном
`Themes/OverlayIcons.xaml`.

### Режимы и взаимодействие

- **Прямоугольник** (по умолчанию): drag по пустому месту — новое выделение; drag внутри — перемещение;
  drag маркеров — resize; клик без drag внутри — захват; двойной клик — захват.
- **Окно**: подсветка окна под курсором; клик — захват окна (как сейчас); `Захват` в панели
  фиксирует текущее подсвеченное окно. Разметка отключена.
- **Весь экран**: выделение растягивается на монитор; захват по кнопке `Захват`
  (в отличие от Snipping Tool не срабатывает мгновенно при выборе режима — защита от случайного снимка).
- **Произвольная форма**: drag рисует замкнутый полигон; после отпускания — пунктирный контур,
  `Region` = bounding box, захват применяет маску снаружи полигона. Маркеры resize скрыты,
  разметка отключена. Если точек < 3 или область < 4 px — выделение сбрасывается.
- Смена режима или начало нового выделения очищают быструю разметку.
- `Esc` / правая кнопка мыши — отмена; `Enter`/`Ctrl+Enter` — захват; `Ctrl+S` — «Сохранить в…»;
  `Ctrl+C` — «Только копировать»; `Ctrl+E` — вкл/выкл разметку; `Ctrl+Z`/`Ctrl+Y` — undo/redo.
- Разметка хранится в DIP-координатах монитора, слой обрезается по выделению. При перемещении/resize
  выделения разметка остаётся на своих экранных координатах и просто обрезается/дополняется.

### Быстрая разметка

- Перо: красный `#EF4444`, 3 DIP, round caps/joins.
- Маркер: жёлтый `#F59E0B` с прозрачностью ~35%, 14 DIP.
- Фигуры: прямоугольник/эллипс/стрелка, красный, 3 DIP.
- Ластик удаляет элемент под курсором (как в `AnnotationCanvas`), undo/redo, корзина очищает всё.
- Слой разметки прозрачный, не перехватывает мышь, пока не выбран инструмент рисования.
- При захвате разметка рендерится в физические пиксели и накладывается на снимок.

## Изменения по файлам (порядок работ)

### 1. Core: точки, маска, композитинг

- Добавить `ScreenshotApp.Core/Capture/PixelPoint.cs` (`readonly record struct PixelPoint(int X, int Y)`).
- Добавить `ScreenshotApp.Core/Imaging/BitmapMasker.cs`:
  `public static CapturedImage ApplyMask(CapturedImage source, IReadOnlyList<PixelPoint> polygon)`.
  Scanline even-odd: пиксели вне полигона получают `A=0` (RGB тоже 0), внутри — без изменений.
- Добавить `ScreenshotApp.Core/Imaging/ImageCompositor.cs`:
  `public static CapturedImage Composite(CapturedImage background, CapturedImage overlay, int offsetX, int offsetY)`.
  Source-over для non-premultiplied BGRA.
- В `ScreenshotApp.Core/Capture/CapturedImage.cs` добавить `bool HasTransparency` (необязательный
  параметр конструктора, по умолчанию `false`), пробросить его в `BitmapCropper.Crop`
  и `ImageCompositor.Composite`.
- Тесты: `tests/ScreenshotApp.Core.Tests/MaskAndCompositionTests.cs`
  (полигон, вогнутая форма, самопересечение, прозрачность, alpha-blend 0/128/255, offset).

### 2. WPF: панель и слой разметки

- Добавить `ScreenshotApp.Wpf/Overlays/CaptureAction.cs`:
  `enum CaptureAction { Capture, SaveAs, CopyOnly }`.
- Добавить `ScreenshotApp.Wpf/Overlays/SelectionMode.cs`:
  `enum SelectionMode { Rectangle, Freeform, Window, FullScreen }`.
- Добавить `ScreenshotApp.Wpf/Overlays/SelectionHandle.cs`:
  `enum SelectionHandle { None, Move, Left, Top, Right, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }`.
- Добавить `ScreenshotApp.Wpf/Overlays/QuickMarkupTool.cs`:
  `enum QuickMarkupTool { None, Pen, Highlighter, Shape, Eraser }` + `enum ShapeKind { Rectangle, Ellipse, Arrow }`.
- Добавить `ScreenshotApp.Wpf/Overlays/QuickMarkupLayer.xaml(.cs)`:
  - полноэкранный прозрачный слой в DIP-координатах монитора, `Clip` = выделение;
  - инструменты, undo/redo, `Clear`, `HasAnnotations`, `CanUndo/CanRedo`, `SetTool`, `SetShape`;
  - рендер в физические пиксели: `RenderMarkup(MonitorInfo monitor, PixelRect selection)` →
    `CapturedImage?` (рендер полного слоя в `RenderTargetBitmap` с DPI монитора, затем
    `BitmapCropper.Crop` по локальному прямоугольнику).
- Добавить `ScreenshotApp.Wpf/Overlays/CaptureToolbar.xaml(.cs)`:
  - события `CaptureRequested(CaptureAction)`, `CancelRequested`, `ModeChanged(SelectionMode)`,
    `ToolChanged(QuickMarkupTool)`, `UndoRequested`, `RedoRequested`, `ClearRequested`;
  - методы `SetMode`, `SetTool`, `SetMarkupEnabled`, `SetHistory`, `SetCaptureEnabled`;
  - встроенные флайауты для `Захват ▾` и `Фигуры ▾`; компактный режим при ширине монитора < 720 DIP.
- Добавить `ScreenshotApp.Wpf/Overlays/QuickMarkupRenderer.cs` или метод в `ImageConversion`:
  `RenderToCapturedImage(Visual visual, int pixelWidth, int pixelHeight, int dpiX, int dpiY)`.
  `RenderTargetBitmap` в `Pbgra32` → `FormatConvertedBitmap` в `Bgra32` → `CapturedImage`.
  В self-test проверить, что полупрозрачный пиксель не премультиплицирован; при необходимости
  добавить ручное размультиплицирование.
- Стили панели/кнопок/иконок — в `ScreenshotApp.Wpf/Themes/Theme.xaml` (или `OverlayIcons.xaml`).

### 3. Оверлей: немедленное выделение, рамка, режимы

- Переписать `ScreenshotApp.Wpf/Overlays/RegionSelectionOverlay.xaml`:
  - `DimPath`, `WindowHighlight`, `SelectionOutline` (пунктир), 4 уголка + 4 маркера,
    `QuickMarkupLayer`, `SizeBadge`, `HintBadge`, `CaptureToolbar`;
  - визуальные элементы `IsHitTestVisible=False`, панель — `True`, z-order: dim → highlight →
    разметка → рамка/маркеры → плашка размера → панель → флайаут.
- Переписать `RegionSelectionOverlay.xaml.cs`:
  - `ApplyWindowBounds`: Win32-очистка стилей/`SWP_FRAMECHANGED`/DWM-атрибуты (см. UX).
  - `OnLoaded`: вычислить DPI, окно под курсором через `WindowEnumerator.GetWindowAt`,
    инициализировать `_selectionRect` (окно или весь монитор), `UpdateChrome()`, показать панель.
  - `UpdateChrome()`: геометрия «дыры» (`CombinedGeometry` для прямоугольника/полигона),
    позиции уголков/маркеров, размер, позиция разметки и панели.
  - `HitTestHandle(Point)`: допуск 6 DIP; курсоры `SizeNWSE/SizeNESW/SizeNS/SizeWE/SizeAll/Cross`.
  - `OnPreviewMouseLeftButtonDown/Move/Up`: guard по координатам панели; resize/move/new rect/
    freeform; клик без drag внутри — захват; клик по окну — выделить окно (в режиме «Окно» — захватить).
  - `OnPreviewKeyDown`: Esc/Enter/Ctrl+Enter/Ctrl+S/Ctrl+C/Ctrl+E/Ctrl+Z/Ctrl+Y/стрелки (nudge 1 DIP,
    Shift — 10 DIP).
  - `Finish(CaptureAction)`: физический `PixelRect`, рендер разметки до закрытия оверлея,
    `RegionSelectionResult` с `Action`, `FreeformPolygon`, `MarkupOverlay`.
  - `ApplyTestSelection`: обновить под новый `UpdateChrome`, добавить `ApplyTestMarkup` для self-test.
- Обновить `ScreenshotApp.Wpf/Overlays/RegionSelectionResult.cs`:
  ```
  record RegionSelectionResult(
      MonitorInfo Monitor, PixelRect Region, bool IsWindowSnap, IntPtr WindowHandle = default,
      CaptureAction Action = CaptureAction.Capture,
      IReadOnlyList<PixelPoint>? FreeformPolygon = null,
      CapturedImage? MarkupOverlay = null);
  ```
- Обновить `ScreenshotApp.Wpf/Overlays/RegionSelectionService.cs`:
  - активный оверлей = монитор под курсором; панель показывается только на нём;
  - событие `Activated` (MouseEnter/начало drag) переключает активный оверлей и панель;
  - при `Completed` результат уже содержит разметку/маску, затем закрыть все оверлеи.

### 4. Координатор и действия захвата

- Обновить `ScreenshotApp.Wpf/Services/ScreenshotCoordinator.cs`:
  - после `_capture.CaptureRegionAsync`/`CaptureWindowAsync`:
    если `FreeformPolygon != null` → `BitmapMasker.Apply(image, localPoints)`
    (точки полигона — физические пиксели, локальные относительно `Region`);
    если `MarkupOverlay != null` → `ImageCompositor.Composite(image, markup, 0, 0)`.
  - `CaptureAction.Capture` → текущее поведение (`CompleteCaptureAsync`: редактор/автосохранение/копирование).
  - `CaptureAction.CopyOnly` → только буфер обмена, без файла и истории; уведомление.
  - `CaptureAction.SaveAs` → `SaveFileDialog` через новый `Func<CapturedImage, string?>? SaveAsPresenter`,
    затем `SaveImage(image, path)`, история, уведомление; без редактора и автокопирования.
  - `SaveImage`: если `image.HasTransparency`, принудительно PNG (расширение `.png`).
- В `ScreenshotApp.Wpf/App.xaml.cs` назначить `SaveAsPresenter`, который показывает
  `Microsoft.Win32.SaveFileDialog` с именем из шаблона, фильтром PNG/JPEG
  (для freeform — только PNG) и папкой из настроек.
- `SaveImage` для freeform: путь/формат PNG, иначе JPEG как в настройках.

### 5. Self-test и документация

- Обновить `ScreenshotApp.Wpf/UiSelfTest.cs`:
  - рендер оверлея с немедленным выделением, уголками и нижней панелью (`overlay.png`);
  - рендер freeform-выделения (`overlay-freeform.png`);
  - проверка, что разметка попала в `MarkupOverlay` и изменила пиксели после композитинга;
  - проверка прозрачности маски (alpha 0 вне полигона, 255 внутри);
  - проверка отсутствия системной рамки не в self-test, а в ручном чек-листе.
- Обновить `README.md`: режимы, быстрая разметка, `Захват ▾`, горячие клавиши, freeform PNG,
  ограничение «выделение в пределах одного монитора».
- Обновить `DOCS/ARCHITECTURE.md`: новая схема оверлея, слой разметки, маска, действия Capture,
  порядок «скрыть оверлей → дождаться композитора → захватить → композитить разметку».

## Валидация

1. `dotnet build QMScreenshots.sln -c Release`.
2. `dotnet test tests\ScreenshotApp.Core.Tests\ScreenshotApp.Core.Tests.csproj` — старые + новые тесты.
3. `ScreenshotApp.Wpf\bin\Release\net8.0-windows10.0.19041.0\ScreenshotApp.Wpf.exe --self-test <каталог>`,
   проверить `overlay.png`, `overlay-freeform.png`, `report.txt`.
4. Ручной чек-лист:
   - 100%, 125%, 150% DPI; два монитора: панель на мониторе с курсором, выделение не выходит за монитор.
   - Нет title bar/рамки/скруглений; фон затемнён; пунктир и белые уголки видны на светлом и тёмном фоне.
   - Сразу после `Ctrl+Shift+S` есть выделение (окно под курсором или весь монитор) и панель снизу.
   - Прямоугольник: move/resize/новое выделение; минимум 4 px; `Захват`, `Ctrl+Enter`, двойной клик.
   - Окно: подсветка и захват; весь экран; freeform: прозрачный PNG, alpha вне контура.
   - Разметка: перо/маркер/фигуры/ластик/undo/redo/корзина; линии попадают в файл и редактор.
   - `Захват ▾`: `Захват` (редактор/автосохранение), `Сохранить в…` (диалог), `Только копировать`
     (буфер, без файла и истории).
   - `Esc`/правая кнопка отменяют; `Ctrl+Shift+A` (активное окно) не сломан; оверлей и панель
     не попадают в снимок; повторный `Ctrl+Shift+S` после отмены работает.

## Риски и меры

- `RenderTargetBitmap`/`Pbgra32` может дать премультиплицированные цвета: проверить в self-test,
  при необходимости размультиплицировать вручную перед `CapturedImage`.
- Панель может не поместиться на узком мониторе: компактный режим, clamp по границам.
- Несколько оверлеев: панель только на активном; guard по hit-test панели, чтобы клики по кнопкам
  не начинали выделение.
- Freeform на больших областях: scanline-маска O(ширина × высота), без попиксельного перебора полигона.
- Принудительный PNG для freeform: отразить в README и в фильтре `SaveFileDialog`.
- Быстрая разметка запекается в фон: в редакторе она не редактируется отдельными объектами.

## Вне объёма

Видеозахват, GIF, звук, задержка, OCR/text extractor, color picker, HDR, скроллинг,
выделение через несколько мониторов, настройка цветов/толщин разметки.

## Статус выполнения (2026-11-18)

План выполнен полностью. Ниже — фактическое состояние по этапам, отклонения и результаты проверки.

### 1. Core

- `Capture/PixelPoint.cs` — `readonly record struct PixelPoint(int X, int Y)`.
- `Imaging/BitmapMasker.cs` — scanline even-odd маска, пиксели вне контура получают `A=0` и `RGB=0`,
  результат помечается `HasTransparency=true`.
- `Imaging/ImageCompositor.cs` — source-over для BGRA без премультипликации; итог наследует
  прозрачность фона (разметка поверх непрозрачного снимка не делает его прозрачным).
- `CapturedImage` — необязательный параметр `hasTransparency`; `BitmapCropper` пробрасывает признак.
- `tests/.../MaskAndCompositionTests.cs` — полигон, вогнутая форма, самопересечение, alpha 0/128/255,
  offset, обрезка по краям, сохранение прозрачности. Всего тестов в решении: 63.

### 2. WPF

- Добавлены `CaptureAction`, `SelectionMode`, `SelectionHandle`, `QuickMarkupTool` + `ShapeKind`.
- `QuickMarkupLayer` — перо (красный 3 DIP), маркер (жёлтый, 35%, 14 DIP), фигуры, ластик,
  undo/redo/clear; слой в DIP монитора, клип по выделению, ввод передаёт оверлей.
- `QuickMarkupRenderer` — `RenderTargetBitmap` (Pbgra32, DPI монитора) с ручным размультиплицированием.
- `CaptureToolbar` — `Захват ▾`, режимы, инструменты, история; самодостаточные флайауты `Border`
  внутри окна оверлея (без OS `Popup`), компактный режим при ширине < 720 DIP.

### 3. Оверлей

- `RegionSelectionOverlay.xaml` — затемнение `#66000000`, подсветка окна, пунктирный контур,
  4 уголка + 4 маркера сторон, плашка размера, подсказка (исчезает через 2.5 с), слой разметки и панель.
- `RegionSelectionOverlay.xaml.cs` — Win32-очистка стилей, `WS_EX_TOOLWINDOW`, DWM-атрибут и
  `SWP_FRAMECHANGED`; немедленное выделение (окно под курсором или весь монитор); режимы
  `Прямоугольник` / `Произвольная форма` / `Окно` / `Весь экран`; resize/move/nudge; клавиши.
- `RegionSelectionResult` — добавлены `Action`, `FreeformPolygon`, `MarkupOverlay`.
- `RegionSelectionService` — активный оверлей по монитору курсора, событие `BecameActive`,
  панель показывается только на активном мониторе.

### 4. Координатор и действия

- После захвата: `BitmapMasker.ApplyMask` (если есть контур), затем `ImageCompositor.Composite`
  (если есть разметка). Порядок: оверлей закрыт → `DwmFlush` → захват → маска → композитинг.
- `Захват` — прежний конвейер; `Только копировать` — буфер без файла и истории;
  `Сохранить в…` — `SaveAsPresenter` (`Microsoft.Win32.SaveFileDialog`), сохранение и история,
  без редактора и автокопирования.
- `SaveImage`: при `HasTransparency` формат принудительно PNG, расширение меняется на `.png`.
- `App.xaml.cs` — `ShowSaveAsDialog` с фильтром PNG/JPEG (для прозрачных — только PNG) и папкой настроек.

### 5. Проверка

- `dotnet build QMScreenshots.sln -c Debug` — без предупреждений и ошибок.
- `dotnet test tests\ScreenshotApp.Core.Tests\...` — 63/63.
- `ScreenshotApp.Wpf.exe --self-test <каталог>` — `RESULT: OK`; создаются `overlay.png`
  (немедленное выделение, уголки, панель), `overlay-freeform.png`, `overlay-flyout.png`;
  проверены рендер разметки, композитинг и alpha маски (0 вне контура, 255 внутри).
- Ручной чек-лист из раздела «Валидация» (реальные DPI 100/125/150%, два монитора, отсутствие рамки,
  захват и действия панели) выполняется на рабочей машине: в текущей среде доступен один монитор 125%.

### Ревью кода

Проверены Core-алгоритмы, WPF-оверлей, панель, слой разметки, координатор, диалог сохранения и self-test.
Найдено и исправлено по ходу ревью:

1. **Разметка не попадала в снимок (blocker).** Элементы добавлялись в `Canvas` после раскладки,
   `RenderTargetBitmap` видел нулевой `RenderSize` и отдавал полностью прозрачный слой. Исправлено
   принудительным `Measure`/`Arrange`/`UpdateLayout` перед рендером; self-test теперь проверяет,
   что композитинг изменил пиксели.
2. **`Activated` скрывал `Window.Activated` (major).** Подписка сервиса могла попасть не на то событие.
   Переименовано в `BecameActive`.
3. **Флайаут открывался вниз вместо верха панели (major).** `ShowFlyout` считал координаты в системе
   панели и отменял отрицательный `Top`; убран ошибочный fallback — направление задаёт оверлей
   через `FlyoutOpensBelow`. Добавлен `overlay-flyout.png` в self-test.
4. **Клавиатура работала не с тем монитором (major).** При переходе курсора на другой монитор панель
   переключалась, но фокус оставался на старом окне; `ActivateOverlay` теперь активирует окно и фокус.
5. **Прозрачность freeform терялась при сохранении из редактора (major).** `AnnotationCanvas.RenderImage`
   не пробрасывал `HasTransparency`; исправлено, PNG форсируется и после аннотаций.
6. **Коммит пустых фигур (minor).** Нулевые прямоугольник/эллипс и стрелка короче 3 DIP удаляются,
   а не остаются в undo-стеке.
7. **Флайауты оставались открытыми при отключении разметки/смене инструмента (minor).**
   Добавлено закрытие в `SetMarkupEnabled(false)` и `SetTool`.
8. **Подсказка показывалась на всех мониторах сразу (minor).** Показывается только на активном.
9. **Курсор внутри выделения при активном инструменте** показывал resize/move вместо рисования;
   теперь `Cross`, когда клик начнёт штрих.
10. **`e.Handled` для начала штриха** не выставлялся — событие продолжало туннелирование; исправлено.

По итогам второго прохода (независимое ревью) дополнительно исправлено:

11. **Зависший drag при потере захвата мыши (major).** Добавлен `OnLostMouseCapture` и проверка
    `e.LeftButton` в `OnMouseMove`: жест прерывается, превью штриха/полигон отменяются, состояние
    сбрасывается. Раньше потеря capture (UAC, Alt+Tab, другое приложение) оставляла бесконечный resize.
12. **DPI-масштаб кэшировался из WPF.** `ScaleX/ScaleY` больше не хранят `DpiScale`; пересчёт
    «физические пиксели / DIP окна» (`PixelScaleX/Y`) используется во всех преобразованиях и не
    зависит от момента `GetDpi`. На `SizeChanged`/`DpiChanged` обновляются границы слоя разметки.
13. **Неверная раскладка/размер разметки после resize.** `SizeChanged` теперь вызывает
    `SetBounds` слоя, а `RenderMarkup` считает размер из `Monitor.Bounds`, а не из DIP × scale —
    крайний пиксель не теряется при округлении.
14. **Guard панели по `IsMouseOver` (major).** Заменён на проверку источника события
    (`IsInsideToolbar(e.OriginalSource)`): работает и для только что показанной панели, и для
    флайаута за пределами панели.
15. **Ластик ломал порядок undo/redo (major).** История переработана в операции
    `AddEntry`/`EraseEntry`: `Ctrl+Z` после ластика возвращает удалённый элемент на своё место,
    `Ctrl+Y` снова удаляет; очистка сбрасывает историю.
16. **`Ctrl+E` включал разметку в неподдерживаемых режимах.** Теперь в «Окно»/«Произвольная
    форма»/«Весь экран» выводится подсказка, состояние не меняется.
17. **Захват мог быть «мёртвой» кнопкой.** `CanCapture` управляет доступностью кнопки `Захват`,
    а при неудачном `Finish` показывается причина (мало выделение, нет окна, незамкнутый контур).
18. **В режиме «Окно» панель под курсором меняла подсвеченное окно.** Hover-запрос пропускается,
    когда курсор над панелью/флайаутом.
19. **`SaveAs` мог молча перезаписать другой `.png`.** При прозрачности расширение принудительно
    приводится к `.png`, а при существующем файле показывается подтверждение перезаписи.
20. **`OnLoaded` без обработки ошибок.** Инициализация обёрнута в try/catch: при сбое окно
    не остаётся невидимым topmost-блокиратором, сессия отменяется и закрывается.
21. **Падал ховер активной кнопки панели.** Для `IsChecked + IsMouseOver` добавлен `MultiTrigger`
    с более светлым accent, у выбранного режима снова есть hover-подсветка; кнопка «Фигуры»
    получила маленький шеврон.
22. **Self-test расширен**: проверка `UnPremultiply` (полупрозрачный пиксель не премультиплицирован),
    совпадение размера разметки с выделением, сборка `RegionSelectionResult` из реального
    `BuildLocalPolygon`, flyout-скриншот.

Проверки после исправлений: сборка без предупреждений, 63/63 теста, `--self-test` — `RESULT: OK`
(`overlay`, `overlay-freeform`, `overlay-flyout`, `markup-unpremultiply`).
Остаточный риск — только ручной чек-лист на реальных DPI/двух мониторах (среда с одним монитором 125%).

### Отклонения от первоначального плана

- **Инструмент разметки по умолчанию — `None`**, а не «перо». Причина: если перо активно сразу,
  любой клик внутри выделения начинал бы рисование и делал невозможным захват кликом и перемещение
  выделения. Быстрая разметка «включена» в смысле доступности кнопок; пользователь выбирает инструмент.
- **Одиночный клик внутри выделения сразу захватывает** (как и планировалось), поэтому отдельная
  обработка двойного клика не требуется: первый клик уже завершает захват.
- **Флайаут `Фигуры` вызывается кликом по кнопке**; на кнопке добавлен маленький шеврон
  (5×3 DIP) поверх иконки 16×16 — компактно, но визуально соответствует `Фигуры ▾`.
- **`QuickMarkupRenderer` размультиплицирует вручную** (а не через `FormatConvertedBitmap`), чтобы
  результат не зависел от внутренней реализации WPF-конвертации.
- **`MarkupLayer` не перехватывает мышь вообще**: жесты передаёт оверлей через `Begin/Update/End`.
  Это проще и надёжнее, чем переключение `IsHitTestVisible` по инструменту.
- Для произвольной формы **`SelectionOutline` использует `PathGeometry`**, а «дыра» затемнения —
  `CombinedGeometry(Exclude)` с тем же контуром.
- Событие активации оверлея названо **`BecameActive`**, а не `Activated`: `Activated` уже объявлено
  в `System.Windows.Window` и было бы скрыто, а подписка сервиса могла попасть не на то событие.
- Подсказка `Esc — отмена · Ctrl+Enter — захват` показывается **только на активном мониторе**
  (первый, куда попал курсор), а не на всех сразу.
- Прозрачность снимка **пробрасывается из редактора**: `AnnotationCanvas.RenderImage` передаёт
  `HasTransparency` в `ImageConversion.ToCapturedImage`, поэтому отредактированный freeform-снимок
  тоже сохраняется только в PNG.
- **`CancelRequested` у панели не добавлен**: отмена живёт на уровне окна (`Esc`, правая кнопка),
  кнопки отмены в UI нет, поэтому событие было бы мёртвым кодом.
- Стили панели, кнопок и векторные геометрии иконок лежат **в ресурсах `CaptureToolbar.xaml`**,
  а не в `Themes/Theme.xaml`/`OverlayIcons.xaml`: панель самодостаточна и не засоряет глобальную тему.
- Уголки выделения — **16×16 DIP** (как в спецификации), полоски сторон — 18×4 / 4×18.
