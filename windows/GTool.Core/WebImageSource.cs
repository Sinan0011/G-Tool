using System.Net;
using System.Text.RegularExpressions;
namespace GTool.Core;

/// Pages mostly show a small or recompressed copy of a picture. This finds the addresses where the full picture may be.
/// Exact addresses are the site's own original, so the first that answers wins. The others are guesses and only
/// win when they turn out to be larger than the picture that was dragged.
public static class WebImageSource
{
    private const string Refused="The site did not give this picture. If only you can see it, drag the picture itself from your browser.";
    internal sealed record Candidates(IReadOnlyList<string> Exact,IReadOnlyList<string> Guesses);
    private const RegexOptions Any=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    private static readonly TimeSpan Limit=TimeSpan.FromSeconds(1);
    private static readonly string[] SizeKeys=["w","h","width","height","resize","fit","crop","size","quality","q","dpr","imw","imh","ima","impolicy","imcolor","letterbox","maxwidth","maxheight","max-w","max-h","scale","zoom","thumb","thumbnail","strip","auto"];
    /// Changing a signed address only makes the server refuse it.
    private static readonly string[] SignatureKeys=["s","sig","sign","signature","token","expires","hmac","hash","policy","oh","oe","x-amz-signature","x-goog-signature"];

    private static bool Under(string host,string domain)=>host==domain||host.EndsWith('.'+domain,StringComparison.Ordinal);
    private static bool IsSteam(Uri url)=>(Under(url.Host,"steamusercontent.com")||url.Host=="steamuserimages-a.akamaihd.net")&&url.AbsolutePath.StartsWith("/ugc/",StringComparison.Ordinal);
    private static bool IsGoogle(string host)=>Under(host,"googleusercontent.com")||Under(host,"ggpht.com")||Under(host,"bp.blogspot.com");
    /// Servers that send nothing but pictures, from addresses without a file extension.
    internal static bool IsImageServer(Uri url)=>IsSteam(url)||IsGoogle(url.Host)||url.Host=="pbs.twimg.com"||url.Host.StartsWith("encrypted-tbn",StringComparison.Ordinal)&&Under(url.Host,"gstatic.com");

    /// A Steam screenshot, artwork or Workshop page, in its short form.
    internal static string? SteamPage(Uri url)
    {
        if(url.Host is not ("steamcommunity.com" or "www.steamcommunity.com")||!Regex.IsMatch(url.AbsolutePath,"^/(?:sharedfiles|workshop)/filedetails/?$",Any,Limit))return null;
        var id=Regex.Match(url.Query,@"[?&]id=(\d{1,20})(?:&|$)",Any,Limit);return id.Success?"https://steamcommunity.com/sharedfiles/filedetails/?id="+id.Groups[1].Value:null;
    }
    internal static string? SteamPicture(string html)
    {
        foreach(Match link in Regex.Matches(html,"<(?:link|meta)\\b[^>]*(?:image_src|og:image)[^>]*>",Any,Limit))
        {
            var value=Regex.Match(link.Value,"(?:href|content)\\s*=\\s*\"(https://[^\"]+)\"",Any,Limit);
            if(value.Success&&Uri.TryCreate(WebUtility.HtmlDecode(value.Groups[1].Value),UriKind.Absolute,out var picture)&&IsSteam(picture))return picture.AbsoluteUri;
        }
        return null;
    }
    /// Image search results carry the address of the real picture in their link.
    internal static string? SearchResult(Uri url)
    {
        if(!Regex.IsMatch(url.Host,@"(?:^|\.)(?:google(?:\.[a-z]{2,3}){1,2}|bing\.com|duckduckgo\.com|yandex(?:\.[a-z]{2,3}){1,2})$",Any,Limit))return null;
        foreach(var (key,value,_) in Query(url))if(key is "imgurl" or "mediaurl" or "img_url"&&Address(value) is {} picture)return picture.AbsoluteUri;
        return null;
    }

    internal static Candidates For(Uri picture,IReadOnlyList<string>? larger=null)
    {
        var exact=new List<string>();var guesses=new List<string>(larger??[]);FromAddress(picture,exact,guesses);
        foreach(var other in larger??[])if(Address(other) is {} url)FromAddress(url,exact,guesses);
        var seen=new HashSet<string>(StringComparer.Ordinal){picture.AbsoluteUri};
        string[] Clean(IEnumerable<string> list,int most)=>list.Select(Address).OfType<Uri>().Select(u=>u.AbsoluteUri).Where(seen.Add).Take(most).ToArray();
        return new(Clean(exact,3),Clean(guesses,5));
    }
    private static void FromAddress(Uri url,List<string> exact,List<string> guesses)
    {
        var host=url.Host;var path=url.AbsolutePath;var origin=url.GetLeftPart(UriPartial.Authority);var bare=origin+path;
        void Path(List<string> list,string pattern,string replacement){var changed=Regex.Replace(path,pattern,replacement,Any,Limit);if(changed!=path)list.Add(origin+changed);}
        // Without a size in the query this already is the original; the 5000 px copy is only a larger re-encode.
        if(IsSteam(url)){if(url.Query.Length==0)return;exact.Add(bare);guesses.Add(bare+"?imw=5000&imh=5000&ima=fit&impolicy=Letterbox&letterbox=false");return;}
        if(host=="pbs.twimg.com")
        {
            if(path.StartsWith("/profile_images/",StringComparison.Ordinal)){Path(exact,@"_(?:normal|bigger|mini|reasonably_small|x96|\d+x\d+)(?=\.\w+$|$)","");return;}
            var format=Query(url).FirstOrDefault(p=>p.Key=="format").Value;var name=Regex.Replace(path,@":\w+$","",Any,Limit);
            foreach(var size in new[]{"orig","4096x4096"})exact.Add(origin+name+"?"+(format is null?"":"format="+Uri.EscapeDataString(format)+"&")+"name="+size);return;
        }
        if(host=="upload.wikimedia.org"){if(Regex.IsMatch(path,@"/thumb/.+\.(?:jpe?g|png|gif|webp|tiff?)/[^/]+$",Any,Limit))Path(exact,"/thumb/(.+)/[^/]+$","/$1");return;}
        if(host=="i.pinimg.com"){Path(exact,@"^/\d+x\d*(?:_[A-Z0-9]+)?/","/originals/");return;}
        if(host=="preview.redd.it"){Path(exact,@"^/(?:.*-v0-)?([a-z0-9]+\.\w+)$","/$1");if(exact.Count==0)exact.Add(bare);exact[^1]=exact[^1].Replace("//preview.redd.it/","//i.redd.it/",StringComparison.Ordinal);return;}
        if(Under(host,"artstation.com")){const string sizes=@"/(?:\d{14}/)?(?:micro_square|smaller_square|small_square|small|medium|large)/";foreach(var size in new[]{"4k","large"})Path(guesses,sizes,"/"+size+"/");return;}
        if(IsGoogle(host)){Path(exact,@"=[a-z]+\d*[^/=]*$","=s0");Path(exact,@"/[swh]\d{2,4}(?:-[^/]+)?/(?=[^/]+$)","/s0/");return;}
        if(host=="i.imgur.com"){Path(guesses,@"^/(\w{7})[sbtmlh](?=\.\w+$)","/$1");return;}
        // Addresses that wrap the original: Cloudflare and Next.js image services.
        var wrapped=Regex.Match(path,"^/cdn-cgi/image/[^/]+/(.+)$",Any,Limit);if(wrapped.Success)exact.Add(wrapped.Groups[1].Value.StartsWith("http",StringComparison.OrdinalIgnoreCase)?Uri.UnescapeDataString(wrapped.Groups[1].Value)+url.Query:origin+"/"+wrapped.Groups[1].Value+url.Query);
        if(path.EndsWith("/_next/image",StringComparison.Ordinal)&&Query(url).FirstOrDefault(p=>p.Key=="url").Value is {} source&&Uri.TryCreate(url,source,out var inner))exact.Add(inner.AbsoluteUri);
        // WordPress names its smaller copies picture-300x200.jpg and picture-scaled.jpg.
        Path(guesses,@"(?:-\d{2,4}x\d{2,4}|-scaled)(?=\.(?:jpe?g|png|webp|gif|avif)$)","");
        if(Under(host,"cdn.shopify.com")||path.Contains("/cdn/shop/",StringComparison.Ordinal))Path(guesses,@"_(?:\d+x\d*|x\d+|pico|icon|thumb|small|compact|medium|large|grande)(?:_crop_\w+)?(?:@\dx)?(?=\.\w+$)","");
        var query=Query(url);if(query.Any(p=>SignatureKeys.Contains(p.Key)))return;
        var kept=query.Where(p=>!SizeKeys.Contains(p.Key)).ToArray();if(kept.Length<query.Count)guesses.Add(bare+(kept.Length==0?"":"?"+string.Join('&',kept.Select(p=>p.Raw))));
    }

    /// The same picture's other addresses in the dragged piece of the page: its size list, its lazy-load
    /// attributes, and the full picture that a thumbnail links to.
    internal static IReadOnlyList<string> FromHtml(string html,Uri picture)
    {
        var sizes=new List<(string Url,double Size)>();var others=new List<string>();
        foreach(Match list in Regex.Matches(html,"\\b(?:data-)?srcset\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')",Any,Limit))
            foreach(Match entry in Regex.Matches(WebUtility.HtmlDecode(list.Groups[1].Success?list.Groups[1].Value:list.Groups[2].Value),@"([^\s,]\S*)\s+(\d+(?:\.\d+)?)(w|x)\s*(?:,|$)",Any,Limit))
                if(double.TryParse(entry.Groups[2].Value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var size))sizes.Add((entry.Groups[1].Value,size));
        foreach(Match match in Regex.Matches(html,"\\bdata-(?:src|lazy-src|full|full-src|full-url|original|orig-file|large-file|large_image|large-image|zoom-image|zoom-src|zoom|hires|hi-res|highres)\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')",Any,Limit))
            others.Add(WebUtility.HtmlDecode(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value));
        foreach(Match match in Regex.Matches(html,"<a\\b[^>]*?\\bhref\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')",Any,Limit))
        {
            var target=WebUtility.HtmlDecode(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value);if(!Uri.TryCreate(picture,target,out var url))continue;
            if(SearchResult(url) is {} found)others.Insert(0,found);else if(WebMediaPayload.IsImageAddress(url))others.Insert(0,url.AbsoluteUri);
        }
        return others.Concat(sizes.OrderByDescending(s=>s.Size).Take(2).Select(s=>s.Url)).Select(u=>Uri.TryCreate(picture,u,out var url)?Address(url.AbsoluteUri):null).OfType<Uri>().Select(u=>u.AbsoluteUri).Where(u=>u!=picture.AbsoluteUri).Distinct().Take(4).ToArray();
    }

    /// Fetches the dragged picture and its candidates together and keeps one file.
    internal static async Task<string> DownloadBestAsync(Uri picture,IReadOnlyList<string>? larger,string directory,IProgress<OperationProgress>? progress,CancellationToken token,ShownImage? browser=null)
    {
        var found=For(picture,larger);
        using var extra=CancellationTokenSource.CreateLinkedTokenSource(token);extra.CancelAfter(TimeSpan.FromSeconds(90));var work=Path.Combine(directory,"sizes");
        async Task<Copy?> Try(string url,int index)
        {
            try{var folder=Path.Combine(work,index.ToString());Directory.CreateDirectory(folder);var file=await WebPhotos.DownloadImageAsync(url,folder,null,extra.Token);var pixels=PhotoCodec.Pixels(file);return pixels>0?new(file,pixels,new FileInfo(file).Length):null;}
            catch(Exception error)when(!token.IsCancellationRequested&&error is HttpRequestException or IOException or InvalidDataException or ArgumentException or OperationCanceledException or UnauthorizedAccessException){return null;}
        }
        var exact=found.Exact.Select((url,n)=>Try(url,n)).ToArray();var guesses=found.Guesses.Select((url,n)=>Try(url,n+10)).ToArray();
        Copy? shown=null;Exception? failure=null;
        try{Directory.CreateDirectory(work);var file=await WebPhotos.DownloadImageAsync(picture.AbsoluteUri,work,progress,token);shown=new(file,PhotoCodec.Pixels(file),new FileInfo(file).Length);}
        catch(Exception error)when(!token.IsCancellationRequested){failure=error is HttpRequestException {StatusCode:not null} or InvalidDataException?new IOException(Refused,error):error;}
        // The browser hands over the picture it is showing. A site that asks for a login gives G-Tool nothing, or a placeholder.
        if(browser?.Extension is {} type)
        {
            var file=Path.Combine(work,"Browser."+type);await File.WriteAllBytesAsync(file,browser.Bytes,token);var copy=new Copy(file,PhotoCodec.Pixels(file),browser.Bytes.Length);
            if(copy.Pixels>0&&(shown is null||copy.Pixels>shown.Pixels))shown=copy;
        }
        var originals=await Task.WhenAll(exact);var rest=await Task.WhenAll(guesses);token.ThrowIfCancellationRequested();
        var best=Choose(shown,originals.OfType<Copy>(),rest.OfType<Copy>());if(best is null)throw failure!;
        var output=SafePaths.Unique(directory,"Image"+Path.GetExtension(best.File));File.Move(best.File,output);Directory.Delete(work,true);return output;
    }
    internal sealed record Copy(string File,long Pixels,long Bytes);
    internal static Copy? Choose(Copy? shown,IEnumerable<Copy> originals,IEnumerable<Copy> guesses)
    {
        // A still copy never replaces a moving GIF, and an SVG has no size to beat.
        var kind=shown is null?"":Path.GetExtension(shown.File);if(kind==".svg")return shown;
        bool Fits(Copy c)=>kind!=".gif"||Path.GetExtension(c.File)==".gif";
        // A far smaller "original" is a placeholder such as "image not available".
        return originals.FirstOrDefault(c=>Fits(c)&&(shown is null||c.Pixels>=shown.Pixels/4))??guesses.Where(Fits).Concat(shown is null?[]:[shown]).OrderByDescending(c=>c.Pixels).ThenByDescending(c=>c.Bytes).FirstOrDefault();
    }
    internal static async Task<Uri> SteamPictureAsync(Uri page,CancellationToken token)
    {
        using var handler=PublicNetwork.Handler();using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=5_000_000};client.DefaultRequestHeaders.UserAgent.ParseAdd("G-Tool");
        var html=await client.GetStringAsync(page,token);return new(SteamPicture(html)??throw new InvalidDataException("No picture was found on this Steam page. Open the picture itself, then drag it."));
    }

    private static Uri? Address(string text)=>Uri.TryCreate(text,UriKind.Absolute,out var url)&&url.Scheme is "http" or "https"&&string.IsNullOrEmpty(url.UserInfo)&&PublicNetwork.IsPublicHost(url)?url:null;
    private static List<(string Key,string Value,string Raw)> Query(Uri url)=>url.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(pair=>{var parts=pair.Split('=',2);return (Uri.UnescapeDataString(parts[0]).ToLowerInvariant(),parts.Length==2?Uri.UnescapeDataString(parts[1]):"",pair);}).ToList();
}

/// The bytes of a dragged picture, exactly as the browser loaded them.
public sealed record ShownImage(byte[] Bytes)
{
    /// From the first bytes, not from a name the page chose. Null for anything that is not a picture.
    internal string? Extension
    {
        get
        {
            var b=Bytes.AsSpan();if(b.Length<16)return null;
            if(b[0]==0xFF&&b[1]==0xD8&&b[2]==0xFF)return "jpg";
            if(b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A]))return "png";
            if(b[..4].SequenceEqual("GIF8"u8))return "gif";
            if(b[..4].SequenceEqual("RIFF"u8)&&b[8..12].SequenceEqual("WEBP"u8))return "webp";
            if(b[4..8].SequenceEqual("ftyp"u8))return b[8..12].SequenceEqual("avif"u8)||b[8..12].SequenceEqual("avis"u8)?"avif":b[8..11].SequenceEqual("hei"u8)||b[8..12].SequenceEqual("mif1"u8)?"heic":null;
            return b[0]=='B'&&b[1]=='M'?"bmp":null;
        }
    }
}
