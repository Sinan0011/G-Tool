using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
namespace GTool.Core;

public sealed record LiveTrack(string Url,double SegmentSeconds,int Height);
public sealed record LiveStream(string Id,string Title,LiveTrack Video,LiveTrack Audio);
internal sealed record LiveSegment(long Number,long Head);

/// Clips from the past of a running YouTube stream. YouTube keeps a live stream as short numbered
/// pieces; only the pieces that cover the clip are fetched, never the whole stream.
public sealed partial class WebDownload
{
    /// How far back YouTube lets viewers rewind, and the longest clip that is fetched in one go.
    public static readonly TimeSpan LiveWindow=TimeSpan.FromHours(12),LongestClip=TimeSpan.FromMinutes(30);
    private const string NotRewindable="This live stream can’t be rewound, so a clip can’t be taken from it.";

    /// Null when the link is a finished video.
    public async Task<LiveStream?> InspectLiveAsync(string input,CancellationToken token=default)
    {
        var uri=Validate(WebMediaPayload.Parse(input)?.Url??input);if(WebMediaPayload.YoutubeId(uri) is null)throw new ArgumentException("Clips can be taken from YouTube live streams only.");
        await PublicNetwork.EnsurePublicAsync(uri,token);
        var result=await ProcessRunner.RunAsync(tools.Executable("yt-dlp"),["--ignore-config","--no-playlist","--no-cache-dir","--skip-download","--live-from-start","--dump-single-json","--no-progress","--js-runtimes","deno:"+tools.Executable("deno"),"--",uri.AbsoluteUri],token);
        return ParseLive(result.Output);
    }
    public static LiveStream? ParseLive(string json)
    {
        using var doc=JsonDocument.Parse(json);var item=doc.RootElement;
        static string Text(JsonElement source,string name)=>source.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
        static double Number(JsonElement source,string name)=>source.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out var n)&&double.IsFinite(n)?n:0;
        var state=Text(item,"live_status");if(state=="is_upcoming")throw new InvalidDataException("This stream has not started yet.");
        if(state!="is_live"&&!(item.TryGetProperty("is_live",out var live)&&live.ValueKind==JsonValueKind.True))return null;
        var formats=item.TryGetProperty("formats",out var list)&&list.ValueKind==JsonValueKind.Array?list.EnumerateArray().Where(f=>f.ValueKind==JsonValueKind.Object&&Number(f,"target_duration") is >0 and <=60&&IsMediaServer(Text(f,"url"))&&!(f.TryGetProperty("has_drm",out var drm)&&drm.ValueKind==JsonValueKind.True)).ToArray():[];
        // H.264 and AAC open in the editor without converting first.
        var video=formats.Where(f=>Text(f,"vcodec").StartsWith("avc1",StringComparison.Ordinal)).OrderByDescending(f=>Number(f,"height")).ThenByDescending(f=>Number(f,"fps")).ThenByDescending(f=>Number(f,"tbr")).FirstOrDefault();
        var audio=formats.Where(f=>Text(f,"vcodec")=="none"&&Text(f,"acodec").StartsWith("mp4a",StringComparison.Ordinal)).OrderByDescending(f=>Number(f,"tbr")).FirstOrDefault();
        if(video.ValueKind!=JsonValueKind.Object||audio.ValueKind!=JsonValueKind.Object)throw new InvalidDataException(NotRewindable);
        LiveTrack Track(JsonElement f)=>new(Text(f,"url"),Number(f,"target_duration"),(int)Number(f,"height"));
        return new(Text(item,"id"),Text(item,"title"),Track(video),Track(audio));
    }
    private static bool IsMediaServer(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var uri)&&IsMediaServer(uri);
    private static bool IsMediaServer(Uri uri)=>uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo.Length==0&&uri.IdnHost.EndsWith(".googlevideo.com",StringComparison.OrdinalIgnoreCase);

    /// First and last piece of a clip that starts `behind` the live edge.
    public static (long First,long Last) LiveRange(long head,double segmentSeconds,TimeSpan behind,TimeSpan length)
    {
        if(head<0||segmentSeconds is not (>0 and <=60)||behind<=TimeSpan.Zero||behind>LiveWindow||length<=TimeSpan.Zero||length>LongestClip+TimeSpan.FromMinutes(1))throw new ArgumentException("Choose a time within the last 12 hours and a clip of up to 30 minutes.");
        var first=head-(long)Math.Ceiling(behind.TotalSeconds/segmentSeconds);if(first<0)first=0;
        return (first,Math.Min(head,first+(long)Math.Ceiling(length.TotalSeconds/segmentSeconds)));
    }
    /// Reads "1:02:15", "62:15" or plain minutes such as "62". Null when it is not a time.
    public static TimeSpan? ParseBehind(string? text)
    {
        var parts=(text??"").Trim().TrimStart('-','−').Trim().Split(':','.');if(parts.Length is 0 or >3)return null;var values=new int[parts.Length];
        for(var n=0;n<parts.Length;n++)if(parts[n].Length is 0 or >4||!int.TryParse(parts[n],NumberStyles.None,CultureInfo.InvariantCulture,out values[n])||n>0&&values[n]>59)return null;
        var time=parts.Length switch{1=>new TimeSpan(0,values[0],0),2=>new TimeSpan(0,values[0],values[1]),_=>new TimeSpan(values[0],values[1],values[2])};
        return time>TimeSpan.Zero&&time<=LiveWindow?time:null;
    }
    public async Task<IReadOnlyList<string>> DownloadLiveClipAsync(LiveStream stream,TimeSpan behind,TimeSpan length,string destination,IProgress<OperationProgress>? progress=null,CancellationToken token=default)
    {
        progress?.Report(new(null,"Finding that moment in the stream…"));
        using var tx=new ExportTransaction(destination);using var handler=PublicNetwork.Handler();using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(60)};client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        var head=(await FetchSegmentAsync(client,stream.Audio.Url,null,null,token)??throw new IOException(NotRewindable)).Head;
        var (first,last)=LiveRange(head,stream.Video.SegmentSeconds,behind,length);var count=(int)(last-first+1);var parts=Path.Combine(tx.StagingDirectory,"parts");Directory.CreateDirectory(parts);
        string Part(string kind,long n)=>Path.Combine(parts,kind+n.ToString(CultureInfo.InvariantCulture));
        var ready=new bool[count];var done=0;
        await Parallel.ForEachAsync(Enumerable.Range(0,count),new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=token},async(index,cancel)=>
        {
            var number=first+index;
            // A piece is used only when both picture and sound exist, so they stay together across a gap in the stream.
            ready[index]=await FetchSegmentAsync(client,stream.Audio.Url,number,Part("a",number),cancel) is not null&&await FetchSegmentAsync(client,stream.Video.Url,number,Part("v",number),cancel) is not null;
            progress?.Report(new(.95*Interlocked.Increment(ref done)/count,"Downloading the clip…"));
        });
        if(ready.Count(r=>r)*2<count)throw new IOException("That part of the stream is no longer available. Try a more recent moment.");
        foreach(var kind in new[]{"v","a"})
        {
            await using var joined=File.Create(Path.Combine(parts,kind+".mp4"));
            for(var index=0;index<count;index++){if(!ready[index])continue;var part=Part(kind,first+index);await using(var source=File.OpenRead(part))await source.CopyToAsync(joined,token);File.Delete(part);}
        }
        progress?.Report(new(.97,"Saving files…"));
        var output=Path.Combine(tx.StagingDirectory,LiveName(stream));
        await ProcessRunner.RunAsync(tools.Executable("ffmpeg"),["-hide_banner","-loglevel","error","-nostdin","-i",Path.Combine(parts,"v.mp4"),"-i",Path.Combine(parts,"a.mp4"),"-map","0:v:0","-map","1:a:0","-c","copy","-avoid_negative_ts","make_zero","-movflags","+faststart",output],token);
        return Marked(new("https://www.youtube.com/watch?v="+stream.Id),tx.Publish([output],token));
    }
    internal static string LiveName(LiveStream stream)
    {
        var invalid=Path.GetInvalidFileNameChars();var title=new string(stream.Title.Where(c=>!char.IsControl(c)&&!char.IsSurrogate(c)&&!invalid.Contains(c)).ToArray()).Trim(' ','.');
        if(title.Length>100)title=title[..100].TrimEnd(' ','.');return (title.Length==0?"YouTube":title)+" ["+new string(stream.Id.Where(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_').ToArray())+"] clip.mp4";
    }
    /// One numbered piece, or the newest when no number is given. Null when the server does not have it.
    private static async Task<LiveSegment?> FetchSegmentAsync(HttpClient client,string url,long? number,string? output,CancellationToken token)
    {
        for(var attempt=0;;attempt++)
        {
            try
            {
                var target=new Uri(number is {} n?url+"&sq="+n.ToString(CultureInfo.InvariantCulture):url);
                for(var hop=0;hop<6;hop++)
                {
                    if(!IsMediaServer(target))throw new InvalidDataException("No public downloadable media found. Some sites require sign-in or do not expose downloadable media.");
                    using var response=await client.GetAsync(target,HttpCompletionOption.ResponseHeadersRead,token);
                    if((int)response.StatusCode is >=300 and <400&&response.Headers.Location is {} next){target=new(target,next);continue;}
                    if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.NoContent)return null;
                    response.EnsureSuccessStatusCode();
                    long Header(string name)=>response.Headers.TryGetValues(name,out var values)&&long.TryParse(values.FirstOrDefault(),NumberStyles.None,CultureInfo.InvariantCulture,out var value)?value:-1;
                    var found=new LiveSegment(Header("X-Sequence-Num"),Header("X-Head-Seqnum"));if(number is null)return found.Head>=0?found:null;if(found.Number!=number)return null;
                    if(output is not null){await using var file=File.Create(output);await response.Content.CopyToAsync(file,token);if(file.Length==0)return null;}
                    return found;
                }
                return null;
            }
            catch(Exception error)when(attempt<3&&!token.IsCancellationRequested&&error is (HttpRequestException or IOException or TaskCanceledException)){await Task.Delay(TimeSpan.FromMilliseconds(400*(attempt+1)),token);}
        }
    }
}
