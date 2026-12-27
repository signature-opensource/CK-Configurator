using CK.Core;
using CK.IO.Configurator;
using CK.Ng.Cris.AspNet;
using CK.Ng.LocalFileSystemBrowser;
using CK.Ng.Markdown;
using CK.Ng.Zorro;
using CK.TypeScript;
using CK.TS.Angular;

namespace CK.Ng.Configurator;

/// <summary>
/// The configurator's client side: the opened catalog of the application (<c>CatalogSource</c>, a root service) and its
/// picker (<see cref="CatalogSourcePickerComponent"/>), the catalog page (<see cref="CatalogPageComponent"/>, at
/// "ckomposable/catalog"), the editor page (<see cref="EditorPageComponent"/>, at "ckomposable/editor") and the commands
/// they send (CK.IO.Configurator, handled by CK.Configurator). The folder of a solution is chosen with the folder browser
/// of CK.Ng.LocalFileSystemBrowser (its commands are handled by CK.LocalFileSystem).
/// </summary>
[NgPackage]
[Requires<CrisAspNetPackage, ZorroPackage, MarkdownPackage>]
[Requires<NgLocalFileSystemBrowserPackage>]
[Requires<BreadcrumbComponent>]
[TypeScriptFile( "catalog-source.ts", "CatalogSource" )]
[TypeScriptFile( "config-schema.ts", "JsonSchema", "SchemaKey", "ModelPropertyKind", "ModelProperty", "ModelSchema", "schemaKeys", "crisFrontierModel", "FrontierValue", "FrontierBuild", "ClientTypeOffer" )]
[TypeScriptFile( "new-client.ts", "NewClientKind", "NewClient", "newClient" )]
[TypeScriptFile( "time-span.ts", "timeSpanUnits", "parseTimeSpan", "checkedTicks", "timeSpanParts", "formatTimeSpan", "describeTimeSpan" )]
[RegisterTypeScriptType<IGetWorldsQCommand>]
[RegisterTypeScriptType<IGetBranchesQCommand>]
[RegisterTypeScriptType<IGetProfilesQCommand>]
[RegisterTypeScriptType<IOpenCatalogCommand>]
[RegisterTypeScriptType<IGetActivitiesQCommand>]
[RegisterTypeScriptType<IGetConfigurableTypesQCommand>]
[RegisterTypeScriptType<IGetClosureQCommand>]
[RegisterTypeScriptType<IGetCommandsQCommand>]
[RegisterTypeScriptType<IGetPackageQCommand>]
[RegisterTypeScriptType<IGetPackagesQCommand>]
[RegisterTypeScriptType<IOpenSolutionCommand>]
[RegisterTypeScriptType<IGetEditorStateQCommand>]
[RegisterTypeScriptType<ICloseSolutionCommand>]
[RegisterTypeScriptType<ISetValueCommand>]
[RegisterTypeScriptType<ISetCommentCommand>]
[RegisterTypeScriptType<ISetValuesCommand>]
[RegisterTypeScriptType<IGetPlugImpactQCommand>]
[RegisterTypeScriptType<IGetValueTextQCommand>]
[RegisterTypeScriptType<IGetAppCommandsQCommand>]
[RegisterTypeScriptType<IAddPropertyCommand>]
[RegisterTypeScriptType<IRemovePropertyCommand>]
[RegisterTypeScriptType<IRevertPropertyCommand>]
[RegisterTypeScriptType<IRenamePropertyCommand>]
[RegisterTypeScriptType<IGetSolutionProfilesQCommand>]
[RegisterTypeScriptType<ICreateDeploymentCommand>]
[RegisterTypeScriptType<ICheckSolutionCommand>]
[RegisterTypeScriptType<ILockPropertyCommand>]
[RegisterTypeScriptType<IUnlockPropertyCommand>]
[RegisterTypeScriptType<IRemoveLockEntryCommand>]
[RegisterTypeScriptType<ISetDevSecretCommand>]
[RegisterTypeScriptType<IRemoveDevSecretCommand>]
[RegisterTypeScriptType<IGetDevSecretQCommand>]
[RegisterTypeScriptType<IAddAppPackageCommand>]
[RegisterTypeScriptType<IAddAppPackagesCommand>]
[RegisterTypeScriptType<IAddClientCommand>]
[RegisterTypeScriptType<IAddRemoteCommand>]
[RegisterTypeScriptType<IAddReverseRemoteCommand>]
[RegisterTypeScriptType<IRemoveAppPackageCommand>]
[RegisterTypeScriptType<IRemoveAppTypeCommand>]
[RegisterTypeScriptType<IRemoveEntryCommand>]
[RegisterTypeScriptType<IAddAppTypeCommand>]
[RegisterTypeScriptType<ISyncBuilderEnginesCommand>]
[RegisterTypeScriptType<IGetAppTypeCandidatesQCommand>]
[RegisterTypeScriptType<IGetFrontierCandidatesQCommand>]
[RegisterTypeScriptType<IGetFrontierTypesQCommand>]
[RegisterTypeScriptType<IGetClientTypeCandidatesQCommand>]
[RegisterTypeScriptType<IExcludeAppPackageCommand>]
[RegisterTypeScriptType<IGetExclusionImpactQCommand>]
[RegisterTypeScriptType<IIncludeAgainCommand>]
[RegisterTypeScriptType<IGetAppPackageCandidatesQCommand>]
[RegisterTypeScriptType<IGetAppPackageImpactQCommand>]
[RegisterTypeScriptType<IGetAppPackagesImpactQCommand>]
[RegisterTypeScriptType<IGetLevelItemsQCommand>]
[RegisterTypeScriptType<ISetCatalogSourceCommand>]
[RegisterTypeScriptType<IGetProfileChangeImpactQCommand>]
[RegisterTypeScriptType<IChangeProfileCommand>]
[RegisterTypeScriptType<IAlignPackageVersionsCommand>]
[RegisterTypeScriptType<IUndoCommand>]
[RegisterTypeScriptType<IRedoCommand>]
[RegisterTypeScriptType<ISaveCommand>]
[RegisterTypeScriptType<IReloadCommand>]
[RegisterTypeScriptType<ICreateSolutionCommand>]
[RegisterTypeScriptType<IGetCKliStacksQCommand>]
[RegisterTypeScriptType<IGetCKliWorldQCommand>]
[RegisterTypeScriptType<ICreateCKliSolutionCommand>]
[RegisterTypeScriptType<IAddAppContextCommand>]
[RegisterTypeScriptType<IAddAppCommand>]
[RegisterTypeScriptType<IRemoveAppCommand>]
[RegisterTypeScriptType<IRemoveAppContextCommand>]
[RegisterTypeScriptType<IOpenSolutionItemCommand>]
[RegisterTypeScriptType<IGetRenameImpactQCommand>]
[RegisterTypeScriptType<IRenameCommand>]
[RegisterTypeScriptType<IGetDomainRenameImpactQCommand>]
[RegisterTypeScriptType<IRenameDomainCommand>]
public class NgConfiguratorPackage : TypeScriptPackage
{
}
