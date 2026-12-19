using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace GTool.Windows;

// Read-only scene inspection keeps the audit on production components without exposing OS input.
public sealed partial class MainWindow
{
    internal IReadOnlyList<ToolChoice> UIAuditToolChoices => Choices();
    internal void UIAuditShowQuality()
    {
        link.Text = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";
        qualityHost.Child = new QualityPicker("Örnek video", [new(2160, "2160p  ·  60 fps", 1_470_000_000), new(1080, "1080p  ·  60 fps", 282_000_000), new(720, "720p", 95_000_000)], _ => { }) { Margin = new(0, 12, 0, 12) };
        L10n.Attach(qualityHost); UpdateLayout(); homeScroll.ScrollToVerticalOffset(webCard!.TranslatePoint(new(0, 0), home).Y);
    }
}

public sealed partial class ToolEditor
{
    internal bool UIAuditPreviewReady
    {
        get
        {
            if (bitmap is null || drawing.Children.Count == 0 || drawing.Children[0] is not Image { Source: BitmapSource source }) return bitmap is null;
            if (tool != "frameImage") return true;
            // The initial frame scene queues a real preview on Loaded. Await its final dimensions,
            // not just the original image or a timer interval, before claiming the scene is ready.
            return photoPreview is { IsEnabled: false } && previewGate.CurrentCount == 1 &&
                source.PixelWidth == (int)Value("Canvas width", bitmap.PixelWidth + 160) &&
                source.PixelHeight == (int)Value("Canvas height", bitmap.PixelHeight + 160);
        }
    }
}
