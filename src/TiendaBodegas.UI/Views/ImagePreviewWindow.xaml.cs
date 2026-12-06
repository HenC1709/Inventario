using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Safe internal WPF viewer for local image proof attachments (PNG, JPG, WEBP) without invoking ShellExecute.
/// </summary>
public partial class ImagePreviewWindow : Window
{
    /// <summary>Initializes the preview window and loads the image bytes into memory without locking the file.</summary>
    public ImagePreviewWindow(string imageFilePath)
    {
        InitializeComponent();

        FileNameTextBlock.Text = Path.GetFileName(imageFilePath);

        var bitmap = new BitmapImage();
        using (var stream = new FileStream(imageFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
        }

        bitmap.Freeze();
        PreviewImage.Source = bitmap;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
