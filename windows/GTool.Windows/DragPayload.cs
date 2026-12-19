using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using ComTypes=System.Runtime.InteropServices.ComTypes;
using GTool.Core;
namespace GTool.Windows;
internal static class DragPayload
{
    internal static string? Text(IDataObject data,string format,int limit=32768)
    {
        if(!data.GetDataPresent(format))return null;var value=data.GetData(format);if(value is string text)return text.Length<=limit?text:null;
        if(value is Stream stream&&stream.CanSeek){var original=stream.Position;try{if(stream.Length>limit*2L)return null;stream.Position=0;var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return (format.EndsWith('W')?Encoding.Unicode:Encoding.UTF8).GetString(bytes).TrimEnd('\0');}finally{stream.Position=original;}}return null;
    }
    private static WebMediaPayload? Link(IDataObject data,string? hint)=>WebMediaPayload.Parse(Text(data,DataFormats.UnicodeText)??Text(data,"UniformResourceLocatorW")??Text(data,"UniformResourceLocator")??Text(data,DataFormats.Text),Text(data,DataFormats.Html,2_000_000),hint);
    internal static WebMediaPayload? Parse(IDataObject data,string? hint=null)
    {
        var link=Link(data,hint);if(link is not null&&link.Kind!="media"||!data.GetDataPresent("FileContents"))return link;
        // A picture without an address of its own, such as one a page decrypted or drew, still comes with its bytes.
        var html=Text(data,DataFormats.Html,2_000_000);if(html is null||!html.Contains("<img",StringComparison.OrdinalIgnoreCase)||html.Contains("<video",StringComparison.OrdinalIgnoreCase))return link;
        var page=link?.Url??System.Text.RegularExpressions.Regex.Match(html,@"^SourceURL:(https?://\S+)",System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value;
        return page.Length==0?null:new(page,"image");
    }
    /// The picture itself, as the browser loaded it with the user's own sign-in. WPF asks for item -1, browsers offer item 0,
    /// so the request goes to the drag object directly. It only answers during the drop.
    internal static ShownImage? Shown(IDataObject data)
    {
        if(data is not ComTypes.IDataObject source||!data.GetDataPresent("FileContents"))return null;
        var format=new ComTypes.FORMATETC{cfFormat=unchecked((short)DataFormats.GetDataFormat("FileContents").Id),dwAspect=ComTypes.DVASPECT.DVASPECT_CONTENT,lindex=0,tymed=ComTypes.TYMED.TYMED_HGLOBAL|ComTypes.TYMED.TYMED_ISTREAM};
        ComTypes.STGMEDIUM medium;try{source.GetData(ref format,out medium);}catch(Exception error)when(error is COMException or ExternalException or NotImplementedException or InvalidOperationException){return null;}
        try
        {
            const int most=200_000_000;
            if(medium.tymed==ComTypes.TYMED.TYMED_HGLOBAL)
            {
                var size=(long)GlobalSize(medium.unionmember);var pointer=size is >0 and <=most?GlobalLock(medium.unionmember):IntPtr.Zero;if(pointer==IntPtr.Zero)return null;
                try{var bytes=new byte[size];Marshal.Copy(pointer,bytes,0,bytes.Length);return new(bytes);}finally{GlobalUnlock(medium.unionmember);}
            }
            if(medium.tymed!=ComTypes.TYMED.TYMED_ISTREAM||Marshal.GetObjectForIUnknown(medium.unionmember) is not ComTypes.IStream stream)return null;
            using var output=new MemoryStream();var buffer=new byte[81920];var count=Marshal.AllocCoTaskMem(sizeof(int));
            try{while(true){stream.Read(buffer,buffer.Length,count);var read=Marshal.ReadInt32(count);if(read==0)return new(output.ToArray());output.Write(buffer,0,read);if(output.Length>most)return null;}}finally{Marshal.FreeCoTaskMem(count);}
        }
        catch(Exception error)when(error is COMException or ExternalException){return null;}
        finally{ReleaseStgMedium(ref medium);}
    }
    [DllImport("kernel32.dll")]private static extern nuint GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")]private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("ole32.dll")]private static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM medium);
}
