using System.Text.RegularExpressions;
namespace GTool.Core;

public sealed partial class WebDownload
{
    private const string SignedInOnly="This post is only shown to people who are signed in. To save it, see “Private posts” under Download from the web in Help.";
    /// Runs yt-dlp and turns its log into one sentence the user can act on.
    private async Task<ProcessResult> YtDlpAsync(IEnumerable<string> arguments,CancellationToken token,Action<string>? line=null)
    {
        try{return await ProcessRunner.RunAsync(tools.Executable("yt-dlp"),arguments,token,line);}
        catch(IOException error)when(error is not FileNotFoundException){throw new IOException(Explain(error.Message),error);}
    }
    internal static string Explain(string log)
    {
        var text=log.Split('\n').Select(l=>l.Trim()).LastOrDefault(l=>l.StartsWith("ERROR:",StringComparison.Ordinal));
        // Without an error line there is nothing but warnings, or a message that is already plain.
        if(text is null)return log.Contains("WARNING:",StringComparison.Ordinal)?"The download did not finish. Try again.":log;
        text=Regex.Replace(text,@"^ERROR:\s*","",RegexOptions.None,TimeSpan.FromSeconds(1));
        bool Has(params string[] parts)=>parts.Any(p=>text.Contains(p,StringComparison.OrdinalIgnoreCase));
        if(Has("DRM"))return "Protected media cannot be downloaded.";
        if(Has("getaddrinfo","timed out","Connection refused","Connection reset","Network is unreachable","No connection could be made","Temporary failure in name resolution"))return "The site could not be reached. Check your internet connection and try again.";
        if(Has("not available in your country","geo restrict","geo-restrict","from your location","blocked it in your country"))return "This video is not available in your country.";
        // Instagram names a missing login and the rate limit in one sentence; the login is the usual reason.
        if(Has("login required"))return SignedInOnly;
        if(Has("confirm you’re not a bot","confirm you're not a bot","HTTP Error 429","Too Many Requests","rate-limit","rate limit"))return "The site is refusing downloads for now. Wait a while, then try again.";
        if(Has("No video could be found","Video #","No video formats found","no video in this post"))return "No downloadable video was found here. The post may have no video, or it may be deleted, restricted or visible only when signed in.";
        if(Has("log in","login","logged in","sign in","cookies","private","NSFW","age-restricted","confirm your age","members-only","registered users","requires authentication"))return SignedInOnly;
        if(Has("Unsupported URL"))return "No downloadable media was found on this page. Open the video's own page and use its link.";
        if(Has("HTTP Error 404","HTTP Error 410","unavailable","has been removed","not available","does not exist","deleted"))return "This video is not available. It may have been deleted or made private.";
        if(Has("HTTP Error 403","Forbidden"))return "The site refused the download. Check that the media tools are up to date, then try again.";
        // Keep the reason, without the site tag, the video number and the request to file a report.
        text=Regex.Replace(text,@"^\[[^\]]+\]\s*(?:[\w-]+:\s*)?","",RegexOptions.None,TimeSpan.FromSeconds(1));var end=text.IndexOf("; please report",StringComparison.OrdinalIgnoreCase);return (end>0?text[..end]:text).Trim();
    }
}
