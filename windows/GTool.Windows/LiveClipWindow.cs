using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using GTool.Core;
namespace GTool.Windows;

/// The one question before a live clip: where it starts and how long it is.
internal sealed class LiveClipWindow:Window
{
    /// Fetched before the chosen moment, so its first words are not cut off.
    internal static readonly TimeSpan LeadIn=TimeSpan.FromSeconds(15);
    private static readonly int[] Minutes=[1,3,5,10,20,30];
    private readonly TextBox start=new(){FontSize=20,Padding=new(10,6,10,6),MaxLength=9};
    private readonly ComboBox length=new(){ItemsSource=Minutes.Select(n=>n==1?"1 minute":n+" minutes").ToArray(),SelectedIndex=2};
    private readonly Button get;private readonly string initial;
    internal TimeSpan Behind=>WebDownload.ParseBehind(start.Text)??TimeSpan.Zero;
    internal TimeSpan Length=>TimeSpan.FromMinutes(Minutes[Math.Max(0,length.SelectedIndex)]);
    internal bool Edited=>start.Text!=initial;
    internal bool CanGet=>get.IsEnabled;
    internal string StartText{get=>start.Text;set=>start.Text=value;}
    public LiveClipWindow(Window owner,string title,TimeSpan? behind)
    {
        Theme.Attach(this);L10n.Bind(this,TitleProperty,"Take a clip from the live stream");Width=MinWidth=520;Height=MinHeight=420;ResizeMode=ResizeMode.NoResize;Topmost=true;
        if(owner.IsVisible){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;}else WindowStartupLocation=WindowStartupLocation.CenterScreen;
        initial=behind is {} time?((int)time.TotalHours).ToString(CultureInfo.InvariantCulture)+time.ToString(@"\:mm\:ss",CultureInfo.InvariantCulture):"";start.Text=initial;
        L10n.Choices(length);var content=new StackPanel{Margin=new(26)};Content=content;
        content.Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new(0,0,0,16)});
        content.Children.Add(Caption("How far behind live should it start?"));content.Children.Add(start);
        content.Children.Add(Note(behind is null?"Your place in the player could not be read, or you are watching live. Type how far back to go, for example 1:02:15 or 5 for five minutes.":"Read from your browser: the clip starts where you are watching."));
        content.Children.Add(Caption("How long should the clip be?"));content.Children.Add(length);content.Children.Add(Note("You can trim the exact start and end in the next step."));
        get=MainWindow.Primary("Get the clip",()=>DialogResult=true);get.IsDefault=true;var cancel=MainWindow.Button("Cancel",()=>Close());cancel.IsCancel=true;
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,12,0,0)};row.Children.Add(cancel);row.Children.Add(get);content.Children.Add(row);
        AutomationProperties.SetAutomationId(start,"LiveClipStart");AutomationProperties.SetAutomationId(length,"LiveClipLength");AutomationProperties.SetAutomationId(get,"LiveClipGet");
        void Check()=>get.IsEnabled=WebDownload.ParseBehind(start.Text) is not null;start.TextChanged+=(_,_)=>Check();Check();
        Loaded+=(_,_)=>{Activate();if(initial.Length==0)Keyboard.Focus(start);else Keyboard.Focus(get);};
    }
    private static TextBlock Caption(string text)=>L10n.Label(new TextBlock{Text=text,FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,6)});
    private static TextBlock Note(string text){var note=L10n.Label(new TextBlock{Text=text,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,16)});note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");return note;}
}
