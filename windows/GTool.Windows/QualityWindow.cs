using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using GTool.Core;
namespace GTool.Windows;

/// Every quality a video has, best first, with the buttons that answer the question. The download card on Home
/// shows it in place; a wheel download, which has no page of its own, shows it in a small window.
internal sealed class QualityPicker:StackPanel
{
    private readonly ListBox list=new(){MaxHeight=420};private readonly IReadOnlyList<WebQuality> qualities;private readonly Action<bool> done;
    internal int Count=>list.Items.Count;
    /// Null means the best one, which needs no limit.
    internal int? ChosenHeight=>list.SelectedIndex<=0?null:qualities[list.SelectedIndex].Height;
    public QualityPicker(string title,IReadOnlyList<WebQuality> qualities,Action<bool> done)
    {
        this.qualities=qualities;this.done=done;
        Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new(0,0,0,14)});
        for(var n=0;n<qualities.Count;n++)
        {
            var row=new DockPanel{Margin=new(6,5,6,5)};var size=new TextBlock{Text=Size(qualities[n].Bytes),FontSize=13};size.SetResourceReference(TextBlock.ForegroundProperty,"Muted");DockPanel.SetDock(size,Dock.Right);row.Children.Add(size);
            row.Children.Add(new TextBlock{Text=qualities[n].Name+(n==0?"  ·  "+L10n.Text("Best"):""),FontSize=15,FontWeight=n==0?FontWeights.SemiBold:FontWeights.Normal});
            var item=new ListBoxItem{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch};AutomationProperties.SetName(item,qualities[n].Name+" "+size.Text);item.MouseDoubleClick+=(_,_)=>done(true);list.Items.Add(item);
        }
        list.SelectedIndex=0;Children.Add(list);
        var get=MainWindow.Primary("Download",()=>done(true));var cancel=MainWindow.Button("Cancel",()=>done(false));
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,18,0,0)};buttons.Children.Add(cancel);buttons.Children.Add(get);Children.Add(buttons);
        AutomationProperties.SetAutomationId(list,"VideoQuality");AutomationProperties.SetAutomationId(get,"VideoQualityDownload");
    }
    internal void FocusList(){UpdateLayout();if(list.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)Keyboard.Focus(first);}
    /// Enter downloads and Escape cancels, wherever the focus is inside the list.
    internal bool HandleKey(Key key)
    {
        if(key==Key.Escape){done(false);return true;}
        if(key!=Key.Enter||Keyboard.FocusedElement is Button)return false;done(true);return true;
    }
    internal static string Size(long? bytes)=>bytes is not {} n?"":n>=1_000_000_000?"~"+(n/1e9).ToString("0.0",CultureInfo.CurrentCulture)+" GB":"~"+Math.Max(1,Math.Round(n/1e6)).ToString("0",CultureInfo.CurrentCulture)+" MB";
}
internal sealed class QualityWindow:Window
{
    private readonly QualityPicker picker;
    internal int Count=>picker.Count;
    internal int? ChosenHeight=>picker.ChosenHeight;
    public QualityWindow(Window owner,string title,IReadOnlyList<WebQuality> qualities)
    {
        Theme.Attach(this);L10n.Bind(this,TitleProperty,"Choose the video quality");Width=MinWidth=460;Height=MinHeight=208+46*Math.Min(qualities.Count,9);ResizeMode=ResizeMode.NoResize;Topmost=true;
        if(owner.IsVisible){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;}else WindowStartupLocation=WindowStartupLocation.CenterScreen;
        picker=new(title,qualities,go=>DialogResult=go){Margin=new(26)};Content=picker;
        PreviewKeyDown+=(_,e)=>{if(picker.HandleKey(e.Key))e.Handled=true;};Loaded+=(_,_)=>{Activate();picker.FocusList();};
    }
}
