# CK.IO.Configurator

The commands of the configurator, the application that edits the Unified Configuration of a solution. They are handled
by [CK.Configurator](../CK.Configurator/README.md); a client application (the Angular component of the configurator)
sends them.

## The catalog

Every catalog command targets a catalog by its source, the command part `ICommandCatalogSource`: a `World` (the command
part `ICommandCatalogWorld`) and the `Version` of one of its published profiles (the version names the branch and the CI
build). The World is the URL of the GitHub repository of a Stack (its default World), followed by `/tree/main/@net8`
for its `@net8` LTS World, or the local folder of the clone of the Stack (its `@net8` sub folder for the LTS World). The
backend keeps the opened catalogs by their source.

Two queries list what a World published, to choose a source:

| Query | Result |
|---|---|
| `IGetWorldsQCommand` (`World`) | `IList<string>`: the Worlds of the Stack of the World, its default World first, then its LTS Worlds (the ones that the index of the default World names). |
| `IGetBranchesQCommand` (`World`, `IncludeDeprecated`) | `IList<IBranchInfo>`: the branches ("stable", "alpha"... "explo/{name}"), each with its latest profile, the stable line first. |
| `IGetProfilesQCommand` (`World`, `Branch`, `IncludeDeprecated`) | `IList<IProfileInfo>`: the profiles of a branch, its regular and CI builds together, the latest first. |

An `IProfileInfo` is a `Version`, its `Branch`, `Date` and `ClashNumber`, `IsCI`, `IsDeprecated` and `HasFeeds` (a profile
published before the profiles carried their feeds has none: a catalog can't be opened on it).

| Command | Result |
|---|---|
| `IOpenCatalogCommand` | `ICatalogInfo`: the numbers of packages, configurable types and commands. The packages that are not analyzed yet are analyzed first (about a minute when nothing is). |
| `IGetActivitiesQCommand` | `IList<IConfiguratorActivity>`: the long activities that the backend runs now, the oldest first (an activity can run inside another one). An activity has a `Key` and its `Arguments` (a locale key of the client and its parameters), its current `Step` (a locale key) and the `Seconds` since it started. It is answered while the other commands run: the client shows them while it waits. |
| `IGetConfigurableTypesQCommand` | `IList<IConfigurableTypeInfo>`: the name, kind, opt-in or opt-out (`OptOut`), type and package of each configurable type, the specializations of a configurable real object (`IRealObjectSpecializationInfo`: their type, package and own keys), its section, its values per deployment, its secrets, its restrictions (`ILockInfo`), the capabilities of its properties (`IPropertyLevelInfo`) and the owners of an option. |
| `IGetClosureQCommand` | `IList<string>`: what a selection brings in, the packages that a ResourceSpace keeps from the resource groups of the `Packages` when the `Roots` are required. |
| `IGetCommandsQCommand` | `IList<ICommandInfo>`: the commands, their exposure, their primary interface and the packages of their interfaces. |
| `IGetPackageQCommand` (`PackageId`) | `IPackageInfo`: its identifier, its version and its readme (Markdown). |

An `IConfigurableTypeInfo` and an `ICommandInfo` (its primary interface) carry the `Summary` and the `Remarks` of the
Xml documentation of their type, in Markdown.

## The editor

The editor edits the central configuration (`ckonf.jsonc`) of one solution and the overlays of its deployments
(`Deployment/#Production/ckonf.jsonc`), held by the backend. A view is the central configuration or a deployment (the
`ICommandEditorView` part of a command: its `Deployment`, null for the central one): the view of a deployment is its
merged configuration, and its edits are written in its overlay. Every command returns the `IEditorState` of a view, its
standard result (an `IStandardResultPart`: a command that doesn't apply to the solution as it is changes nothing, is
not `Success` and its `UserMessages` say why): its
folder and file, whether a document is dirty, can undo or redo, changed on disk, the source of the catalog (the
`"$configurator"` root key of the central configuration: `CatalogWorld`, `CatalogVersion`; the version is the one of the
profile that the versions of the projects designate when the named profile doesn't carry them: see the fix
"UseProfile"), the documents
(`IEditorDocument`: name, base, file, dirty, new, changed on disk, the counts of the errors and warnings of their view),
the files that the commands edit besides the views (`IEditorFile`: the loaded App and Builder projects, the development
secrets once a command changed them; name, file, dirty, new, changed on disk),
the properties of the view (`IEditorNode`, in document order: path, name, depth, kind, value, comment, the `Role` and
the `TypeName` that the catalog gives them, their `Origin` in the view of a deployment, their lock: `LockLevel`,
`LockSource`, `CanUnlock`, `LockContainer` (the object whose `"$LOCK"` holds the entry: where it is unlocked or
removed; none for a lock of the code), the capability of the code: `MaxLevel`, and their secret: `SecretName` (the resolved name of `"(auto)"`, `SecretIsAuto`), `SecretStatus`,
`SecretDevDefault` and `SecretCodeDevDefault` in the central view), the names of the development secrets
(`DevSecrets`, central view), its problems
(`IEditorProblem`: the "Static" checks once the catalog is opened, a modeled section checked against its schema included, the "Build" ones of the check by the builders, and
the `Fix` that the editor offers: "WriteHere" for an inherited value per deployment, its value written by an
`ISetValueCommand`; "Remove" for a key that must not be written (a derived one), removed by an `IRemovePropertyCommand`; the fixes of the set of an App, with their `FixArgument`: "AddPackage", "MakeReference",
"OptimizeOut", "RemoveReference", "RemoveTypesEntry", "RemoveExclusion", "Exclude", applied by the App package commands below with the `Path` of the
problem as their `AppPath`) and
the status of that check (`CheckStatus`, `CheckIsStale`), the configurable types of the local code of the Apps that
the check analyzed (`LocalTypes`: `IConfigurableTypeInfo` with `IsLocal`, the assembly name as `PackageId`, the local
source files as `SourcePath` and `ConfigurationModelSourcePath`), its
analyzed assemblies with the short C# names of their CKomposable Types (`LocalAssemblies`: `IEditorLocalAssembly`), the values that the absent keys of the modeled sections take
from a `Defaults` level (`IEditorDefaultedValue`: path, value, the property that gives it), the parties of the Apps
(`IEditorParty`: the App, its party name, its domain, its environment, its full name, whether it is derived, whether
the App is a fleet: the name of an App is its party name, its full name is `{Domain}[/{segments}]/{Party}/{Environment}`,
the domain and the environment of a deployment come from its path), the remotes that are Apps of the solution with their
other side (`Connections`: `IEditorConnection` `Path`, `AppPath`, `ReversePaths`; a missing side is an error with the fix
"AddReverseRemote", an `IAddReverseRemoteCommand`), and the sets of the Apps of
the view once the catalog is opened (in the view of a deployment, with the packages that it adds) (`IEditorApp`: its project file, local code, references, written
packages and exclusions, the kept (`IEditorKeptPackage`: a head, the heads that bring it, or the local code), cut and unreached Model packages that the worker of the catalog computes, the
configurable types of the set and the excluded ones with the entry that excludes them, `IEditorExcludedType`), and the
AppContexts of the solution (`IEditorAppContext`: its path and the folder of its Builder, "{RootPath}/{Name}.Builder",
and whether it exists; the `.App` and `.Host` project files of its Apps, `IEditorAppProjects`, read from the central
configuration: without the catalog).

| Command | What it does |
|---|---|
| `IOpenSolutionCommand` (`Folder`) | Opens the `ckonf.jsonc` of the folder and the overlays of its deployments (an opened solution is closed). |
| `IGetEditorStateQCommand` | Returns the state of a view. |
| `ISetValueCommand` (`Path`, `Json`, `CreatePath`, `WithLeadingComments`) | Sets the value of a property; the comments around it are kept. In a deployment, it is written in its overlay. `CreatePath` adds a missing property with the objects of its path (the forms). `WithLeadingComments`: `Json` starts with the comments of the property (the text of `IGetValueTextQCommand`), they replace the ones above it (none removes them). |
| `ISetCommentCommand` (`Path`, `Comment`, `CreateSection`) | Sets the comment of a property (the comment of its page): `//` lines above it, an empty line between the paragraphs, wrapped at 120 columns; null or empty removes it. With `CreateSection`, a property that the central configuration doesn't write (an implicit page) is written as `{}` with the missing objects of its path, in the same edit. One undo step. In a deployment, the property must be written by its overlay. |
| `ISetValuesCommand` (`Values`: `IPropertyValue` `Path`, `Json`, on a view) | Sets or removes several properties in one edit (one undo step): a value is written with the missing objects of its path, a null one removes the property (in a deployment, as `IRemovePropertyCommand`). Unplugging a feature unplugs the ones that require it; plugging one plugs its requirements. |
| `IGetAppCommandsQCommand` (`AppPath`) | The commands of an App as its last build describes them (the `architecture.json` of its host; in a deployment, of the host that its build generates): `IAppCommands` (the file, its date or null when never built, whether the configuration changed since, the commands with their handler or none, their validators... (`IAppHandler`: the owner class, the method, its assembly and its parameter), the remotes that can send them, the catalog's summary and package; the events; the remotes that have the Cris channel: their frontier, the commands they can send and the refused ones). |
| `IGetHandlerSourcesQCommand` (`AppPath`) | The source of the handlers of an App (`IAppHandlerSources`): the line of the attribute of each method, the page of its file or its local path, and whether the ones of the local code need a check of the builders. |
| `IOpenHandlerSourceCommand` (`AppPath`, `Assembly`, `Type`, `Method`, `Parameter`) | Opens the source file of a handler of the local code with the operating system of the backend: a file of the folder of the solution only. |
| `IGetValueTextQCommand` (`Path`) | The comments above a property then the source text of its value (comments included), with a zero base indentation: "Edit as JSON" (an object node has no value, a node's comment is not its source text). In a deployment, the text that its overlay writes; null when the document doesn't write it. |
| `IAddPropertyCommand` (`ObjectPath`, `Name`, `Json`) | Adds a property at the end of an object, with the indentation of its siblings (enabling an option or a feature). |
| `IRemovePropertyCommand` (`Path`) | Removes a property with its comma and its comments; in a deployment, an inherited one is removed by a `null`. A remote that is an App is removed with its other side. |
| `IGetPartytectureQCommand` (on a view) | Gets the architecture of the System as the parties see it (`IPartytecture`): the AppContexts, the parties, their clients and tenant domains, the connections with the Cris frontier of each end, and what the CKonf plugins of the profile draw (`IPartytectureDrawing`: a real object, or a badge on a party, a client or a tenant domain). |
| `IAddReverseRemoteCommand` (`Path`, on a view) | Adds the missing side of a connection between two Apps: the App that the remote is gets the party that declares it as a remote. |
| `IRevertPropertyCommand` (`Path`) | In a deployment, removes a property from its overlay: it is inherited again. |
| `IRenamePropertyCommand` (`Path`, `NewName`) | Renames a property (an entry of a dictionary), its value and its comments kept; in a deployment, only one that its overlay writes and doesn't inherit. |
| `ILockPropertyCommand` (`Path`, `Level`) | In the central configuration, locks a property: an entry of the `"$LOCK"` of its App or configurable real object, at a level that lowers its level (below the capability of the code, "Init" by default for a value; never "Run"). |
| `IUnlockPropertyCommand` (`Path`) | Removes the literal pattern of a `"$LOCK"` that names the property. |
| `IRemoveLockEntryCommand` (`ObjectPath`, `Pattern`) | Removes an entry of the `"$LOCK"` of an object, even one that names no property. |
| `ISetDevSecretCommand` (`Name`, `Value`) | Sets a development secret (`#Dev/Secrets.json`): the value of a secret name for the development. |
| `IRemoveDevSecretCommand` (`Name`) | Removes a development secret. |
| `IGetDevSecretQCommand` (`Name`) | Gets the value of a development secret (local callers only): the state gives the names only (`IEditorState.DevSecrets`). |
| `IAddAppPackageCommand` (`AppPath`, `PackageId`) | Adds a package to an App: the packages of an App are the references of its App project. Nothing is written there when the App references it already; otherwise its `PackageReference`, and the heads that it brings are optimized out. Its exclusions and its entries in the `"Types"` are removed. A package that an exclusion cuts (not excluded itself) is refused: adding it can't bring it back. In the view of a deployment, the package is added to the deployment (`"Deployment:Apps:$Name:Packages"`), never to the App project. Fixes "AddPackage" and "MakeReference". |
| `IAddAppPackagesCommand` (`AppPath`, `PackageIds`) | Adds several packages to an App in one edit (J5): the ones that no other of them brings become heads (their `PackageReference`), the others come with them; each one as `IAddAppPackageCommand` adds it. The central configuration only. |
| `IRemoveAppPackageCommand` (`AppPath`, `PackageId`) | Removes a head of an App: the `PackageReference` of its App project. The exclusions of a removed head that nothing else brought go with it. Fixes "OptimizeOut" and "RemoveReference". |
| `IAddAppTypeCommand` (`AppPath`, `TypeName`) | Adds a single type to the `"Types"` of an App: its assembly qualified name only (a package is refused: "Add a package..."; the kind of an external type is declared by an adapter package). |
| `IGetAppTypeCandidatesQCommand` (`AppPath`) | The names that "Add a type..." suggests: the public types of the assemblies of the catalog packages that the App references, without the ones of its `"Types"`. |
| `IRemoveAppTypeCommand` (`AppPath`, `Entry`) | Removes an entry of the `"Types"` of an App. Fix "RemoveTypesEntry". |
| `IExcludeAppPackageCommand` (`AppPath`, `Entry`, `Requirers`) | Excludes a package (`"*, Assembly"`) or a single type: an entry of the `"ExcludedTypes"`, with the `Requirers` (the types that require it) in the same edit. A head that nothing else brings is refused: it is removed, never excluded. Fix "Exclude". |
| `IGetExclusionImpactQCommand` (`AppPath`, `Entry`) | What an exclusion takes out of the set before doing it (`IExclusionImpact`: the assemblies and the configurable types that leave it, the requirements it breaks, and when `HasRequirers`, the `Requirers` to exclude with it so that nothing breaks). |
| `IIncludeAgainCommand` (`AppPath`, `Entry`) | Removes an entry of the `"ExcludedTypes"`. Fix "RemoveExclusion". |
| `IGetLevelItemsQCommand` (`Path`, `Kind`, `OwnerTypeName`, on a view) | The items of a level (`IEditorLevelItem`): the configurable types of its kind ("Features", "ClientFeatures", "Options", "ClientOptions") in the set of the App or excluded from it (a party: the features of its side), then the ones that another package brings, with their `State` ("On", "Off", "Excluded", "Package"), their `Source` ("Here", "Defaults" with the property that gives it in `From`, "Type", or "Requirement": an option enabled by default that a requirement that is off disables, named in `DisabledBy`), what they inherit (`InheritedOn`), the exclusion that excludes them, what they require (`Requires`: the required features, or the abstractions with the features that implement them, "IWebAppBuild (NgApp)"). What a level inherits is found as the run time finds it: its "Defaults" above, the central "Defaults:App". |
| `IGetPlugImpactQCommand` (`Path`, `Kind`, `OwnerTypeName`, `TypeName`, `Plug`, `Chosen`, on a view) | What plugging or unplugging an item of a level changes (`IPlugImpact`): its `Edits` (`IPlugEdit`: `LevelPath`, `TypeName`, `Name`, `Path`, `Json`, null to remove; the item first), that an `ISetValuesCommand` applies, and the requirements that remain to be chosen when plugging (`Choices`: `IPlugChoice` `LevelPath`, `Requirement`, `Candidates`: `IPlugCandidate` in any state, only an "Off" one can be chosen). The run time never unplugs a feature whose requirement is missing (its party fails): unplugging unplugs the items that lose a requirement, plugging plugs the requirements that a single available item satisfies or the `Chosen` ones (and theirs), transitively. A local party and its clients are one scope: a client feature can require a party feature of its party. |
| `IGetAppPackageCandidatesQCommand` (`AppPath`) | The packages that can be added to an App, ranked (`IAppPackageCandidate`: the packages of a configurable singleton or real object, then the ones whose requirements are in the set and open them, in the set but not opened ("Unopened"), partly, the others; `Requirements`; `ClosedBy`: the requirements in the set that don't open it (a package of the set opens the packages that require it by its presence or, when it brings features, once one of them is declared in the App, J1), with their features, `IAppPackageClosedRequirement`; `CutBy`: the exclusions that cut it, it can't be added). |
| `IGetAppPackageImpactQCommand` (`AppPath`, `PackageId`, `Removal`) | What adding a package brings, or what removing a head takes away, before doing it (`IAppPackageImpact`: its `PackageReference`, the heads optimized out, the packages that enter or leave the set, the opt-out configurable types that come on (whatever their kind), the new problems; for an addition, the opt-in configurable types available to declare and the other Apps that already have the package). |
| `IGetAppPackagesImpactQCommand` (`AppPath`, `PackageIds`) | What adding several packages brings, before `IAddAppPackagesCommand` (`IAppPackageImpact`, its `NewHeads`: the packages whose `PackageReference` is added). |
| `ICreateDeploymentCommand` (`Name`, `Base`, `WriteValuesPerDeployment`) | Creates a deployment ("#Staging", "Paris/Shop/#Production"), written at the next save, optionally with the values per deployment that it would inherit. |
| `ICreateSolutionCommand` (`Folder`, `Domain`, `GlobalDomainPrefix`, `World`, `Version`) | Creates a solution in an empty or new folder (its `.slnx`, `ckonf.jsonc`, `nuget.config` with the feeds of the profile, `global.json`, `Directory.Build.props`, `.gitignore`, a git repository with a first commit) and opens it. The catalog must be opened. |
| `IGetCKliStacksQCommand` | `ICKliStacks`: the local CKli stacks (`ICKliStackInfo`: URL, private, folder), the version of CKli or why it can't be used (not on the PATH, older than 0.62.0). |
| `IGetCKliWorldQCommand` (`StackPath`) | `ICKliWorld`: the default World of a stack, the folders that hold its repositories, the names they take and the URL prefix of the stack's owner. |
| `ICreateCKliSolutionCommand` (`StackPath`, `WorldFolder`, `RepositoryUrl`, `Domain`, `GlobalDomainPrefix`, `World`, `Version`) | Creates a solution as a new repository of a CKli stack and opens it: `ckli repo create` creates the REMOTE repository, adds it to the World and clones it on a `dev/` branch with the common files of the stack; the configurator writes the `ckonf.jsonc` (in the `.slnx`) and commits it. When CKli fails, nothing is written. The catalog must be opened. |
| `IAddAppContextCommand` (`Name`, `Packages`) | Adds an AppContext with its first App (`"$Name"`): its Builder and the App and Host projects. |
| `IAddAppCommand` (`AppContext`, `Party`, `Packages`) | Adds an App to an AppContext: its App project (the packages, at least one) and its Host; the Builder references it with the engines it requires. |
| `IRemoveAppCommand` (`AppName`) | Removes an App (not the only one of its AppContext) and its projects, after a commit when the solution has changes; the engines that only it required leave the Builder. |
| `ISyncBuilderEnginesCommand` (`AppContext`) | Synchronizes the engines of the Builder of an AppContext with the packages of its Apps: the smallest set of the required engines, the missing ones added, the others removed. Fix "SyncEngines". |
| `IRemoveAppContextCommand` (`Name`) | Removes an AppContext, its projects and its entries in the deployments, after a commit when the solution has changes. |
| `IGetRenameImpactQCommand` (`Path`, `NewName`, `RenameFolder`) | What renaming an AppContext or an App changes, without changing anything, unsaved edits included (the documents of the editor) (`IRenameImpact`: why it is impossible, its new path, whether its "RootPath" folder is named after it, the party renamed, and the changes in order: `IRenameChange`). |
| `IRenameCommand` (`Path`, `NewName`, `RenameFolder`) | Renames an AppContext or an App: the folders and the files of its projects, their references (`.slnx`, `ProjectReference`s, the launch profile of a host), its entries in the documents and, when a party is renamed, its keys and values (`"$Front"`). The single App of an AppContext, named after it, is renamed with it. The documents must be saved; a commit first when the solution has changes. |
| `IGetDomainRenameImpactQCommand` (`Domain`, `GlobalDomainPrefix`) | What renaming the domain of the solution changes, without changing anything, unsaved edits included (`IRenameImpact`, with `FullNameChanges`: the number of parties whose full name changes). |
| `IRenameDomainCommand` (`Domain`, `GlobalDomainPrefix`) | Renames the domain of the solution: its `"Domain"` and `"GlobalDomainPrefix"` (removed when null) in the central configuration and, when the prefix of the projects of the Apps changes, their projects and references (as `IRenameCommand` moves them). A deployment folder that would spell the new domain is an error. The documents must be saved; a commit first when the solution has changes. |
| `IOpenSolutionItemCommand` (`Item`, `Path`) | Opens an item of the solution with the operating system: the folder of the solution, the file of the view, the folder or the project file of a Builder, of an App or of a Host, the source file of a type of the local code or of its configuration model (`Path` is the full name of the type). The backend resolves the path (an arbitrary path is never opened); `ICommandLocalCallerOnly`. |
| `IGetSolutionProfilesQCommand` | `IList<IProfileInfo>`: the published profiles of a branch of the World of the solution (`Branch`, null for the branch of its profile), the latest first (not the deprecated ones nor the ones without feeds): the choices of "Upgrade the profile". Empty for a solution without profile or on the local profile of its World. |
| `ISetCatalogSourceCommand` (`World`, `Version`) | Writes the `"$configurator"` root key: the catalog that types and checks the documents once it is opened (`IOpenCatalogCommand`). Fix "UseProfile". |
| `IUndoCommand`, `IRedoCommand` | Undo and redo the edits, in any document: the state is the view of the changed one. |
| `ISaveCommand` (`Overwrite`) | Saves the dirty documents (a file that changed on disk is overwritten only with `Overwrite`), then the builders check the configuration. |
| `ICheckSolutionCommand` | Checks the saved configuration with the builders again. |
| `IReloadCommand` | Reads the documents again (the edits are lost). |
| `ICloseSolutionCommand` | Closes the solution. |

A path is the property names separated by `:`, case insensitive (`"AppContexts:Front:App:AppIdentity:Local:HttpEndpoint"`); a
value is JSON text. An edit that fails (a missing path, an existing property, an invalid value) is an error result.

The commands have no authentication part: the configurator is a development tool that runs locally. A hosting that
exposes them to a web site adds it, by extending them (a command family can be restricted by an extension).
