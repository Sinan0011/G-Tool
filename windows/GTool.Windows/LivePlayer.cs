using System.Runtime.InteropServices;
using System.Windows.Automation;
using GTool.Core;
namespace GTool.Windows;

/// Finds how far behind live the viewer is, from the accessibility information the browser gives for the
/// player's progress bar. Only the window the link was dragged from is read, and only on the page of that video.
internal static class LivePlayer
{
    internal static TimeSpan? Behind(IntPtr browser,string url)
    {
        if(browser==IntPtr.Zero||!Uri.TryCreate(url,UriKind.Absolute,out var uri)||WebMediaPayload.YoutubeId(uri) is not {} id)return null;
        // A browser builds this information on first use, so an empty first answer is tried again.
        for(var attempt=0;attempt<8;attempt++)
        {
            try{if(Read(AutomationElement.FromHandle(browser),id) is {} found)return FromBar(found.Value,found.Minimum,found.Maximum);}
            catch(Exception error)when(error is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException){/* The page is still changing. */}
            Thread.Sleep(350);
        }
        return null;
    }
    private static RangeValuePattern.RangeValuePatternInformation? Read(AutomationElement window,string id)
    {
        foreach(AutomationElement page in window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document)))
        {
            if(!page.TryGetCurrentPattern(ValuePattern.Pattern,out var address)||!Uri.TryCreate(((ValuePattern)address).Current.Value,UriKind.Absolute,out var shown)||WebMediaPayload.YoutubeId(shown)!=id)continue;
            foreach(AutomationElement slider in page.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Slider)))
                if(slider.Current.ClassName.Contains("ytp-progress-bar",StringComparison.Ordinal)&&slider.TryGetCurrentPattern(RangeValuePattern.Pattern,out var range))return ((RangeValuePattern)range).Current;
        }
        return null;
    }
    /// Near the end of the bar the viewer is watching live, so there is no chosen place to start from.
    internal static TimeSpan? FromBar(double value,double minimum,double maximum)
    {
        var behind=maximum-value;return double.IsFinite(behind)&&value>=minimum&&behind is >=45&&behind<=WebDownload.LiveWindow.TotalSeconds?TimeSpan.FromSeconds(behind):null;
    }
}
