using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Settings;
using ScreenshotApp.Core.Storage;
using ScreenshotApp.Wpf.Editor;
using ScreenshotApp.Wpf.Overlays;
using ScreenshotApp.Wpf.Services;
using ScreenshotApp.Wpf.Views;

namespace ScreenshotApp.Wpf;

/// <summary>
/// Диагностическая проверка UI: строит окна и сохраняет отрендеренные изображения,
/// не показывая их на экране. Используется командой <c>--self-test</c>.
/// </summary>
internal static class UiSelfTest
{
    public static int Run(string directory, bool testClipboard = true)
    {
        Directory.CreateDirectory(directory);
        var report = new List<string>();
        var failures = 0;

        var monitor = MonitorEnumerator.GetPrimary();
        var image = CreateTestImage(monitor.DpiX, monitor.DpiY);
        var exporter = new ScreenshotExporter();

        var settingsPath = Path.Combine(directory, "settings.json");
        var settings = new SettingsService(settingsPath);
        settings.Save(new AppSettings
        {
            SaveFolder = Path.Combine(directory, "Screenshots"),
            CopyToClipboardAfterCapture = false,
            OpenEditorAfterCapture = true,
        });

        var history = new ScreenshotHistoryRepository(Path.Combine(directory, "history.json"), 100);
        using var captureService = new WindowsGraphicsCaptureService();
        var coordinator = new ScreenshotCoordinator(
            new CaptureSessionManager(captureService),
            exporter,
            settings,
            history,
            new ClipboardService(),
            _ => { });

        try
        {
            var overlay = CreateOverlay(monitor);
            var selection = new PixelRect(
                monitor.Bounds.X + (int)(monitor.Bounds.Width * 0.2),
                monitor.Bounds.Y + (int)(monitor.Bounds.Height * 0.25),
                (int)(monitor.Bounds.Width * 0.4),
                (int)(monitor.Bounds.Height * 0.3));

            overlay.ApplyTestInitial();
            overlay.ApplyTestHint(true);
            overlay.UpdateLayout();
            RenderContent(overlay, Path.Combine(directory, "overlay-initial.png"));

            var fullOverlay = CreateOverlay(monitor);
            fullOverlay.ApplyTestFullScreen();
            fullOverlay.ApplyTestHint(true);
            fullOverlay.UpdateLayout();
            RenderContent(fullOverlay, Path.Combine(directory, "overlay-fullscreen.png"));

            overlay.ApplyTestSelection(selection);
            overlay.ApplyTestHint(true);
            overlay.UpdateLayout();
            RenderContent(overlay, Path.Combine(directory, "overlay.png"));

            overlay.ApplyTestFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-flyout.png"));

            overlay.ApplyTestToolFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-tools.png"));

            overlay.ApplyTestToolFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-tools-again.png"));

            overlay.ApplyTestCloseFlyout();
            overlay.ApplyTestToolFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-tools-repeat.png"));

            overlay.ApplyTestColorFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-colors.png"));

            overlay.ApplyTestThicknessFlyout();
            RenderContent(overlay, Path.Combine(directory, "overlay-thickness.png"));

            overlay.ApplyTestStroke(QuickMarkupTool.Line);
            overlay.ApplyTestStroke(QuickMarkupTool.Rectangle);
            overlay.ApplyTestStroke(QuickMarkupTool.Ellipse);
            overlay.ApplyTestStroke(QuickMarkupTool.Arrow);
            overlay.ApplyTestStroke(QuickMarkupTool.Number);
            overlay.ApplyTestStroke(QuickMarkupTool.Pen);
            overlay.ApplyTestStroke(QuickMarkupTool.Highlighter);
            overlay.ApplyTestStroke(QuickMarkupTool.Eraser);
            overlay.ApplyTestStroke(QuickMarkupTool.Blur);
            overlay.ApplyTestText("Подпись");
            overlay.ApplyTestMarkup();
            RenderContent(overlay, Path.Combine(directory, "overlay-markup.png"));

            overlay.ApplyTestThickness(24);
            overlay.ApplyTestStroke(QuickMarkupTool.Arrow);
            RenderContent(overlay, Path.Combine(directory, "overlay-thick.png"));
            overlay.ApplyTestThickness(3);

            var markup = overlay.RenderTestMarkup()
                ?? throw new InvalidOperationException("Разметка не отрендерена.");

            if (markup.Width != selection.Width || markup.Height != selection.Height)
            {
                throw new InvalidOperationException(
                    $"Размер разметки {markup.Width}x{markup.Height} не совпал с выделением {selection.Width}x{selection.Height}.");
            }

            var built = overlay.BuildResultForTest(CaptureAction.Capture)
                ?? throw new InvalidOperationException("Оверлей не собрал результат с разметкой.");

            if (built.BlurRegions is null || built.BlurRegions.Count == 0)
            {
                throw new InvalidOperationException("Область размытия не попала в результат захвата.");
            }

            foreach (var blurRegion in built.BlurRegions)
            {
                if (blurRegion.X < 0 || blurRegion.Y < 0
                    || blurRegion.Right > markup.Width || blurRegion.Bottom > markup.Height)
                {
                    throw new InvalidOperationException(
                        $"Область размытия вышла за снимок: {blurRegion} при {markup.Width}x{markup.Height}.");
                }
            }

            var blurSource = CreateGradientImage(markup.Width, markup.Height);
            var blurred = ImageBlurrer.Blur(blurSource, built.BlurRegions);
            var changedPixels = 0;

            for (var offset = 0; offset < blurSource.Pixels.Length; offset += 4)
            {
                if (blurSource.Pixels[offset] != blurred.Pixels[offset])
                {
                    changedPixels++;
                }
            }

            if (changedPixels == 0)
            {
                throw new InvalidOperationException("Размытие не изменило пиксели внутри области.");
            }

            var background = CreateSolidImage(markup.Width, markup.Height, 0, 0, 0);
            var composite = ImageCompositor.Composite(background, markup, 0, 0);
            if (!markup.HasTransparency)
            {
                throw new InvalidOperationException("Слой разметки должен содержать прозрачность.");
            }

            if (composite.Pixels.AsSpan().SequenceEqual(background.Pixels))
            {
                var opaque = 0;
                for (var offset = 3; offset < markup.Pixels.Length; offset += 4)
                {
                    if (markup.Pixels[offset] != 0)
                    {
                        opaque++;
                    }
                }

                throw new InvalidOperationException(
                    $"Разметка не изменила пиксели после композитинга (непрозрачных пикселей: {opaque}).");
            }

            var windowFrame = new PixelRect(
                selection.X + selection.Width / 8,
                selection.Y + selection.Height / 8,
                Math.Max(32, selection.Width / 3),
                Math.Max(32, selection.Height / 3));

            overlay.ApplyTestWindow(new WindowInfo(
                new IntPtr(1),
                "Self-test window",
                "SelfTestWindow",
                windowFrame,
                0,
                true,
                false));
            overlay.ApplyTestStroke(QuickMarkupTool.Pen);

            var windowResult = overlay.BuildResultForTest(CaptureAction.Capture)
                ?? throw new InvalidOperationException("Окно не превратилось в результат захвата области.");

            if (Math.Abs(windowResult.Region.X - windowFrame.X) > 2
                || Math.Abs(windowResult.Region.Y - windowFrame.Y) > 2
                || Math.Abs(windowResult.Region.Width - windowFrame.Width) > 2
                || Math.Abs(windowResult.Region.Height - windowFrame.Height) > 2)
            {
                throw new InvalidOperationException(
                    $"Рамка окна {windowFrame} не совпала с областью {windowResult.Region}.");
            }

            if (windowResult.MarkupOverlay is null)
            {
                throw new InvalidOperationException("После выбора окна разметка недоступна.");
            }

            report.Add($"window-pick: OK ({windowResult.Region})");

            var toolbarBefore = overlay.ToolbarPositionForTest;
            overlay.ApplyTestToolbarDrag(new Point(48, 30));
            var toolbarAfter = overlay.ToolbarPositionForTest;

            if (Math.Abs(toolbarAfter.X - toolbarBefore.X - 48) > 2
                || Math.Abs(toolbarAfter.Y - toolbarBefore.Y - 30) > 2)
            {
                throw new InvalidOperationException(
                    $"Панель не переместилась: {toolbarBefore} -> {toolbarAfter}.");
            }

            report.Add($"toolbar-drag: OK ({toolbarBefore.X:0},{toolbarBefore.Y:0} -> {toolbarAfter.X:0},{toolbarAfter.Y:0})");

            var ctrlRect = QuickMarkupLayer.BuildConstrainedRectForTest(
                new Point(100, 100),
                new Point(180, 140),
                ModifierKeys.Control);

            if (Math.Abs(ctrlRect.Width - ctrlRect.Height) > 0.01)
            {
                throw new InvalidOperationException($"Ctrl не дал квадрат: {ctrlRect}.");
            }

            var shiftRect = QuickMarkupLayer.BuildConstrainedRectForTest(
                new Point(100, 100),
                new Point(180, 140),
                ModifierKeys.Shift);

            if (Math.Abs(shiftRect.Left + shiftRect.Width / 2 - 100) > 0.01
                || Math.Abs(shiftRect.Top + shiftRect.Height / 2 - 100) > 0.01)
            {
                throw new InvalidOperationException($"Shift не построил фигуру от центра: {shiftRect}.");
            }

            var centeredRect = QuickMarkupLayer.BuildConstrainedRectForTest(
                new Point(100, 100),
                new Point(180, 140),
                ModifierKeys.Control | ModifierKeys.Shift);

            if (Math.Abs(centeredRect.Width - centeredRect.Height) > 0.01
                || Math.Abs(centeredRect.Left + centeredRect.Width / 2 - 100) > 0.01
                || Math.Abs(centeredRect.Top + centeredRect.Height / 2 - 100) > 0.01)
            {
                throw new InvalidOperationException($"Ctrl+Shift не дал круг от центра: {centeredRect}.");
            }

            var textPoint = new Point(
                windowFrame.X / monitor.ScaleX + 20,
                windowFrame.Y / monitor.ScaleY + 16);
            overlay.MarkupLayer.SetTool(QuickMarkupTool.Text);
            overlay.MarkupLayer.AddText(textPoint, "Тест");

            if (!overlay.MarkupLayer.TrySelectTextAt(new Point(textPoint.X + 5, textPoint.Y + 5)))
            {
                throw new InvalidOperationException("Не удалось выделить текстовый объект.");
            }

            var textHandles = overlay.MarkupLayer.SelectedHandleKindsForTest;
            if (!textHandles.Contains("Move") || !textHandles.Contains("Rotate"))
            {
                throw new InvalidOperationException(
                    $"У текста нет ручек перемещения/поворота: {string.Join(",", textHandles)}.");
            }

            RenderContent(overlay, Path.Combine(directory, "overlay-text-handles.png"));

            if (!overlay.MarkupLayer.TryBeginTextEdit(
                    new Point(textPoint.X + 5, textPoint.Y + 5),
                    out var editedText,
                    out _))
            {
                throw new InvalidOperationException("Двойной клик не открыл редактор текста.");
            }

            overlay.MarkupLayer.CommitTextEdit(editedText + " 2");
            overlay.MarkupLayer.RotateSelectedForTest(30);

            if (Math.Abs(overlay.MarkupLayer.SelectedRotationForTest - 30) > 0.01)
            {
                throw new InvalidOperationException("Текст не повернулся.");
            }

            var moveHandleBefore = overlay.MarkupLayer.SelectedHandlePositionForTest("Move")
                ?? throw new InvalidOperationException("У текста нет ручки перемещения.");

            if (!overlay.MarkupLayer.TryBeginSelectedHandleEdit(moveHandleBefore))
            {
                throw new InvalidOperationException("Ручка перемещения не захватилась.");
            }

            overlay.MarkupLayer.UpdateEdit(new Point(moveHandleBefore.X + 20, moveHandleBefore.Y + 12));
            overlay.MarkupLayer.EndEdit();

            var moveHandleAfter = overlay.MarkupLayer.SelectedHandlePositionForTest("Move")
                ?? throw new InvalidOperationException("Ручка перемещения исчезла после перемещения.");

            if (Math.Abs(moveHandleAfter.X - moveHandleBefore.X - 20) > 1
                || Math.Abs(moveHandleAfter.Y - moveHandleBefore.Y - 12) > 1)
            {
                throw new InvalidOperationException(
                    $"Иконка не осталась у начальной точки: {moveHandleBefore} -> {moveHandleAfter}.");
            }

            report.Add("handle-follow: OK (ручка перемещения остаётся у начальной точки)");

            overlay.MarkupLayer.SetTool(QuickMarkupTool.Number);
            var numberPoint = new Point(
                windowFrame.X / monitor.ScaleX + 110,
                windowFrame.Y / monitor.ScaleY + 36);
            overlay.MarkupLayer.Begin(numberPoint);
            overlay.MarkupLayer.End();

            if (!overlay.MarkupLayer.TrySelectNumberAt(numberPoint))
            {
                throw new InvalidOperationException("Не удалось выделить номер.");
            }

            var numberHandles = overlay.MarkupLayer.SelectedHandleKindsForTest;
            if (!numberHandles.Contains("Move") || numberHandles.Contains("Rotate"))
            {
                throw new InvalidOperationException(
                    $"У номера должны быть только ручки перемещения: {string.Join(",", numberHandles)}.");
            }

            overlay.MarkupLayer.SetTool(QuickMarkupTool.Rectangle);
            var shapeStart = new Point(
                windowFrame.X / monitor.ScaleX + 150,
                windowFrame.Y / monitor.ScaleY + 70);
            overlay.MarkupLayer.Begin(shapeStart);
            overlay.MarkupLayer.Update(new Point(shapeStart.X + 90, shapeStart.Y + 50));
            overlay.MarkupLayer.End();

            var shapeHandles = overlay.MarkupLayer.SelectedHandleKindsForTest;
            if (!shapeHandles.Contains("Resize") || !shapeHandles.Contains("Rotate"))
            {
                throw new InvalidOperationException(
                    $"У прямоугольника нет ручек размера/поворота: {string.Join(",", shapeHandles)}.");
            }

            overlay.MarkupLayer.RotateSelectedForTest(45);

            if (Math.Abs(overlay.MarkupLayer.SelectedRotationForTest - 45) > 0.01)
            {
                throw new InvalidOperationException("Прямоугольник не повернулся.");
            }

            overlay.MarkupLayer.SetTool(QuickMarkupTool.Pen);
            overlay.MarkupLayer.Begin(new Point(
                windowFrame.X / monitor.ScaleX + 20,
                windowFrame.Y / monitor.ScaleY + 84));
            overlay.MarkupLayer.Update(new Point(
                windowFrame.X / monitor.ScaleX + 82,
                windowFrame.Y / monitor.ScaleY + 90));
            overlay.MarkupLayer.End();

            if (!overlay.MarkupLayer.TryBeginEdit(new Point(
                    windowFrame.X / monitor.ScaleX + 50,
                    windowFrame.Y / monitor.ScaleY + 87)))
            {
                throw new InvalidOperationException("Не удалось выделить штрих пера.");
            }

            var penHandles = overlay.MarkupLayer.SelectedHandleKindsForTest;
            if (!penHandles.Contains("Rotate") || penHandles.Contains("Resize"))
            {
                throw new InvalidOperationException(
                    $"У штриха пера должна быть только ручка поворота: {string.Join(",", penHandles)}.");
            }

            overlay.MarkupLayer.RotateSelectedForTest(20);

            if (Math.Abs(overlay.MarkupLayer.SelectedRotationForTest - 20) > 0.01)
            {
                throw new InvalidOperationException("Штрих пера не повернулся.");
            }

            RenderContent(overlay, Path.Combine(directory, "overlay-edit-handles.png"));
            report.Add("edit-handles: OK (текст: move+rotate, номер: move, фигуры/перо: resize+rotate)");
            report.Add("draw-modifiers: OK (Ctrl — равные стороны, Shift — от центра, Ctrl+Shift — круг от центра)");
            report.Add("markup-tools: OK (линия, прямоугольник, овал, стрелка, номер, перо, маркер, ластик, текст, размытие)");
            report.Add($"overlay: OK ({monitor}), markup {markup.Width}x{markup.Height}, blur {built.BlurRegions.Count}");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("overlay: FAIL " + ex);
            AppLogger.Error("Self-test оверлея.", ex);
        }

        try
        {
            var overlay = CreateOverlay(monitor);
            var left = monitor.Bounds.X + (int)(monitor.Bounds.Width * 0.25);
            var top = monitor.Bounds.Y + (int)(monitor.Bounds.Height * 0.2);
            var width = (int)(monitor.Bounds.Width * 0.45);
            var height = (int)(monitor.Bounds.Height * 0.5);

            var polygon = new[]
            {
                new PixelPoint(left, top + height / 4),
                new PixelPoint(left + width, top),
                new PixelPoint(left + width, top + height),
                new PixelPoint(left + width / 3, top + height),
            };

            var bounds = new PixelRect(left, top, width, height);
            overlay.ApplyTestFreeform(bounds, polygon);
            overlay.UpdateLayout();
            RenderContent(overlay, Path.Combine(directory, "overlay-freeform.png"));

            var result = overlay.BuildResultForTest(CaptureAction.Capture)
                ?? throw new InvalidOperationException("Оверлей не собрал результат произвольной формы.");

            if (result.FreeformPolygon is null)
            {
                throw new InvalidOperationException("Результат произвольной формы не содержит контур.");
            }

            var masked = BitmapMasker.ApplyMask(
                CreateSolidImage(result.Region.Width, result.Region.Height, 10, 20, 30),
                result.FreeformPolygon);

            if (!masked.HasTransparency)
            {
                throw new InvalidOperationException("Маска произвольной формы не пометила прозрачность.");
            }

            if (masked.Pixels[3] != 0)
            {
                throw new InvalidOperationException("Пиксель вне контура не стал прозрачным.");
            }

            var centerOffset = ((masked.Height / 2) * masked.Width + masked.Width / 2) * 4;
            if (masked.Pixels[centerOffset + 3] != 255)
            {
                throw new InvalidOperationException("Пиксель внутри контура не сохранил непрозрачность.");
            }

            report.Add("overlay-freeform: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("overlay-freeform: FAIL " + ex);
            AppLogger.Error("Self-test произвольной формы.", ex);
        }

        try
        {
            var overlay = CreateOverlay(monitor);
            var selection = new PixelRect(
                monitor.Bounds.X + (int)(monitor.Bounds.Width * 0.2),
                monitor.Bounds.Y + (int)(monitor.Bounds.Height * 0.25),
                (int)(monitor.Bounds.Width * 0.4),
                (int)(monitor.Bounds.Height * 0.3));

            overlay.ApplyTestSelection(selection);
            var markup = overlay.RenderMarkupForTest(selection, addSample: false);

            if (markup is not null)
            {
                throw new InvalidOperationException("Пустая разметка должна возвращать null.");
            }

            report.Add("overlay-empty-markup: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("overlay-empty-markup: FAIL " + ex);
            AppLogger.Error("Self-test пустой разметки.", ex);
        }

        try
        {
            // Pbgra32 → Bgra32: 64/128, 32/128, 16/128 премультиплицированы в 128, 64, 32.
            var premultiplied = new byte[] { 64, 32, 16, 128 };
            var straight = QuickMarkupRenderer.UnPremultiply(premultiplied);
            var expected = new byte[] { 128, 64, 32, 128 };

            if (!straight.AsSpan().SequenceEqual(expected))
            {
                throw new InvalidOperationException(
                    $"Размультиплицирование неверно: {string.Join(",", straight)}.");
            }

            report.Add("markup-unpremultiply: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("markup-unpremultiply: FAIL " + ex);
            AppLogger.Error("Self-test размультиплицирования разметки.", ex);
        }

        try
        {
            var editor = new EditorWindow(image, "self-test", coordinator, _ => { }, copyOnOpen: false);
            ShowOffscreen(editor);
            editor.UpdateLayout();

            var rendered = editor.RenderForSelfTest();
            var editorPath = Path.Combine(directory, "editor.png");
            exporter.Save(rendered, editorPath, ScreenshotFormat.Png, 100);

            var plainPath = Path.Combine(directory, "editor-plain.png");
            exporter.Save(image, plainPath, ScreenshotFormat.Png, 100);

            var annotatedSize = new FileInfo(editorPath).Length;
            var plainSize = new FileInfo(plainPath).Length;

            editor.Close();

            if (rendered.Width != image.Width || rendered.Height != image.Height)
            {
                throw new InvalidOperationException($"Размер экспорта {rendered.Width}x{rendered.Height} не совпадает с исходным {image.Width}x{image.Height}.");
            }

            if (annotatedSize <= plainSize)
            {
                throw new InvalidOperationException("Аннотации не попали в экспорт: файл с аннотациями не больше исходного.");
            }

            report.Add($"editor: OK {rendered.Width}x{rendered.Height}, png {annotatedSize} B (plain {plainSize} B)");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("editor: FAIL " + ex);
            AppLogger.Error("Self-test редактора.", ex);
        }

        try
        {
            var settingsWindow = new SettingsWindow(settings, exporter);
            ShowOffscreen(settingsWindow);
            RenderWindowContent(settingsWindow, Path.Combine(directory, "settings.png"));
            settingsWindow.Close();
            report.Add("settings: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("settings: FAIL " + ex);
            AppLogger.Error("Self-test окна настроек.", ex);
        }

        try
        {
            var shotsFolder = Path.Combine(directory, "Screenshots");
            Directory.CreateDirectory(shotsFolder);

            for (var index = 1; index <= 3; index++)
            {
                var path = Path.Combine(shotsFolder, $"2026-11-17_12-00-0{index}.png");
                exporter.Save(image, path, ScreenshotFormat.Png, 100);
                history.Add(new ScreenshotHistoryEntry
                {
                    FilePath = path,
                    CreatedAt = DateTimeOffset.Now.AddMinutes(-index),
                    Width = image.Width,
                    Height = image.Height,
                    FileSizeBytes = new FileInfo(path).Length,
                    Format = "PNG",
                });
            }

            var historyWindow = new HistoryWindow(history);
            ShowOffscreen(historyWindow);
            RenderWindowContent(historyWindow, Path.Combine(directory, "history.png"));
            historyWindow.Close();
            report.Add("history: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("history: FAIL " + ex);
            AppLogger.Error("Self-test истории.", ex);
        }

        try
        {
            var pin = new PinWindow(image, coordinator, _ => { });
            ShowOffscreen(pin);
            RenderWindowContent(pin, Path.Combine(directory, "pin.png"));
            pin.Close();
            report.Add("pin: OK");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("pin: FAIL " + ex);
            AppLogger.Error("Self-test закреплённого окна.", ex);
        }

        if (testClipboard)
        {
            try
            {
                var clipboard = new ClipboardService();
                if (!clipboard.TryCopy(image, out var clipboardError))
                {
                    throw new InvalidOperationException("Копирование в буфер не удалось: " + clipboardError);
                }

                if (ClipboardService.TryGetClipboardImage() is null)
                {
                    throw new InvalidOperationException("Изображение не найдено в буфере обмена после копирования.");
                }

                report.Add("clipboard: OK");
            }
            catch (Exception ex)
            {
                failures++;
                report.Add("clipboard: FAIL " + ex);
                AppLogger.Error("Self-test буфера обмена.", ex);
            }
        }

        try
        {
            var before = history.GetAll().Count;
            var savedPath = coordinator.SaveImage(image);

            if (!File.Exists(savedPath))
            {
                throw new InvalidOperationException("Файл не создан: " + savedPath);
            }

            if (history.GetAll().Count != before + 1)
            {
                throw new InvalidOperationException("История не обновилась после сохранения.");
            }

            report.Add($"save: OK {Path.GetFileName(savedPath)}");
        }
        catch (Exception ex)
        {
            failures++;
            report.Add("save: FAIL " + ex);
            AppLogger.Error("Self-test сохранения.", ex);
        }
        report.Add(failures == 0 ? "RESULT: OK" : $"RESULT: FAIL ({failures})");
        File.WriteAllText(Path.Combine(directory, "report.txt"), string.Join(Environment.NewLine, report));
        return failures == 0 ? 0 : 1;
    }

    private static void ShowOffscreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;
        window.Show();
        window.UpdateLayout();
    }

    private static void RenderWindowContent(Window window, string path)
    {
        window.UpdateLayout();

        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();

        var width = Math.Max(1, (int)Math.Ceiling(content.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(content.ActualHeight));

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static RegionSelectionOverlay CreateOverlay(MonitorInfo monitor)
    {
        var overlay = new RegionSelectionOverlay(monitor);
        var frame = CreateSolidImage(monitor.Bounds.Width, monitor.Bounds.Height, 90, 50, 20);
        overlay.DesktopFrame.Source = ImageConversion.ToBitmapSource(frame);
        var content = (FrameworkElement)overlay.Content;

        var width = monitor.Bounds.Width / monitor.ScaleX;
        var height = monitor.Bounds.Height / monitor.ScaleY;

        content.Width = width;
        content.Height = height;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        return overlay;
    }

    private static void RenderContent(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();

        var width = Math.Max(1, (int)Math.Round(content.ActualWidth > 0 ? content.ActualWidth : content.Width));
        var height = Math.Max(1, (int)Math.Round(content.ActualHeight > 0 ? content.ActualHeight : content.Height));

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static CapturedImage CreateSolidImage(int width, int height, byte blue, byte green, byte red)
    {
        var pixels = new byte[width * height * 4];

        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset + 0] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = 255;
        }

        return new CapturedImage(width, height, 96, 96, pixels);
    }

    private static CapturedImage CreateGradientImage(int width, int height)
    {
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                pixels[offset + 0] = (byte)(x % 251);
                pixels[offset + 1] = (byte)(y % 241);
                pixels[offset + 2] = (byte)((x * 7 + y * 13) % 239);
                pixels[offset + 3] = 255;
            }
        }

        return new CapturedImage(width, height, 96, 96, pixels);
    }

    private static CapturedImage CreateTestImage(int dpiX, int dpiY)
    {
        const int width = 960;
        const int height = 600;
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                var wave = (int)(20 * Math.Sin(x / 40.0) + 15 * Math.Cos(y / 27.0));
                pixels[offset + 0] = (byte)Math.Clamp(40 + x * 120 / width + wave, 0, 255);
                pixels[offset + 1] = (byte)Math.Clamp(90 + y * 110 / height + wave, 0, 255);
                pixels[offset + 2] = (byte)Math.Clamp(150 - x * 70 / width + wave, 0, 255);
                pixels[offset + 3] = 255;
            }
        }

        return new CapturedImage(width, height, dpiX, dpiY, pixels);
    }
}
