namespace Ogive.Setup;

/// <summary>The names Explorer finds Ogive's thumbnail and preview handlers by. Compiled into both the handlers
/// (Ogive.ShellEx) and Setup, which registers them, so the two cannot differ.</summary>
public static class ShellExIds
{
    public const string Thumbnail = "f518a2cb-0e4b-4997-8080-c7db732be0fa";
    public const string Preview = "0cfbe6a3-77f5-4b43-8588-616344bb2c84";

    /// <summary>Windows' own keys: the thumbnail handler (IThumbnailProvider) and the preview handler (IPreviewHandler)
    /// under a file type's ShellEx key, and the 64-bit preview host (prevhost.exe) a preview handler runs in.</summary>
    public const string ThumbnailHandlerKey = "{e357fccd-a995-4576-b01f-234630154e96}";
    public const string PreviewHandlerKey = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    public const string PreviewHostAppId = "{6d2b5079-2f0b-48dd-ab7f-97cec514d30b}";

    /// <summary>The COM host the .NET SDK builds beside the handlers' assembly.</summary>
    public const string ComHost = "Ogive.ShellEx.comhost.dll";

    /// <summary>The folder of the install that holds the handlers.</summary>
    public const string Folder = "Explorer";
}
