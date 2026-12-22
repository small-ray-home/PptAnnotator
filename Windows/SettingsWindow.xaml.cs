using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PptAnnotator.Models;
using PptAnnotator.Services;

namespace PptAnnotator.Windows;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private bool _initialized;

    public SettingsWindow(SettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        LoadIntoUi(_settingsService.Current);
        _initialized = true;
        UpdateLabels();
    }

    private void LoadIntoUi(AppSettings s)
    {
        ChkAutoStart.IsChecked = AutoStartService.IsEnabled() || s.AutoStart;
        ChkAutoShow.IsChecked = s.AutoShowOnSlideShow;
        TxtHotkey.Text = s.ToggleHotkey;

        CmbSaveMode.SelectedIndex = Math.Clamp((int)s.SaveMode, 0, 2);
        TxtCopySuffix.Text = s.CopySuffix;
        SldExportScale.Value = Math.Clamp(s.ExportScale, 1.0, 3.0);

        TxtPenThin.Text = s.PenThinSize.ToString(CultureInfo.InvariantCulture);
        TxtPenMedium.Text = s.PenMediumSize.ToString(CultureInfo.InvariantCulture);
        TxtPenThick.Text = s.PenThickSize.ToString(CultureInfo.InvariantCulture);

        TxtHlThin.Text = s.HighlighterThinSize.ToString(CultureInfo.InvariantCulture);
        TxtHlMedium.Text = s.HighlighterMediumSize.ToString(CultureInfo.InvariantCulture);
        TxtHlThick.Text = s.HighlighterThickSize.ToString(CultureInfo.InvariantCulture);
        SldHlAlpha.Value = Math.Clamp(s.HighlighterAlpha, (byte)40, (byte)220);

        SldEraserSize.Value = Math.Clamp(s.EraserSize, 10, 100);
        ChkPalmErase.IsChecked = s.EnablePalmErase;
        SldPalmThreshold.Value = Math.Clamp(s.PalmEraseThresholdPx, 24, 140);
        SldPalmSize.Value = Math.Clamp(s.PalmEraserSize, 40, 220);

        SldOpacity.Value = Math.Clamp(s.ToolbarOpacity, 0.4, 1.0);
        SldScale.Value = Math.Clamp(s.ToolbarScale, 0.75, 1.4);
        SldBottomMargin.Value = Math.Clamp(s.ToolbarBottomMargin, 4, 120);
        ChkRememberPos.IsChecked = s.RememberToolbarHorizontalPosition;
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized) return;
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        LblExportScale.Text = $"{SldExportScale.Value:0.0}x";
        LblHlAlpha.Text = $"{Math.Round(SldHlAlpha.Value / 255.0 * 100):0}%";
        LblEraserSize.Text = $"{Math.Round(SldEraserSize.Value)} px";
        LblPalmThreshold.Text = $"{Math.Round(SldPalmThreshold.Value)} px";
        LblPalmSize.Text = $"{Math.Round(SldPalmSize.Value)} px";
        LblOpacity.Text = $"{Math.Round(SldOpacity.Value * 100):0}%";
        LblScale.Text = $"{Math.Round(SldScale.Value * 100):0}%";
        LblBottomMargin.Text = $"{Math.Round(SldBottomMargin.Value)} px";
    }

    private static double ParseDouble(string text, double fallback, double min, double max)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            return Math.Clamp(val, min, max);
        return fallback;
    }

    private void BtnReset_Click(object sender, RoutedEventArgs e)
    {
        LoadIntoUi(new AppSettings());
        UpdateLabels();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var updated = _settingsService.Current.Clone();

        updated.AutoStart = ChkAutoStart.IsChecked == true;
        updated.AutoShowOnSlideShow = ChkAutoShow.IsChecked == true;
        updated.ToggleHotkey = string.IsNullOrWhiteSpace(TxtHotkey.Text) ? "Ctrl+Shift+T" : TxtHotkey.Text.Trim();

        updated.SaveMode = (SaveInkMode)Math.Clamp(CmbSaveMode.SelectedIndex, 0, 2);
        updated.CopySuffix = string.IsNullOrWhiteSpace(TxtCopySuffix.Text) ? "_筆記" : TxtCopySuffix.Text.Trim();
        updated.ExportScale = Math.Round(SldExportScale.Value, 1);

        updated.PenThinSize = ParseDouble(TxtPenThin.Text, 2.5, 1, 40);
        updated.PenMediumSize = ParseDouble(TxtPenMedium.Text, 5.0, 1, 50);
        updated.PenThickSize = ParseDouble(TxtPenThick.Text, 9.0, 1, 60);

        updated.HighlighterThinSize = ParseDouble(TxtHlThin.Text, 16, 6, 80);
        updated.HighlighterMediumSize = ParseDouble(TxtHlMedium.Text, 28, 6, 100);
        updated.HighlighterThickSize = ParseDouble(TxtHlThick.Text, 42, 6, 120);
        updated.HighlighterAlpha = (byte)Math.Clamp(Math.Round(SldHlAlpha.Value), 40, 220);

        updated.EraserSize = Math.Round(SldEraserSize.Value);
        updated.EnablePalmErase = ChkPalmErase.IsChecked == true;
        updated.PalmEraseThresholdPx = Math.Round(SldPalmThreshold.Value);
        updated.PalmEraserSize = Math.Round(SldPalmSize.Value);

        updated.ToolbarOpacity = Math.Round(SldOpacity.Value, 2);
        updated.ToolbarScale = Math.Round(SldScale.Value, 2);
        updated.ToolbarBottomMargin = Math.Round(SldBottomMargin.Value);
        updated.RememberToolbarHorizontalPosition = ChkRememberPos.IsChecked == true;
        if (!updated.RememberToolbarHorizontalPosition)
            updated.LastToolbarOffsetFromCenterX = null;

        AutoStartService.SetEnabled(updated.AutoStart);
        _settingsService.Save(updated);
        Close();
    }
}
