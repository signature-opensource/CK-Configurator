using CK.Core;
using CK.IO.LocalFileSystem;
using CK.Ng.Cris.AspNet;
using CK.Ng.Zorro;
using CK.TypeScript;

namespace CK.Ng.LocalFileSystemBrowser;

/// <summary>
/// The browser of the folders of the machine of the backend: the <see cref="FolderBrowserComponent"/>
/// (<c>ck-folder-browser</c>) and the <c>pickFolderAsync</c> function that opens it in a modal. The commands
/// (CK.IO.LocalFileSystem) are handled by CK.LocalFileSystem, that the App must reference, for a local caller only.
/// </summary>
[TypeScriptPackage]
[Requires<CrisAspNetPackage, ZorroPackage>]
[TypeScriptFile( "folder-mark.ts", "MarkedFolderInfo", "FolderMarkPredicate", "markedWhenMatched" )]
[TypeScriptFile( "folder-picker.ts", "pickFolderAsync", "FolderPickerOptions" )]
[RegisterTypeScriptType( typeof( IGetFoldersQCommand ) )]
[RegisterTypeScriptType( typeof( ICreateFolderCommand ) )]
public class NgLocalFileSystemBrowserPackage : TypeScriptPackage
{
}
