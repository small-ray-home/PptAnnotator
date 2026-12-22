using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PptAnnotator.Services;

public sealed record SlideShowSnapshot(
    bool IsActive,
    string PresentationKey,
    string PresentationName,
    string PresentationFullPath,
    int SlideId,
    int CurrentSlideIndex,
    int TotalSlides,
    NativeMethods.RECT WindowRect,
    IntPtr SlideShowHwnd);

public sealed class PowerPointService
{
    public SlideShowSnapshot? GetCurrentSlideShow()
    {
        object? appObj = NativeMethods.TryGetActiveObject("PowerPoint.Application");
        if (appObj is null)
            return null;

        try
        {
            dynamic app = appObj;
            dynamic windows = app.SlideShowWindows;
            int count = (int)windows.Count;
            if (count <= 0)
                return null;

            dynamic ssWin = windows[1];
            dynamic view = ssWin.View;
            dynamic pres = ssWin.Presentation;
            dynamic slide = view.Slide;

            string fullName = string.Empty;
            string presName = string.Empty;
            try { fullName = Convert.ToString(pres.FullName) ?? string.Empty; } catch { }
            try { presName = Convert.ToString(pres.Name) ?? "Presentation"; } catch { presName = "Presentation"; }

            string key = string.IsNullOrWhiteSpace(fullName) ? presName : fullName;
            int slideId = Convert.ToInt32(slide.SlideID);
            int currentPos = Convert.ToInt32(view.CurrentShowPosition);
            int totalSlides = Convert.ToInt32(pres.Slides.Count);

            IntPtr hwnd = IntPtr.Zero;
            try
            {
                long rawHwnd = Convert.ToInt64(ssWin.HWND);
                hwnd = new IntPtr(rawHwnd);
            }
            catch
            {
                hwnd = NativeMethods.FindWindow("screenClass", null);
            }

            NativeMethods.RECT rect;
            if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out rect) || rect.Width <= 0 || rect.Height <= 0)
            {
                rect = new NativeMethods.RECT
                {
                    Left = 0,
                    Top = 0,
                    Right = (int)SystemParameters.PrimaryScreenWidth,
                    Bottom = (int)SystemParameters.PrimaryScreenHeight
                };
            }

            return new SlideShowSnapshot(
                IsActive: true,
                PresentationKey: key,
                PresentationName: presName,
                PresentationFullPath: fullName,
                SlideId: slideId,
                CurrentSlideIndex: currentPos,
                TotalSlides: totalSlides,
                WindowRect: rect,
                SlideShowHwnd: hwnd);
        }
        catch
        {
            return null;
        }
    }

    public void NextSlide()
    {
        TryExecuteOnActiveView(view => view.Next());
    }

    public void PreviousSlide()
    {
        TryExecuteOnActiveView(view => view.Previous());
    }

    public void ExitSlideShow()
    {
        TryExecuteOnActiveView(view => view.Exit());
    }

    private static void TryExecuteOnActiveView(Action<dynamic> action)
    {
        object? appObj = NativeMethods.TryGetActiveObject("PowerPoint.Application");
        if (appObj is null) return;

        try
        {
            dynamic app = appObj;
            if ((int)app.SlideShowWindows.Count <= 0) return;
            dynamic view = app.SlideShowWindows[1].View;
            action(view);
        }
        catch
        {
            // Ignore transient COM busy errors (e.g., during slide animation).
        }
    }

    /// <summary>
    /// Writes annotated slide ink as transparent high-DPI PNG images onto matching slides.
    /// Returns the saved file path on success, or null if saving failed.
    /// </summary>
    public string? SaveInkToPresentation(
        string presentationKey,
        IReadOnlyList<SlideInkEntry> annotatedSlides,
        bool saveAsCopy,
        string copySuffix,
        double exportScale)
    {
        if (annotatedSlides.Count == 0) return null;

        object? appObj = NativeMethods.TryGetActiveObject("PowerPoint.Application");
        if (appObj is null) return null;

        var tempFiles = new List<string>();
        try
        {
            dynamic app = appObj;
            dynamic? targetPres = null;

            int presCount = (int)app.Presentations.Count;
            for (int i = 1; i <= presCount; i++)
            {
                dynamic p = app.Presentations[i];
                string fn = string.Empty;
                string n = string.Empty;
                try { fn = Convert.ToString(p.FullName) ?? string.Empty; } catch { }
                try { n = Convert.ToString(p.Name) ?? string.Empty; } catch { }
                string k = string.IsNullOrWhiteSpace(fn) ? n : fn;
                if (string.Equals(k, presentationKey, StringComparison.OrdinalIgnoreCase))
                {
                    targetPres = p;
                    break;
                }
            }

            if (targetPres is null)
                return null;

            float slideWidth = Convert.ToSingle(targetPres.PageSetup.SlideWidth);
            float slideHeight = Convert.ToSingle(targetPres.PageSetup.SlideHeight);

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            foreach (var entry in annotatedSlides)
            {
                if (entry.Strokes.Count == 0) continue;

                dynamic? slide = null;
                try
                {
                    slide = targetPres.Slides.FindBySlideID(entry.SlideId);
                }
                catch
                {
                    try { slide = targetPres.Slides[entry.SlideIndex]; } catch { }
                }

                if (slide is null) continue;

                double canvasW = entry.CanvasWidth > 10 ? entry.CanvasWidth : SystemParameters.PrimaryScreenWidth;
                double canvasH = entry.CanvasHeight > 10 ? entry.CanvasHeight : SystemParameters.PrimaryScreenHeight;

                string pngPath = Path.Combine(Path.GetTempPath(), $"ppt_ink_{entry.SlideId}_{stamp}.png");
                RenderStrokesToPng(entry.Strokes, canvasW, canvasH, exportScale, pngPath);
                tempFiles.Add(pngPath);

                // LinkToFile = 0 (msoFalse), SaveWithDocument = -1 (msoTrue)
                dynamic shape = slide.Shapes.AddPicture(pngPath, 0, -1, 0f, 0f, slideWidth, slideHeight);
                shape.Name = $"PPTAnnotator_Ink_{entry.SlideId}_{stamp}";
            }

            string origFullPath = string.Empty;
            try { origFullPath = Convert.ToString(targetPres.FullName) ?? string.Empty; } catch { }

            if (saveAsCopy)
            {
                string savePath;
                if (!string.IsNullOrWhiteSpace(origFullPath) && Path.HasExtension(origFullPath))
                {
                    var dir = Path.GetDirectoryName(origFullPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    var baseName = Path.GetFileNameWithoutExtension(origFullPath);
                    var ext = Path.GetExtension(origFullPath);
                    var suffix = string.IsNullOrWhiteSpace(copySuffix) ? "_筆記" : copySuffix;
                    savePath = Path.Combine(dir, $"{baseName}{suffix}{ext}");
                }
                else
                {
                    var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    savePath = Path.Combine(desktop, $"簡報筆記_{stamp}.pptx");
                }

                targetPres.SaveCopyAs(savePath);
                return savePath;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(origFullPath) && Path.HasExtension(origFullPath))
                {
                    targetPres.Save();
                    return origFullPath;
                }
                else
                {
                    var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    var savePath = Path.Combine(desktop, $"簡報筆記_{stamp}.pptx");
                    targetPres.SaveAs(savePath);
                    return savePath;
                }
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            foreach (var f in tempFiles)
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
            }
        }
    }

    private static void RenderStrokesToPng(
        StrokeCollection strokes,
        double canvasWidth,
        double canvasHeight,
        double scale,
        string outputPath)
    {
        double clampedScale = Math.Clamp(scale, 1.0, 3.0);
        int pixelW = Math.Max(1, (int)Math.Round(canvasWidth * clampedScale));
        int pixelH = Math.Max(1, (int)Math.Round(canvasHeight * clampedScale));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(clampedScale, clampedScale));
            strokes.Draw(dc);
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(pixelW, pixelH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }
}
