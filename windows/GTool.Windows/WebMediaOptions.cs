using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GTool.Core;
namespace GTool.Windows;
public sealed partial class MainWindow
{
    private readonly TextBlock webSummary=new(){TextWrapping=TextWrapping.Wrap,Margin=new(4,12,4,12)};
    private (string Link,IReadOnlyList<string>? Urls,ShownImage? Shown) largerImages=("",null,null);
    private const string PrivateHint="Instagram photo posts open a photo selection. Reel links offer video and audio. For a picture that only you can see, drag the picture itself from your browser.";
    private readonly Border qualityHost=new();private Action<bool>? answerQuality;private readonly TextBlock downloadLocation=Text("",12,"Muted",localize:false);
    private readonly StackPanel photoChoices=new();private readonly HashSet<int> selectedWebPhotos=[];private CancellationTokenSource? inspection;private string? inspectedLink,webPayloadKind;
    private void BuildWebOptions()
    {
        var buttons=new WrapPanel();buttons.Children.Add(Button("Find media",async()=>await InspectWebLinkAsync()));buttons.Children.Add(Button("Paste link",()=>{try{link.Text=Clipboard.GetText();}catch(Exception e)when(ClipboardImport.IsClipboardError(e)){L10n.SetText(webSummary,"Clipboard is busy. Try Paste again.");}}));webContent.Children.Add(buttons);L10n.SetText(webSummary,"Paste a link to begin.");webContent.Children.Add(webSummary);
        webContent.Children.Add(photoChoices);webContent.Children.Add(qualityHost);
        var destination=new DockPanel{Margin=new(0,4,0,6)};downloadLocation.Text=preferences.Value.DownloadFolder;var change=Button("Change…",()=>{var picker=new OpenFolderDialog{Title=L10n.Text("Save downloaded media to…")};if(picker.ShowDialog(this)==true){preferences.Save(preferences.Value with{DownloadFolder=picker.FolderName});downloadLocation.Text=picker.FolderName;}});DockPanel.SetDock(change,Dock.Right);destination.Children.Add(change);destination.Children.Add(downloadLocation);webContent.Children.Add(destination);
        webContent.Children.Add(Text(PrivateHint,11,"Muted"));
        link.TextChanged+=(_,_)=>{inspection?.Cancel();answerQuality?.Invoke(false);inspectedLink=null;photoChoices.Children.Clear();selectedWebPhotos.Clear();var payload=WebMediaPayload.Parse(link.Text);if(payload is not null&&payload.Kind!=webPayloadKind){webPayloadKind=payload.Kind;SetDownloadKind(payload);}L10n.SetText(webSummary,"Choose Find media to inspect this link.");};
    }
    private async Task InspectWebLinkAsync()
    {
        if(busy)return;inspection?.Cancel();var pending=new CancellationTokenSource();inspection=pending;var input=link.Text;var payload=WebMediaPayload.Parse(input);if(payload is null){L10n.SetText(webSummary,"Paste one complete link.");return;}
        SetDownloadKind(payload,downloadKind.SelectedItem as string);photoChoices.Children.Clear();selectedWebPhotos.Clear();L10n.SetText(webSummary,"Finding the media…");
        try
        {
            var engine=new WebDownload(tools);
            if(payload.Kind=="instagramPhotos")
            {
                if(!tools.Ready)throw new InvalidOperationException("Set up media tools once to inspect Instagram posts.");var photos=await engine.InspectPhotosAsync(payload.Url,pending.Token);if(input!=link.Text||pending.IsCancellationRequested)return;
                L10n.SetText(webSummary,$"{photos.Length} photos · full-frame images · saved in post order");var row=new WrapPanel();row.Children.Add(Button("All",()=>{foreach(var box in photoChoices.Children.OfType<CheckBox>())box.IsChecked=true;}));row.Children.Add(Button("None",()=>{foreach(var box in photoChoices.Children.OfType<CheckBox>())box.IsChecked=false;}));photoChoices.Children.Add(row);
                foreach(var photo in photos){selectedWebPhotos.Add(photo.Id);var box=new CheckBox{Content=$"Photo {photo.Id}  ·  {photo.Width} × {photo.Height}",IsChecked=true,Margin=new(4,9,4,9)};box.Checked+=(_,_)=>selectedWebPhotos.Add(photo.Id);box.Unchecked+=(_,_)=>selectedWebPhotos.Remove(photo.Id);photoChoices.Children.Add(box);}
            }
            else if(payload.Kind is "image" or "steamPage"||downloadKind.SelectedItem as string=="thumbnail")L10n.SetText(webSummary,payload.Kind is "image" or "steamPage"?"Original image · ready to download":"YouTube thumbnail · best available full-size image");
            else
            {
                if(!tools.Ready)throw new InvalidOperationException("Set up media tools once to inspect this media.");var info=await engine.InspectAsync(payload.Url,pending.Token);if(input!=link.Text||pending.IsCancellationRequested)return;webSummary.Text=info.Title+"\n"+info.Site+(info.Duration is {} seconds?" · "+TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss"):"");if(info.AudioOnly){downloadKind.ItemsSource=new[]{"audio"};downloadKind.SelectedIndex=0;}
            }
            inspectedLink=input;
        }catch(OperationCanceledException){}catch(Exception error){if(!pending.IsCancellationRequested)L10n.SetText(webSummary,error.Message);}finally{if(inspection==pending)inspection=null;pending.Dispose();}
    }
}
