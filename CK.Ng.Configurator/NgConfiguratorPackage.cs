using CK.Core;
using CK.IO.Configurator;
using CK.Ng.Cris.AspNet;
using CK.Ng.LocalFileSystemBrowser;
using CK.Ng.Markdown;
using CK.Ng.Zorro;
using CK.TypeScript;

namespace CK.Ng.Configurator;

/// <summary>
/// The configurator's client side: the opened catalog of the application (<c>CatalogSource</c>, a root service) and its
/// picker (<see cref="CatalogSourcePickerComponent"/>), the catalog page (<see cref="CatalogPageComponent"/>, at
/// "ckomposable/catalog"), the editor page (<see cref="EditorPageComponent"/>, at "ckomposable/editor") and the commands
/// they send (CK.IO.Configurator, handled by CK.Configurator). The folder of a solution is chosen with the folder browser
/// of CK.Ng.LocalFileSystemBrowser (its commands are handled by CK.LocalFileSystem).
/// </summary>
[TypeScriptPackage]
[Requires<CrisAspNetPackage, ZorroPackage, MarkdownPackage>]
[Requires<NgLocalFileSystemBrowserPackage>]
[Requires<BreadcrumbComponent>]
[TypeScriptFile( "catalog-source.ts", "CatalogSource" )]
[TypeScriptFile( "config-schema.ts", "JsonSchema", "SchemaKey", "ModelPropertyKind", "ModelProperty", "ModelSchema", "schemaKeys", "crisFrontierModel", "FrontierValue" )]
[RegisterTypeScriptType( typeof( IGetWorldsQCommand ) )]
[RegisterTypeScriptType( typeof( IGetBranchesQCommand ) )]
[RegisterTypeScriptType( typeof( IGetProfilesQCommand ) )]
[RegisterTypeScriptType( typeof( IOpenCatalogCommand ) )]
[RegisterTypeScriptType( typeof( IGetActivitiesQCommand ) )]
[RegisterTypeScriptType( typeof( IGetConfigurableTypesQCommand ) )]
[RegisterTypeScriptType( typeof( IGetClosureQCommand ) )]
[RegisterTypeScriptType( typeof( IGetCommandsQCommand ) )]
[RegisterTypeScriptType( typeof( IGetPackageQCommand ) )]
[RegisterTypeScriptType( typeof( IGetPackagesQCommand ) )]
[RegisterTypeScriptType( typeof( IOpenSolutionCommand ) )]
[RegisterTypeScriptType( typeof( IGetEditorStateQCommand ) )]
[RegisterTypeScriptType( typeof( ICloseSolutionCommand ) )]
[RegisterTypeScriptType( typeof( ISetValueCommand ) )]
[RegisterTypeScriptType( typeof( ISetCommentCommand ) )]
[RegisterTypeScriptType( typeof( ISetValuesCommand ) )]
[RegisterTypeScriptType( typeof( IGetPlugImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IGetValueTextQCommand ) )]
[RegisterTypeScriptType( typeof( IGetAppCommandsQCommand ) )]
[RegisterTypeScriptType( typeof( IAddPropertyCommand ) )]
[RegisterTypeScriptType( typeof( IRemovePropertyCommand ) )]
[RegisterTypeScriptType( typeof( IRevertPropertyCommand ) )]
[RegisterTypeScriptType( typeof( IRenamePropertyCommand ) )]
[RegisterTypeScriptType( typeof( IGetSolutionProfilesQCommand ) )]
[RegisterTypeScriptType( typeof( ICreateDeploymentCommand ) )]
[RegisterTypeScriptType( typeof( ICheckSolutionCommand ) )]
[RegisterTypeScriptType( typeof( ILockPropertyCommand ) )]
[RegisterTypeScriptType( typeof( IUnlockPropertyCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveLockEntryCommand ) )]
[RegisterTypeScriptType( typeof( ISetDevSecretCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveDevSecretCommand ) )]
[RegisterTypeScriptType( typeof( IGetDevSecretQCommand ) )]
[RegisterTypeScriptType( typeof( IAddAppPackageCommand ) )]
[RegisterTypeScriptType( typeof( IAddAppPackagesCommand ) )]
[RegisterTypeScriptType( typeof( IAddRemoteCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveAppPackageCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveAppTypeCommand ) )]
[RegisterTypeScriptType( typeof( IAddAppTypeCommand ) )]
[RegisterTypeScriptType( typeof( ISyncBuilderEnginesCommand ) )]
[RegisterTypeScriptType( typeof( IGetAppTypeCandidatesQCommand ) )]
[RegisterTypeScriptType( typeof( IGetFrontierCandidatesQCommand ) )]
[RegisterTypeScriptType( typeof( IExcludeAppPackageCommand ) )]
[RegisterTypeScriptType( typeof( IGetExclusionImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IIncludeAgainCommand ) )]
[RegisterTypeScriptType( typeof( IGetAppPackageCandidatesQCommand ) )]
[RegisterTypeScriptType( typeof( IGetAppPackageImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IGetAppPackagesImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IGetLevelItemsQCommand ) )]
[RegisterTypeScriptType( typeof( ISetCatalogSourceCommand ) )]
[RegisterTypeScriptType( typeof( IGetProfileChangeImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IChangeProfileCommand ) )]
[RegisterTypeScriptType( typeof( IAlignPackageVersionsCommand ) )]
[RegisterTypeScriptType( typeof( IUndoCommand ) )]
[RegisterTypeScriptType( typeof( IRedoCommand ) )]
[RegisterTypeScriptType( typeof( ISaveCommand ) )]
[RegisterTypeScriptType( typeof( IReloadCommand ) )]
[RegisterTypeScriptType( typeof( ICreateSolutionCommand ) )]
[RegisterTypeScriptType( typeof( IGetCKliStacksQCommand ) )]
[RegisterTypeScriptType( typeof( IGetCKliWorldQCommand ) )]
[RegisterTypeScriptType( typeof( ICreateCKliSolutionCommand ) )]
[RegisterTypeScriptType( typeof( IAddAppContextCommand ) )]
[RegisterTypeScriptType( typeof( IAddAppCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveAppCommand ) )]
[RegisterTypeScriptType( typeof( IRemoveAppContextCommand ) )]
[RegisterTypeScriptType( typeof( IOpenSolutionItemCommand ) )]
[RegisterTypeScriptType( typeof( IGetRenameImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IRenameCommand ) )]
[RegisterTypeScriptType( typeof( IGetDomainRenameImpactQCommand ) )]
[RegisterTypeScriptType( typeof( IRenameDomainCommand ) )]
public class NgConfiguratorPackage : TypeScriptPackage
{
}
