namespace PptAnnotator.Models;

public enum SaveInkMode
{
    Ask = 0,
    OverwriteOriginal = 1,
    SaveAsCopy = 2
}

public enum ToolMode
{
    Mouse = 0,
    Pen = 1,
    Highlighter = 2,
    Eraser = 3
}

public class AppSettings
{
    // General
    public bool AutoStart { get; set; } = true;
    public bool AutoShowOnSlideShow { get; set; } = true;
    public string ToggleHotkey { get; set; } = "Ctrl+Shift+T";

    // Saving ink to PPT
    public SaveInkMode SaveMode { get; set; } = SaveInkMode.Ask;
    public string CopySuffix { get; set; } = "_筆記";
    public double ExportScale { get; set; } = 2.0;

    // Pen & Highlighter defaults
    public string LastColorHex { get; set; } = "#E53935";
    public string LastHighlighterColorHex { get; set; } = "#FFEB3B";
    public int PenThicknessLevel { get; set; } = 1; // 0=細, 1=中, 2=粗
    public int HighlighterThicknessLevel { get; set; } = 1;

    public double PenThinSize { get; set; } = 2.5;
    public double PenMediumSize { get; set; } = 5.0;
    public double PenThickSize { get; set; } = 9.0;

    public double HighlighterThinSize { get; set; } = 16.0;
    public double HighlighterMediumSize { get; set; } = 28.0;
    public double HighlighterThickSize { get; set; } = 42.0;
    public byte HighlighterAlpha { get; set; } = 110;

    // Eraser & Palm erase
    public double EraserSize { get; set; } = 28.0;
    public bool EnablePalmErase { get; set; } = true;
    public double PalmEraseThresholdPx { get; set; } = 120.0;
    public double PalmEraserSize { get; set; } = 96.0;

    // Toolbar appearance & position
    public double ToolbarOpacity { get; set; } = 0.96;
    public double ToolbarScale { get; set; } = 1.0;
    public double ToolbarBottomMargin { get; set; } = 22.0;
    public bool RememberToolbarHorizontalPosition { get; set; } = true;
    public double? LastToolbarOffsetFromCenterX { get; set; }

    public double GetPenSize(int level) => level switch
    {
        0 => Math.Clamp(PenThinSize, 1, 40),
        2 => Math.Clamp(PenThickSize, 1, 60),
        _ => Math.Clamp(PenMediumSize, 1, 50)
    };

    public double GetHighlighterSize(int level) => level switch
    {
        0 => Math.Clamp(HighlighterThinSize, 6, 80),
        2 => Math.Clamp(HighlighterThickSize, 6, 120),
        _ => Math.Clamp(HighlighterMediumSize, 6, 100)
    };

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
