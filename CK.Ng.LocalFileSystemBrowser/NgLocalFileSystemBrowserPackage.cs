using CK.Core;
using CK.IO.LocalFileSystem;
using CK.Ng.Cris.AspNet;
using CK.Ng.Zorro;
using CK.TS.Angular;
using CK.TypeScript;

namespace CK.Ng.LocalFileSystemBrowser;

/// <summary>
/// The browser of the folders of the machine of the backend: the <see cref="FolderBrowserComponent"/>
/// (<c>ck-folder-browser</c>) and the <c>FolderPicker</c> service that opens it in a modal. The commands
/// (CK.IO.LocalFileSystem) are handled by CK.LocalFileSystem, that the App must reference, for a local caller only.
/// </summary>
[TypeScriptPackage]
[Requires<CrisAspNetPackage, ZorroPackage>]
// The FolderPicker (a root service) opens its dialog with the NzModalService: NzModalModule provides it only on the
// component that imports it, so it is provided at the root.
[NgProviderImport( "NzModalService", From = "ng-zorro-antd/modal" )]
[NgProvider( "NzModalService" )]
[TypeScriptFile( "folder-mark.ts", "MarkedFolderInfo", "FolderMarkPredicate", "markedWhenMatched" )]
[TypeScriptFile( "folder-picker.ts", "FolderPicker", "FolderPickerOptions" )]
[RegisterTypeScriptType( typeof( IGetFoldersQCommand ) )]
[RegisterTypeScriptType( typeof( ICreateFolderCommand ) )]
public class NgLocalFileSystemBrowserPackage : TypeScriptPackage
{
}
