<!-- Generated from Configurator.Builder/ckonf.jsonc: do not edit. -->
# The App '$Configurator'

Its run time configuration is `appsettings.json`; this document describes it from its content and its compile time choices.

## The projects

- The App: `../Configurator.App`
- The Builder: `../Configurator.Builder`

## The type set

The types of the Model packages that the App project references (its heads and what they bring).

## The configurable types by package

| Package | Configurable types |
|---|---|
| CK.AppIdentity | DevRunningStatus |
| CK.AppIdentity.Abstractions | AppIdentity |
| CK.AppIdentity.HttpEndpoint | ForwardedHeaders, HttpEndpoint |
| CK.AppIdentity.PartyClient | PartyClient |
| CK.Configurator | Configurator |
| CK.Cris | Cris |
| CK.Cris.Executor | CrisExecutionHost |
| CK.TS.Angular | NgApp |
| CK.TS.AspNet.Clients | Hosting, StaticFiles |
| CK.TypeScript | TypeScript |

## The singletons

### Singleton `AppIdentity`

Package: `CK.AppIdentity.Abstractions`, type: `CK.AppIdentity.AppIdentityConfiguration`

| Key | Value |
|---|---|
| FullName | `CK/$Configurator/#Dev` |
| DomainName | *(none)* *(default)* |
| PartyName | *(none)* *(default)* |
| EnvironmentName | *(none)* *(default)* |
| Local | `{"PublicUrl":null,"Features":["HttpEndpoint","PartyClient"]}` |
| Remotes | `{}` *(default)* |
| Tenants | `{}` *(default)* |
| StoreRootPath | *(none)* *(default)* |
| TrashBinRetention | `7.00:00:00` *(default)* |
| StrictConfigurationMode | *(none)* *(default)* |

### Singleton `Configurator`

Package: `CK.Configurator`, type: `CK.Configurator.ConfiguratorConfiguration`

| Key | Value |
|---|---|
| CacheRoot | *(none)* *(default)* |
| AnalyzerProject | `CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj` |

### Singleton `Cris`

Package: `CK.Cris`, type: `CK.Cris.CrisConfiguration`

| Key | Value |
|---|---|
| Frontiers | *(none)* *(default)* |

### Singleton `CrisExecutionHost`

Package: `CK.Cris.Executor`, type: `CK.Cris.CrisExecutionHostConfiguration`

| Key | Value |
|---|---|
| ParallelRunnerCount | `1` *(default)* |

## The party '$Configurator'

- Full name: `CK/$Configurator/#Dev`

### Feature `HttpEndpoint`

Package: `CK.AppIdentity.HttpEndpoint`

### Feature `PartyClient`

Package: `CK.AppIdentity.PartyClient`

## The client 'App' of '$Configurator'

### Client feature `TypeScript`

Package: `CK.TypeScript`

Build time:

| Key | Value |
|---|---|
| TargetProjectPath | *(none)* *(default)* |
| DefaultTypeScriptVersion | *(none)* *(default)* |
| IntegrationMode | *(none)* *(default)* |
| InstallYarn | *(none)* *(default)* |
| GitIgnoreCKGenFolder | *(none)* *(default)* |
| AutoInstallJest | *(none)* *(default)* |
| EnableTSProjectReferences | *(none)* *(default)* |
| DefaultCulture | *(none)* *(default)* |
| ActiveCultures | *(none)* *(default)* |
| TypeFilterName | *(none)* *(default)* |
| Barrels | *(none)* *(default)* |
| LibraryVersions | *(none)* *(default)* |
| IgnoreVersionsBound | *(none)* *(default)* |
| GenerateDocumentation | *(none)* *(default)* |
| Types | *(none)* *(default)* |
| ProjectPath | *(none)* *(default)* |
| Facts | `{}` *(default)* |

### Client feature `NgApp`

Package: `CK.TS.Angular`

Build time:

| Key | Value |
|---|---|
| RequestPath | `/` |
| DevServerPort | `4500` |

### Client feature `Hosting`

Package: `CK.TS.AspNet.Clients`

## The Cris commands

### The commands

| Command | Exposure | Handler | Route |
|---|---|---|---|
| `CK.Cris.AmbientValues.IAmbientValuesCollectCommand` | Public | `CK.Cris.AmbientValues.AmbientValuesService.GetValues` | `/.cris` |
| `CK.IO.Configurator.IAddAppCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddAppContextCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddAppPackageCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddAppPackagesCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddAppTypeCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddPropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAddRemoteCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IAlignPackageVersionsCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IChangeProfileCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ICheckSolutionCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ICloseSolutionCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ICreateCKliSolutionCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ICreateDeploymentCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ICreateSolutionCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IExcludeAppPackageCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetActivitiesQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.Handle` | `/.cris` |
| `CK.IO.Configurator.IGetAppCommandsQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetAppPackageCandidatesQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetAppPackageImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetAppPackagesImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetAppTypeCandidatesQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetBranchesQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetCKliStacksQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetCKliWorldQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetClosureQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetCommandsQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetConfigurableTypesQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetDevSecretQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetDomainRenameImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetEditorStateQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetExclusionImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetLevelItemsQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetPackageQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetPackagesQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetPlugImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetProfileChangeImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetProfilesQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetRenameImpactQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetSolutionProfilesQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetValueTextQCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IGetWorldsQCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IIncludeAgainCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ILockPropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IOpenCatalogCommand` | Public | `CK.Configurator.ConfiguratorCatalogHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IOpenSolutionCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IOpenSolutionItemCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRedoCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IReloadCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveAppCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveAppContextCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveAppPackageCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveAppTypeCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveDevSecretCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemoveLockEntryCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRemovePropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRenameCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRenameDomainCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRenamePropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IRevertPropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISaveCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISetCatalogSourceCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISetCommentCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISetDevSecretCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISetValueCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISetValuesCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.ISyncBuilderEnginesCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IUndoCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.Configurator.IUnlockPropertyCommand` | Public | `CK.Configurator.ConfiguratorEditorHandlers.HandleAsync` | `/.cris` |
| `CK.IO.LocalFileSystem.ICreateFolderCommand` | Public | `CK.LocalFileSystem.LocalFileSystemHandlers.Handle` | `/.cris` |
| `CK.IO.LocalFileSystem.IGetFoldersQCommand` | Public | `CK.LocalFileSystem.LocalFileSystemHandlers.Handle` | `/.cris` |

### The events

*(none)*

## The other root keys

The App owns none of them (no configurable type, no structural key): they are the sections that its host reads.

`Logging`, `CK-Monitoring`
