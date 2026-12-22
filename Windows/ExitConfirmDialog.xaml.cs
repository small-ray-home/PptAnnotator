using System.Windows;

namespace PptAnnotator.Windows;

public enum ExitInkAction
{
    Cancel = 0,
    DiscardAndExit = 1,
    SaveOriginalAndExit = 2,
    SaveCopyAndExit = 3
}

public partial class ExitConfirmDialog : Window
{
    public ExitInkAction Result { get; private set; } = ExitInkAction.Cancel;

    public ExitConfirmDialog(int annotatedSlideCount, string copySuffix, bool allowCancel)
    {
        InitializeComponent();
        SubtitleText.Text = $"本次放映共有 {annotatedSlideCount} 頁有畫記筆跡。請選擇要如何處理這些筆跡：";
        BtnSaveCopy.Content = $"另存「{copySuffix}」複本並離開";
        BtnCancel.Visibility = allowCancel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnOverwrite_Click(object sender, RoutedEventArgs e)
    {
        Result = ExitInkAction.SaveOriginalAndExit;
        DialogResult = true;
    }

    private void BtnSaveCopy_Click(object sender, RoutedEventArgs e)
    {
        Result = ExitInkAction.SaveCopyAndExit;
        DialogResult = true;
    }

    private void BtnDiscard_Click(object sender, RoutedEventArgs e)
    {
        Result = ExitInkAction.DiscardAndExit;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        Result = ExitInkAction.Cancel;
        DialogResult = false;
    }
}
