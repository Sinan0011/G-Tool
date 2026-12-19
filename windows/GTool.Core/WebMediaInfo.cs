using System.Text.Json;
namespace GTool.Core;
public sealed record WebMediaInfo(string Title,string Site,double? Duration,int[] Heights,bool AudioOnly){public IReadOnlyList<WebQuality> Qualities{get;init;}=[];}
/// One choice in the quality list. Bytes is yt-dlp's estimate for picture and sound together.
public sealed record WebQuality(int Height,string Name,long? Bytes);
public sealed partial class WebDownload
{
    public async Task<WebMediaInfo> InspectAsync(string input,CancellationToken token=default)
    {
        var uri=Validate(WebMediaPayload.Parse(input)?.Url??input);await PublicNetwork.EnsurePublicAsync(uri,token);var result=await YtDlpAsync(["--ignore-config","--no-playlist","--no-cache-dir","--skip-download","--dump-single-json","--no-progress","--js-runtimes","deno:"+tools.Executable("deno"),"--",uri.AbsoluteUri],token);return ParseInfo(result.Output,uri.Host);
    }
    public static WebMediaInfo ParseInfo(string json,string site)
    {
        using var doc=JsonDocument.Parse(json);var item=doc.RootElement;
        if(item.TryGetProperty("is_live",out var live)&&live.ValueKind==JsonValueKind.True)throw new InvalidDataException("This stream is still live. For YouTube, rewind it and choose Clip from Live in the wheel.");
        if(item.TryGetProperty("live_status",out var state)&&state.ValueKind==JsonValueKind.String&&state.GetString() is "is_live" or "is_upcoming")throw new InvalidDataException("Choose a finished video instead of a live or upcoming stream.");
        if(item.TryGetProperty("has_drm",out var drm)&&drm.ValueKind==JsonValueKind.True)throw new InvalidDataException("Protected media cannot be downloaded.");
        var formats=item.TryGetProperty("formats",out var source)&&source.ValueKind==JsonValueKind.Array?source.EnumerateArray().Where(f=>f.ValueKind==JsonValueKind.Object&&(!f.TryGetProperty("has_drm",out var d)||d.ValueKind!=JsonValueKind.True)).ToArray():[];
        if(source.ValueKind==JsonValueKind.Array&&source.GetArrayLength()>0&&formats.Length==0)throw new InvalidDataException("No unprotected downloadable format is available.");
        var heights=formats.Select(f=>f.TryGetProperty("height",out var h)&&h.ValueKind==JsonValueKind.Number&&h.TryGetInt32(out var n)?n:0).Where(n=>n is >0 and <=16384).Distinct().Order().ToArray();
        var audio=item.TryGetProperty("vcodec",out var codec)&&codec.ValueKind==JsonValueKind.String&&codec.GetString()=="none"||formats.Length>0&&formats.All(f=>f.TryGetProperty("vcodec",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()=="none");
        var duration=item.TryGetProperty("duration",out var seconds)&&seconds.ValueKind==JsonValueKind.Number&&seconds.TryGetDouble(out var value)&&double.IsFinite(value)&&value>0?(double?)value:null;var title=item.TryGetProperty("title",out var name)&&name.ValueKind==JsonValueKind.String?name.GetString()??"Web media":"Web media";return new(title[..Math.Min(300,title.Length)],site,duration,heights,audio){Qualities=ReadQualities(formats,duration)};
    }
    private static IReadOnlyList<WebQuality> ReadQualities(JsonElement[] formats,double? duration)
    {
        static double Number(JsonElement f,string name)=>f.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetDouble(out var n)&&double.IsFinite(n)&&n>0?n:0;
        static bool Is(JsonElement f,string name,string value)=>f.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String&&v.GetString()==value;
        static bool Named(JsonElement f,string name)=>f.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String&&v.GetString()!="none";
        double Size(JsonElement f){var n=Number(f,"filesize");if(n==0)n=Number(f,"filesize_approx");return n==0?Number(f,"tbr")*(duration??0)*125:n;}
        // yt-dlp lists formats from worst to best, so the last one that fits is the one it downloads.
        var sound=formats.Where(f=>Is(f,"vcodec","none")&&Named(f,"acodec")).Select(Size).LastOrDefault();
        return formats.Where(f=>!Is(f,"vcodec","none")&&Number(f,"height") is >0 and <=16384).GroupBy(f=>(int)Number(f,"height")).OrderByDescending(g=>g.Key).Select(group=>
        {
            var width=group.Max(f=>Number(f,"width"));double height=group.Key;
            // "1080p" is the short side of a 16:9 picture: the same for an upright video and for a wide film.
            var name=width==0?height:Math.Max(Math.Min(width,height),Math.Max(width,height)*9/16);var fps=group.Max(f=>Number(f,"fps"));
            var sized=group.Select(f=>(Format:f,Bytes:Size(f))).LastOrDefault(f=>f.Bytes>0);var total=sized.Bytes==0?0:sized.Bytes+(Is(sized.Format,"acodec","none")?sound:0);
            return new WebQuality(group.Key,Math.Round(name)+"p"+(fps>=48?"  ·  "+Math.Round(fps)+" fps":""),total>0?(long)total:null);
        }).ToArray();
    }
}
