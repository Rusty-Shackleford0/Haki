namespace Haki.Contracts;

/// <summary>
/// The fixed list of messages the Haki bridge answers (H-02 R6). Owned by the Haki bridge (P14).
/// A message of any other kind is dropped and logged. OpenTile to DismissPush are Drop 2;
/// OpenToolPage to RemoveTool are Drop 3; CheckForNew to DropFiles are 1.1 (D6-03 P14).
/// From 1.2 (D8-03 P14): DropPackage takes the zip's path only from the file object WebView2 hands over, never from
/// page text; ChoosePackage shows the file picker (P40); ApplyPackage and CancelPackage act only on the card shown, by
/// its PackageId; ReadDinkTv asks for the DINKTv state, and Haki makes Haki Desktop\Dink TV once if it is missing.
/// </summary>
public enum HakiMessageKind
{
    Search,
    LaunchTool,
    SaveSettings,
    ClearBrowseData,
    ClearPermissions,
    RemovePermission,
    CheckTools,
    OpenTile,
    RefreshFeeds,
    ClearThumbnails,
    ClearHistory,
    ShowCategory,
    DismissPush,
    OpenToolPage,
    CheckToolImport,
    ApplyToolImport,
    CancelToolImport,
    RemoveTool,
    CheckForNew,
    ImportAll,
    UpdateTool,
    SetToolEnabled,
    RemoveFromNote,
    KeepFromNote,
    SetDropFolders,
    DropFiles,
    DropPackage,
    ChoosePackage,
    ApplyPackage,
    CancelPackage,
    ReadDinkTv,
}
