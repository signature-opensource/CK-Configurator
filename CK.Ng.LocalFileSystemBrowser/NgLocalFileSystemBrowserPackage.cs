using CK.Core;
using CK.IO.LocalFileSystem;
using CK.Ng.Cris.AspNet;
using CK.Ng.Zorro;
using CK.TypeScript;
using CK.TS.Angular;

namespace CK.Ng.LocalFileSystemBrowser;

/// <summary>
/// The browser of the folders of the machine of the backend: the <see cref="FolderBrowserComponent"/>
/// (<c>ck-folder-browser</c>) and the <c>pickFolderAsync</c> function that opens it in a modal. The commands
/// (CK.IO.LocalFileSystem) are handled by CK.LocalFileSystem, that the App must reference, for a local caller only.
/// </summary>
[NgPackage]
[Requires<CrisAspNetPackage, ZorroPackage>]
[TypeScriptFile( "folder-mark.ts", "MarkedFolderInfo", "FolderMarkPredicate", "markedWhenMatched" )]
[TypeScriptFile( "folder-picker.ts", "pickFolderAsync", "FolderPickerOptions" )]
[RegisterTypeScriptType<IGetFoldersQCommand>]
[RegisterTypeScriptType<ICreateFolderCommand>]
public class NgLocalFileSystemBrowserPackage : TypeScriptPackage
{
}
