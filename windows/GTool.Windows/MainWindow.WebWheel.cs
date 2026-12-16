using System.Windows;
using GTool.Core;
namespace GTool.Windows;
public sealed partial class MainWindow
{
    // Set only while a wheel download runs, so the result lands in the download folder without asking.
    private string? destinationOverride;private string? editorSaveLabel;
    private static bool NeedsMediaTools(WebMediaPayload payload,string kind)=>kind is not ("image" or "photos")&&!(kind=="thumbnail"&&payload.Kind=="youtube")&&payload.Kind!="image";
    /// A wheel download opens no window: it starts at once, shows the progress strip and saves to the download folder.
    private async Task DirectDownloadAsync(WebMediaPayload payload,string kind)
    {
        if(busy)return;
        if(!tools.Ready&&NeedsMediaTools(payload,kind)){MessageBox.Show(this,L10n.Text("Choose Set up media tools once to enable web downloads."),L10n.Text("Media setup"));return;}
        string url;try{url=WebDownload.Validate(payload.Url).AbsoluteUri;}catch(ArgumentException error){MessageBox.Show(this,L10n.Text(error.Message),L10n.Text("Check your link"));return;}
        destinationOverride=preferences.Value.DownloadFolder;
        try{await RunAsync((destination,p,t)=>new WebDownload(tools).DownloadAsync(url,kind,destination,p,t,null,null),"Download "+kind);}
        finally{destinationOverride=null;}
    }
    /// The video goes to a private folder first; only the trimmed part is saved to the download folder.
    private async Task TrimDownloadAsync(WebMediaPayload payload)
    {
        if(busy)return;
        if(!tools.Ready){MessageBox.Show(this,L10n.Text("Choose Set up media tools once to enable web downloads."),L10n.Text("Media setup"));return;}
        string url;try{url=WebDownload.Validate(payload.Url).AbsoluteUri;}catch(ArgumentException error){MessageBox.Show(this,L10n.Text(error.Message),L10n.Text("Check your link"));return;}
        await TrimAfterAsync((folder,p,t)=>new WebDownload(tools).DownloadAsync(url,"video",folder,p,t,null,null));
    }
    /// Takes a clip from the past of a running YouTube stream, starting where the viewer has rewound to.
    private async Task LiveClipAsync(WebMediaPayload payload,IntPtr browser)
    {
        if(busy)return;
        if(!tools.Ready){MessageBox.Show(this,L10n.Text("Choose Set up media tools once to enable web downloads."),L10n.Text("Media setup"));return;}
        string url;try{url=WebDownload.Validate(payload.Url).AbsoluteUri;}catch(ArgumentException error){MessageBox.Show(this,L10n.Text(error.Message),L10n.Text("Check your link"));return;}
        // The live edge keeps moving, so the time spent in the window below is added to the distance.
        var dropped=System.Diagnostics.Stopwatch.StartNew();var position=Task.Run(()=>LivePlayer.Behind(browser,url));
        LiveStream? stream=null;if(!await WithToastAsync("Checking the stream…",async(_,t)=>stream=await new WebDownload(tools).InspectLiveAsync(url,t)))return;
        if(stream is null){await TrimDownloadAsync(payload);return;}
        var read=await position;var dialog=new LiveClipWindow(this,stream.Title,read);if(dialog.ShowDialog()!=true)return;
        var behind=dialog.Behind+(dialog.Edited?TimeSpan.Zero:dropped.Elapsed)+LiveClipWindow.LeadIn;if(behind>WebDownload.LiveWindow)behind=WebDownload.LiveWindow;
        await TrimAfterAsync((folder,p,t)=>new WebDownload(tools).DownloadLiveClipAsync(stream,behind,dialog.Length+LiveClipWindow.LeadIn,folder,p,t));
    }
    private async Task<bool> WithToastAsync(string label,Func<IProgress<OperationProgress>,CancellationToken,Task> work)
    {
        SetBusy(true);using var cancellation=new CancellationTokenSource();var toast=new ToastWindow(this,cancellation.Cancel);toast.Show();toast.Update(new(null,label));
        try{await work(new Progress<OperationProgress>(toast.Update),cancellation.Token);return true;}
        catch(OperationCanceledException){L10n.SetText(status,"Cancelled.");return false;}
        catch(Exception error){MessageBox.Show(this,L10n.Text(error.Message),L10n.Text("Couldn’t finish"),MessageBoxButton.OK,MessageBoxImage.Information);return false;}
        finally{toast.Close();SetBusy(false);}
    }
    /// Downloads into a private folder, opens the trim editor on it and removes the folder afterwards.
    private async Task TrimAfterAsync(Func<string,IProgress<OperationProgress>,CancellationToken,Task<IReadOnlyList<string>>> download)
    {
        var folder=Path.Combine(Path.GetTempPath(),"G-Tool-trim-"+Guid.NewGuid().ToString("N"));var previous=files.ToArray();
        try
        {
            Directory.CreateDirectory(folder);IReadOnlyList<string> downloaded=[];
            if(!await WithToastAsync("Resolving media…",async(p,t)=>downloaded=await download(folder,p,t)))return;
            var video=downloaded.FirstOrDefault(File.Exists);if(video is null)return;
            files.Clear();files.Add(video);destinationOverride=preferences.Value.DownloadFolder;editorSaveLabel="Download video  ↓";
            await EditAsync(new("trimVideo",FeatureCatalog.ToolNames.GetValueOrDefault("trimVideo","Trim Video"),"✂"));
        }
        finally
        {
            destinationOverride=null;editorSaveLabel=null;files.Clear();foreach(var path in previous)files.Add(path);Refresh();
            try{if(Directory.Exists(folder))Directory.Delete(folder,true);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){/* A preview may still hold the file; Windows cleans Temp later. */}
        }
    }
}
