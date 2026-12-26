# CK.Configurator

The backend of the configurator: it handles the commands of [CK.IO.Configurator](../CK.IO.Configurator/README.md) with
the catalogs of [CK.Configurator.Catalog](../CK.Configurator.Catalog/README.md).

- `ConfiguratorCatalogService` (a singleton) keeps the opened catalogs by their source (a World and a profile version):
  `ConfiguratorCatalogService.OpenAsync` resolves the source, analyzes what is missing and loads the catalog once;
  `OpenedCatalog.GetServerAsync` starts its worker server on the first request that needs it (a closure). The workers
  stop when the service is disposed. `ConfiguratorCatalogService.Activity` (`ConfiguratorActivity`) holds the long
  activities that run now, with their current step: opening a catalog, starting its worker, computing the set of an
  App (`EditorAppSets`), analyzing the local code (`EditorLocalCode`). Their keys and steps are locale keys of the
  client ("CK.Configurator.Activity.*"); `IGetActivitiesQCommand` returns them. `ConfiguratorCatalogService.GetWorldsAsync`, `ConfiguratorCatalogService.GetBranchesAsync` and
  `ConfiguratorCatalogService.GetProfilesAsync` list what a World published (the profiles read are kept in the
  `profiles` folder of the cache). Its configuration is `ConfiguratorConfiguration`, the "Configurator" configurable
  singleton of the App: its section is the root key `"Configurator"` (in the App's `ckonf.jsonc` and in the host's
  configuration), and the service receives it configured:
  `"Configurator": { "CacheRoot": "...", "AnalyzerProject": "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj" }`.
  The cache defaults to `CatalogCache.DefaultRoot`; the analyzer (`ConfiguratorCatalogService.Analyzer`) defaults to
  the CK.Configurator.Catalog.Worker package of the version of CK.Configurator.Catalog: a development build (the zero
  version) configures the worker project (absolute or relative to the folder of the development solution).
- **A profile is analyzed by its own worker** when it has one (`CatalogSource.Worker`: the CK.Configurator.Catalog.Worker
  package of the profile, built with the packages it analyzes), unless the analyzer is a project (a development build:
  the analyzer being developed is used). When the worker of the profile fails, or writes another format of the analyses
  (`CatalogCache.HasOtherFormat`: it is then remembered, `CatalogCache.SetIncompatibleWorker`), the `Analyzer` is used.
- `ConfiguratorCatalogHandlers` maps the catalog to the result Pocos. A catalog that can't be opened is an error result
  (the details are in the logs). No right is checked (see CK.IO.Configurator).

## The editor

[`ConfiguratorEditorService`](Editor/ConfiguratorEditorService.cs) (a singleton) holds the documents of the editor: the
central configuration (`ckonf.jsonc`) of one solution and the overlays of its deployments (`Deployment/#Production/ckonf.jsonc`,
found with `CentralDeployment.DiscoverFolders` of CK.Engine.Configuration). Its methods return an `EditorSnapshot` of a
view, mapped to the `IEditorState` of every editor command by [`ConfiguratorEditorHandlers`](Editor/ConfiguratorEditorHandlers.cs).
A method that refuses a command (it doesn't apply to the solution as it is) throws a `CKException`: the handlers turn it
into the standard result of the command (`IEditorState` is an `IStandardResultPart`): the state of its view, not
`Success`, with the reason in its `UserMessages`. Any other exception is a bug that Cris reports as such.

- **The text is edited with the JSON language** of CK.TypeScript.Transform (`JsonCodeEditorExtensions`): an edit
  changes only its tokens, the comments and the layout are kept. The property names are case insensitive, like the
  configuration keys.
- **Undo and redo** keep the texts before the edits (a document is a few kilobytes), in one history for the solution:
  an undo changes one document and returns its view. A document is dirty when its text differs from the saved one:
  undoing back to it makes it clean. Creating a deployment (`CreateDeploymentAsync`, its name checked by
  `CentralDeployment.ValidateName`) is an edit too: its overlay is written at the next save.
- **The files are read and written as bytes:** their encoding (UTF-8, with or without BOM) is kept. Their SHA-256
  detects a change on disk since they were read or saved (an editor, a pull): a save (of every dirty document) is then
  refused unless it overwrites, or the solution is reloaded (its edits are lost).
- **The view of a deployment** ([`EditorTree`](Editor/EditorTree.cs)) is its merged configuration: the central one, the
  overlays of its bases (`"$BASE"`), its own overlay (a JSON Merge Patch, case insensitive), each property with its
  origin ("Central", a base, "Deployment" when its overlay writes it, "Removed" for a `null`). Its edits are written in
  its overlay: a value with the objects of its path that the overlay doesn't have, "Remove here" (a `null`, or the
  removal of what only the overlay writes), "Revert to inherited" (the removal from the overlay, and of the objects that
  become an empty `{}` where an object is inherited).
- **The snapshot lists the properties** in document order, with their path (the names separated by `:`), their depth,
  their kind, the JSON text of a value that is not an object, and the comments written on the lines above them (the
  documentation that people read). The `"$configurator"` root key gives the source of the catalog of the solution.
- **The catalog of the document** is the one of its `"$configurator"` root key (`ConfiguratorEditorService.SetCatalogSourceAsync`
  writes it: an edit). When it is opened (`ConfiguratorCatalogService.TryGetOpened`: the editor never opens a catalog,
  this takes a minute), [`ConfigurationChecker`](Editor/ConfigurationChecker.cs) types the properties (their role: a
  AppContext, a configurable real object, an App, a singleton, a party, a party feature, a client, a client feature, an option) and
  checks the document statically, with the rules of the build: the root keys, the keys of an AppContext (its
  structural keys, published by the App builder: `AppContextConfiguration.StructuralKeys`; its other keys are its
  configurable real objects, by their name, a role "RealObject"; one that the catalog doesn't know is a warning; it has
  one App, `"App"`, or several, `"Apps"` with at least one, never none and never both: an error) and
  the root keys of an App (its structural keys, `AppContextConfiguration.AppStructuralKeys`; its configurable
  singletons, by their name, a role "Singleton", `"AppIdentity"` included: its parties are the slots and the entries of
  its model; the sections of the host that the packages declare
  with `[assembly: ConfigurationHostSection]`, a role "HostSection"; another key is a warning: the build doesn't judge it,
  the host reads it). A configurable real object and a configurable singleton have no activation (`true` or a section
  checked against the schema of their model, never `false`); a real object in an App and a singleton in an AppContext
  are errors. They are there when their type is: the view has the ones that the document doesn't write, a property of
  kind "Implicit" (a singleton whose type is in the computed set of its App, a real object whose type is in the computed
  set of an App of its AppContext; an App that excludes a real object that another App of its AppContext holds is an
  Info). Whether their section is written or not is a detail: their configuration is always edited the same way, and
  their defaults (`true`, or no section) are checked like a section, their required keys included (they must come from
  a "Defaults"; an error otherwise). Writing one of their values writes their section; removing their section resets
  them to their defaults; only the exclusion of their type takes them away. The editor never offers to "add" them and
  never writes `true`; it doesn't offer their exclusion either: the types that take them as a constructor parameter
  would stay (the type sets don't relate them yet), an exclusion written by hand is reported by the engine at build
  time. The configurator never guesses the most specialized type (the catalog holds every package and not the
  type set of an App): the keys of the type that declares the name are checked strictly against its schema, a key that
  only specializations have is a warning that names them and their packages, "valid only if the AppContext holds it"
  (the App, for a singleton), its value is checked against the schema of each of them (an error when none accepts it),
  a key in none is an error. Then the configurable types known by the catalog (a key of a party that is no feature is a warning: the
  build leaves it to the run time), an option under another owner, a configurable type that is not `true`, `false` or a
  section (`false` turns it off, on an opt-in type too: it is what "Unplug" writes where the level inherits it), the syntax of `"$LOCK"`, `"$PER_DEPLOYMENT"` and `{ "$SECRET": "..." }` (with its
  optional `"$DEV_DEFAULT"`, a warning in a deployment that never uses it), the sealed sections (CK.ConfigurationReader's
  rule: a nearer level that redefines a sealed section is an error; a `"SealedSection"` outside a `"Defaults"` seals
  nothing and is an error, and so is a sealed `Defaults:App`: every App is a nearer level of it), a secret written as a plain value (an error, as the
  builders: no fallback), an optional handle (`"$SECRET?"`: an error, the code decides with a nullable property) and an
  invalid secret name (`"(auto)"`, the automatic name, is valid), the requirements of a declared feature, or of a party
  feature active in a party without being written there (`EditorAppSets.ImplicitFeatures`: it is said "active without
  being written"; in a party of an App whose set is computed, a feature that the App doesn't have is not active, even
  opt-out) ([`EditorRequirements`](Editor/EditorRequirements.cs): its `[Requires]`, a feature or an abstraction that features
  implement; as the build and the run time check them, a required feature or abstraction is in its scope, a client or
  a party, and for a client its party too: a missing one is an error with the fix `EditorProblemData.DeclareFix`, the
  path where it is declared, when it is a feature or an abstraction that one feature implements), a missing required
  secret (an error with the fix `EditorProblemData.ConfigureSecretFix`: its handle, the automatic name), and the required types of the options ("only with it": an explicit option that requires a disabled type
  is an error, an opt-out option that is not declared is disabled with it, an Info). The parties are the local party
  of an App, its tenant domains and their remotes: each one is a scope, a remote has its own features (never a feature
  of the local parties only, `ParentSectionKind` "Local"; the two sides of an asymmetric feature read "XXX" on a local
  party and "XXXRemote" on a remote). The view of a deployment is checked the same
  way, then by [`DeploymentChecker`](Editor/DeploymentChecker.cs): the keys that an overlay can't write, its `"$BASE"`,
  the builders of its `"Deployment"` settings, and the values per deployment that it inherits
  (`CentralDeployment.FindInheritedValues`: the `"$PER_DEPLOYMENT"` markers and the `[ConfigurationPerDeployment]` of the
  types of the catalog on the local party, its defaults and its clients, on the configurable singletons of the Apps and
  the configurable real objects of the AppContexts), one problem per property that an overlay
  writes as a whole (an array, not its items), with the fix `EditorProblemData.WriteHereFix` (its inherited value
  written in the overlay). A deployment can be created with them written (`CreateDeploymentAsync`'s
  `writeValuesPerDeployment`). The parties of the Apps ([`EditorParties`](Editor/EditorParties.cs), CK.AppIdentity):
  the full name of an App is derived from its name (its party, after the segments of its domain), the `"Domain"` and the
  environment (a deployment's path gives both), as the projection of the central configuration writes it. Its
  `"AppIdentity:FullName"` is then derived (written: a warning when it is the same, an error otherwise) and its
  `"PartyName"`, `"DomainName"` and `"EnvironmentName"` can't be written (the run time refuses them), with the fix
  `EditorProblemData.RemoveFix`; without a domain nothing is derived, and a fleet writes its `"FullName"` (the pattern of
  its party name). A remote whose party name is the one of an App (its `"PartyName"`, the party of its `"FullName"`, or
  `"$"` and its key; a fleet by its pattern, `EditorPartyData.RemoteKey`) is that App unless it writes another domain, as
  the build reads it (CK.AppIdentity.Engine): `EditorPartyData.RemotePaths` lists the remotes of the view that are an
  App, in the `"Remotes"` of the Apps and of their tenant domains. Such a remote that is the App itself, that writes a
  fleet key (`"InstanceCount"`, `"Instances"`, `"MaxInstanceCount"`: the build copies the App's, the fix removes it) or
  that is in the central `"Defaults:App"` (every App would have it, the App itself included) is an error.
  A connection between two Apps has two sides: the App that a remote is must have the party that declares it in its own
  `"Remotes"` (the App, or the tenant domain with its `"DomainName"`; the remotes of an Opened tenant template are not
  concerned: its run-time tenants have free names). A missing side is an error, as in the build, with the fix
  `EditorProblemData.AddReverseRemoteFix` (`AddReverseRemoteAsync`). `EditorSnapshot.Connections` lists these remotes
  with their other side: `AddRemoteAsync` adds both sides, `RemovePropertyAsync` removes both, in one edit.
  `GetPartytectureAsync` gives the architecture of the System in a view (`EditorPartytecture`): the AppContexts with their
  configured real objects, the parties with their clients and tenant domains, their connections with the Cris frontier of
  each end (written or taken from a `"Defaults"`) and its number of commands in the last build (`EditorAppCommands`).
  The CKonf plugins analyze the sections as the application reads them: with the values of the `"Defaults"` above them, and
  the sections that a party inherits without writing them. A problem of an inherited value is on the value where it is
  written, once.
  The sections that the CKonf plugins draw have their drawing: the plugins analyze the merged configuration of a
  deployment only when its architecture is read. Without its catalog, a document has an Info
  problem that says so. The keys of a section are free.
- **The structure of an "AppIdentity" and a party feature active in a party have their page,** written or not
  (`EditorAppSets.AddImplicitParties`, after the check: the checker checks what is written, and the features active
  without being written as declared ones). The view has, with the kind "Implicit", the "Local" (a role "Party"), the
  "Remotes" and the "Tenants" of the "AppIdentity" of an App, the "Local" and the "Remotes" of each of its tenants, and
  (a role "PartyFeature") the features of the computed set of the App that a party (the "Local" of its "AppIdentity" or
  of one of its tenants, a remote of them) doesn't write while they are active there (`EditorAppSets.ImplicitFeatures`):
  the features of its side (parent section kind "Local" or "Party" for a local party, "Remote" or "Party" for a
  remote) whose nearest declaration in the levels of the party is not `false` or, without declaration, that are
  opt-out. Writing one of their values writes their section; `false` turns an opt-out feature off.
- **The sets of the Apps** ([`EditorAppSets`](Editor/EditorAppSets.cs)): the set of each App of the central
  configuration is computed by the worker of the catalog (`CatalogWorkerServer.GetAppSetAsync`, started by the first
  one), as the engine computes it, and kept until what it depends on changes (`EditorAppSet`). The packages of an App
  are the references of its App project (`CentralApp.AppProjectFolder`: `{Folder}.csproj` or its single project): its
  heads (`Heads`: its `PackageReference`s; `LocalHeads`: the local projects of its `ProjectReference`s) and what they
  bring (`BroughtBy`: a catalog package with the heads that bring it). Its references are the catalog packages of the
  `PackageReference`s of its App project and of its local projects (followed), with their dependencies in the catalog
  (what NuGet restores in the bin, that the engine sees); its exclusions are the `"*, Assembly"` entries of its
  `"ExcludedTypes"`, its excluded single types the others. The local code (the App project, its local projects) is
  not in the catalog of the source: its types are known once it is analyzed (below, "The local code"); what it brings
  (its references) is read in its project files. The central view reports: a package in the `"Types"` (an error: they have single
  types only; fix `EditorProblemData.MakeReferenceFix` when a package of the catalog has its assembly,
  `EditorProblemData.RemoveTypesEntryFix` for a local project), a `PackageReference` to CK.AppHost (a warning, fix
  `EditorProblemData.RemoveReferenceFix`: below), a head that another head brings (an Info, never
  silent: fix `EditorProblemData.OptimizeOutFix`, the set is the same and the package then comes at the version that
  the others require), an excluded head that nothing else brings (a warning, as in the engine: fix
  `EditorProblemData.RemoveReferenceFix` removes the reference and its exclusion; `ExcludeAppPackageAsync` refuses
  it), an exclusion that matches nothing (a warning, fix `EditorProblemData.RemoveExclusionFix`), a
  type of the set that requires an excluded type (an error, fix `EditorProblemData.ExcludeFix`). Every view reports the
  sections of the configurable types (singletons, party and client features, their options) whose type is not in the
  set of their App: cut by an exclusion, or not referenced (warnings), with the fix `EditorProblemData.AddPackageFix`
  (the package is the `FixArgument`) for the latter. A deployment view has its own sets (`EditorAppSets.For`), the ones
  that the deployment build computes: from the merged configuration of the deployment (its bases included) and with
  the packages that it adds (`"Deployment": { "Apps": { "$Name": { "Packages": [...] } } }`,
  `EditorAppSet.DeploymentPackages`). There, the fix `EditorProblemData.AddPackageFix` adds the package to the
  deployment, never to the App project (`AddAppPackageAsync` with the view: its version is a `//ck-package` line of the
  script that builds the assets).
- **The packages of an App** are edited in the App project and in the central configuration, with the catalog:
  `AddAppPackageAsync` (nothing is written in the App project when the App references the package already; otherwise
  its `PackageReference` at the version of the catalog, and the heads that it brings are optimized out; its exclusions
  and its entries in the `"Types"` are removed; a package that an exclusion cuts, without being excluded itself, is
  refused: `EditorAppCandidate.CutBy` names the exclusions), `AddAppPackagesAsync` (several packages in one edit, J5:
  the ones that no other of them brings become heads, `GetAppPackagesImpactAsync` and `EditorAppPackageImpact.NewHeads`
  tell them before), `RemoveAppPackageAsync` (a head: its `PackageReference`; or the heads that bring a package, when they are all package heads),
  `AddAppTypeAsync` (a single type in the `"Types"`: an assembly qualified name, `GetAppTypeCandidatesAsync` lists
  the public types of the assemblies of the App's catalog packages with the worker), `RemoveAppTypeAsync` (an entry of the `"Types"`), `ExcludeAppPackageAsync` (a package or a single type in
  `"ExcludedTypes"`, with the types that require it when they are given) and `IncludeAgainAsync`. Their path is the App or a property in it (the path of a problem). The App project becomes a document of the solution (undo, save, change on
  disk), listed in the files of the state (`EditorSnapshot.Files`: not a view, every project loaded since the solution
  was opened or reloaded); [`ProjectFileEditor`](Editor/ProjectFileEditor.cs) edits its `PackageReference`s with the XML language of
  [CK.Xml.Transform](https://github.com/signature-opensource/CK-Transform/blob/stable/CK.Xml.Transform/README.md), like
  the `ProjectReference`s and the `.slnx` entries (the whitespace and the comments are kept, an `ItemGroup` or a `.slnx`
  folder left empty is removed). One command is one edit of the two documents. A package
  is its identifier (one package is one assembly of the same name; an unknown identifier is an error). `GetAppPackageCandidatesAsync` ranks the packages
  that can be added (`EditorAppCandidate`: the ones of a configurable singleton or real object, then by their
  requirements, the first Model packages of the catalog that its dependencies reach through the packages without
  one, in the set, partly, not);
  a package of the set opens the packages that require it (J1): by its presence or, when
  it brings features (party features, client features), once one of them is declared in the App or in the central
  `"Defaults"` (`EditorAppSets.ClosedPackages`; an opt-out feature is declared unless turned off); the requirements in
  the set that don't open a candidate make it "Unopened" (`EditorAppCandidate.ClosedBy`, below the "Satisfied" ones);
  `GetAppPackageImpactAsync` computes the set with a candidate (`EditorAppPackageImpact`), `GetExclusionImpactAsync` the
  set with an exclusion (`EditorExclusionImpact`: the assemblies and the configurable types that leave it, the
  requirements it breaks and the types that require what it excludes, found round after round until nothing breaks,
  `MaxRequirerRounds` at most; none when a round fails). The state of a view carries
  the sets (`EditorSnapshot.Apps`), with the configurable types of each one (`EditorAppSet.ConfigurableTypes`) and the
  excluded ones (`EditorAppSet.ExcludedConfigurableTypes`: by a single type entry, an excluded package, or cut). A single
  type entry excludes every type that is it (the engine's Liskov rule): the worker tells these types
  (`AppSetResult.ExcludedModelTypes`), the editor doesn't match the names.
- **The structure of the solution** is created and changed by the commands of
  [`ConfiguratorEditorService.Solution.cs`](Editor/ConfiguratorEditorService.Solution.cs). They write the files at
  once, so they need a solution without unsaved edits (the client saves them first: "Save and add"); then the solution
  is read again (the undo history restarts) and the builders check it. The impact of a rename (`GetRenameImpactAsync`,
  `GetDomainRenameImpactAsync`) is computed with unsaved edits: on the documents of the editor, what the save writes. The texts are in [`SolutionFiles`](Editor/SolutionFiles.cs), with the constants of the
  configurator (the SDK, `net10.0`).
  - `CreateSolutionAsync` writes a new solution in an empty or new folder: its `.slnx`, its `ckonf.jsonc` (the
    `"Domain"`, the optional `"GlobalDomainPrefix"`, the `"$configurator"` catalog, no AppContext yet), a
    `nuget.config` with the feeds of the profile (never a credential), `global.json`, `Directory.Build.props` and
    `.gitignore`. It runs `git init` and makes a first commit (a warning when git fails). The catalog must be opened:
    its profile gives the versions. This independent folder works outside of any stack (tests, demonstrations).
  - `CreateCKliSolutionAsync` creates the solution as a new repository of a CKli stack, through
    [`CKli`](Editor/CKli.cs) (the `ckli` tool on the PATH, 0.62.0 at least, whose `--json` output is read, never its
    display). `ckli status --json` lists the local stacks (outside of any stack) and the repositories of the default
    World of a stack; the new repository is checked first: its folder in the World (not in a repository, not an LTS
    World), its name (the last part of its URL) that no repository of the World has. `ckli repo create` creates the
    remote repository, adds it to the World (a commit of the Stack repository, pushed later by `ckli push`) and clones
    it on the `dev/` branch of its root branch, with the common files of the stack; `ckli issue --fix` follows (an
    idempotent safety net). When CKli fails, the configurator writes nothing. It then writes only what CKli doesn't
    own: the `ckonf.jsonc`, in the `.slnx` of the stack, committed on the `dev/` branch. The projects of the Apps say
    `IsPackable` false themselves (a stack's `Directory.Build.props` is for packages); their restore uses the
    repository's `nuget.config`.
  - `AddAppContextAsync` adds an AppContext with its first App (`"$Name"`). Its folder is its name; it holds the
    `.Builder` (CK.AppBuilder, the engines that the packages of the Apps require and that nothing brings already) and
    the `.App` and `.Host` projects of each App.
  - `AddAppAsync` adds an App to an AppContext (a single `"App"` becomes the first App of `"Apps"`, keyed by its name).
    Its App project references the packages of the dialog; its Host is an `Exe` that runs `CKomposableAppHost.Run( args )`, references the App and
    the Builder, and has a `launchSettings.json` in `Development`. The Builder references the App project.
  - **The engines of a Builder follow the packages of its Apps** (`SolutionFiles.EngineChanges`): they are the smallest
    set of the engines that their Models require (`[RequiredEngine]`, and the engines that these engines require),
    the missing ones added, the others removed (the packages come from one profile: an engine that no Model requires
    is not needed). Only the engines of the catalog are touched: CK.AppBuilder and the other references stay. Adding
    an App or a package, removing an App, a head or what brings a package synchronize them, in the same edit. A
    Builder whose engines differ (edited by hand, another profile) is a warning on its AppContext, with the fix
    "SyncEngines" (`SyncBuilderEnginesAsync`). While the set of an App of the AppContext is not computed (the worker
    failed: the packages of an older profile), its engines are left as they are: these packages may also predate the
    `[RequiredEngine]` of their Models, what the catalog says of the required engines is not reliable.
  - **The versions of the packages follow the profile.** A profile anchors the identifiers that it produces
    (`PublishedProfile.ProducedPackages`); the other `PackageReference`s (third-party packages, a version that is an
    MSBuild property or a range) are never touched. The projects are the ones of the `.slnx` and the ones that a
    command loaded. When the catalog is opened, a project that references a package of the profile with another
    version is a warning on its App (an App or a Host project), on its AppContext (its Builder) or on the document,
    with the fix "AlignVersions" (`ConfiguratorEditorService.AlignPackageVersionsAsync`: one edit of the project).
  - **A tombstone is never added.** The profile says which packages it publishes to retire them
    (`PublishedProfile.Tombstones`: a project that references one fails to build) and which packages were retired
    before (`PublishedProfile.Retired`). A tombstone is never a package of a new App nor added to one, and the client
    lists it as such (`ICatalogPackageInfo.IsTombstone`, a "Tombstone" tag in the catalog page). A project that
    references a retired package is an error at the same place as the version warnings, with the reason (the
    description of the tombstone); its version is never aligned on the tombstone (neither "AlignVersions" nor
    `ChangeProfileAsync` moves it).
  - **CK.AppHost is never added to an App.** It is the package of a Host (its bootstrap, `SolutionFiles.AppHostPackage`,
    `EditorAppSets.IsHostOnly`): it is never a candidate nor added, and a `PackageReference` to it in an App project is
    a warning whose fix removes it. An App may have it through a package that brings it: CK.AppHost.Desktop and the
    other runners are App packages.
  - `ChangeProfileAsync` changes the profile of the solution: its `"$configurator"` and the versions of the packages
    that the new profile produces, in one edit (one undo; the documents must be saved).
    `GetProfileChangeImpactAsync` shows it first, without changing anything: the versions that move, and the
    packages of the current profile that the new one doesn't produce (they are not changed: each one is a problem to
    solve by hand). The engines of the Builders are then checked against the catalog of the new profile ("SyncEngines").
    A solution that names no profile receives one the same way (only the packages of the profile move). The local
    profile of the World is refused, as by `SetCatalogSourceAsync`: it is never named.
    `ConfiguratorCatalogService.ReadProfileAsync` reads a profile without opening its catalog.
  - **The profile of the solution is checked against the versions of its projects** (`ResolveProfileAsync`, after each
    command, cached by the World, the version and the references). The profile that `"$configurator"` names is used
    when it carries them: every reference to a package that it produces is at its version. Otherwise (CKli moved the
    versions: a build, a `ckli deps update`), or when it can't be read, the latest profile of the World that carries
    them is used (`CatalogSources.FindProfileAsync`): the catalog is opened on it (`CatalogVersion` of the state), and a
    warning on `"$configurator"` offers to name it (the fix "UseProfile", `SetCatalogSourceAsync`). Opening a solution
    writes nothing. When no profile carries them, the named one stays: the versions that differ from it are the
    warnings above.
    - **The candidates** are the profiles of the groups that the versions name (their branch, regular or CI: a profile
      also carries the packages of a parent branch), the alive ones the latest first, then the deprecated ones. Each
      profile file is read once per machine.
    - **The latest wins** when several carry the versions: a package keeps its version until it changes, and a change
      changes the versions of its consumers (CKli builds them), so the same versions of the referenced packages mean
      the same packages in their closure.
    - **The local build of the World** is the last candidate when the solution is in a clone of the Stack of its World
      (nothing names it in `"$configurator"`: the same file works in the Stack and out of it). CKli writes it after each
      successful build: between two publications, it carries the versions that no published profile carries. The
      catalog opens on it (`CatalogIsLocal` of the state, a "Local build" tag), the warning on `"$configurator"` says so
      without a fix: a local profile is never named (`SetCatalogSourceAsync` refuses it, "Change the profile" never
      lists it). While it is the profile of the solution, its file is read again after each command: another build is
      another version, a reload considers the publications again.
    - **The packages of the World** are the ones that the candidates produce: the third-party references are ignored. The
      check of the named profile only knows the packages that this profile produces: a reference to a package of a
      later profile, added by hand, is not detected.
  - `RemoveAppAsync` (not the only App of its AppContext) and `RemoveAppContextAsync` (with its entries in the
    deployments) delete the projects, the `.slnx` entries and the references. They need a git repository and commit
    the changes first when there are any, so that a removal can be undone with git. In a repository of a CKli World (in
    a stack, with the root branch `stable`), this commit is made on a `dev/` (or `fix/`) branch only.
  - `RenameAsync` renames an AppContext (its Builder, and its "RootPath" folder when it is named after it and holds
    no other AppContext) or an App (its `.App` and `.Host` projects, named `{RelativeDomain}.{party}`; a project of
    its own `"AppProject"`/`"HostProject"` is kept): the folders and the project files move, the `.slnx`, the
    `ProjectReference`s of the projects of the solution and the launch profile of the host follow, the build outputs
    (`obj` and `bin`: the old assemblies would stay next to the new ones, and a Builder loads its folder) and the party
    manifest of the host (`#Dev/Parties`) are deleted. The documents (the central configuration
    and the deployments) are edited with the JSON language (`RenameJsonProperty`, `ReplaceJsonStrings`): the key of
    the AppContext or of the App, its `"RootPath"`, the AppContexts that a deployment deploys, and the keys and values
    that name a renamed party (`"$Front"`), and the remotes that are a renamed App keyed by its remote key (`"Front"`, a
    fleet `"Front-{Name}"`: `EditorPartyData.RemotePaths` in the view of each document). The single App of an AppContext, named after it, is renamed with it (its
    party too). Like a removal, it commits the changes first; a move that fails (a file held by a process) reverts the
    moves done. `GetRenameImpactAsync` computes the same plan without doing it: the dialog shows it.
  - `RenameDomainAsync` renames the domain of the solution: its `"Domain"` and `"GlobalDomainPrefix"` (removed when
    there is none). When the prefix of the projects of the Apps (`RelativeDomain`) changes, their `.App` and `.Host`
    projects move with their references, as `RenameAsync` moves the projects of an App; the AppContexts and their
    Builders don't move. The full name of every party changes with the domain (`EditorRenameImpact.FullNameChanges`)
    and their development state (`#Dev/Store/#Dev/{domain}`) is left as is. A deployment folder whose domain would be
    the new one is an error. `GetDomainRenameImpactAsync` computes the plan without doing it.
  - `OpenItemAsync` opens an item of the solution with the operating system (the shell on Windows, `open` or
    `xdg-open` elsewhere): only the items that it resolves itself (the folder of the solution, the file of the view,
    the folders and the project files of the Builders, Apps and Hosts, the source file of a type of the local code or
    of its configuration model: the one of its analysis, a file of the folder of the solution only), never a path sent
    by the client.
- **The secrets** are handles that the configuration writes (`{ "$SECRET": "<name>" }`, `"(auto)"` for the automatic
  name). The annotations of a handle (`EditorAnnotations`) give the name that the builders resolve (`SecretName`; for
  `"(auto)"`, `SecretIsAuto` and the environment, the domain and the path: `EditorAnnotations.SecretScope`, "Dev" and the
  central "Domain" in the central view, the environment and the domain of a deployment in its view) and, in the central
  view, its development default (`SecretDevDefault`: the one of the handle, or the one of the code) and the one of the
  code (`SecretCodeDevDefault`: its template expanded, even when the handle overrides it) and its status (`SecretStatus`: whether the code lets it be missing comes from the catalog,
  `SecretDeclaration.IsOptional`).
- **The development secrets** (`#Dev/Secrets.json`) are a document of the solution (not a view: in the files of the
  state once a command changed them): `SetDevSecretAsync` and `RemoveDevSecretAsync` edit a value by its name (one undo
  step each), `GetDevSecretAsync` gives it (the state never does: `DevSecrets` is the sorted list of the names, in the
  central view).
- **The locks** are edited in the central configuration: `LockPropertyAsync` writes an entry of the `"$LOCK"` of the App
  or of the configurable real object that contains the property (its path relative to it as the pattern), at a level
  that `EditorAnnotations.LockLevels` gives: a lock lowers the level of a value, never raises it, so only the levels
  below its capability (a value is "Init" by default, a section may hold "Run" values), never "Run" (a `"$LOCK"` entry
  at "Run" is a warning of the checker: it restricts nothing), below the level of a lock that it can't change, and not
  the level of its own entry; `UnlockPropertyAsync` removes the literal pattern that names it (and the `"$LOCK"` that
  becomes empty).
  [`EditorAnnotations`](Editor/EditorAnnotations.cs) gives each property of a view its lock (the lowest level of the
  `"$LOCK"` patterns that cover it, a `"$LOCK"` of `Defaults:App` or of the `Defaults` of an App applying like the build
  applies it, and the `[ConfigurationLock]` of the types of the catalog, placed on the anchors by
  [`EditorAnchors`](Editor/EditorAnchors.cs) like the values per deployment), its capability (`[ConfigurationLevel]`;
  "Init" by default for a value of a configurable type, unknown for a section) and its secret (the name of a handle, and whether the development secrets have it). A literal pattern that names no
  property (the build burns its absence) is a property of kind "Absent" at its path, so that the lock is visible.
- **A modeled section** (a configurable type that has a configuration model: its JSON Schema in the catalog) is checked
  against its schema by [`SchemaChecker`](Editor/SchemaChecker.cs): an unknown key is an error (the model is closed), and
  so are a value where a model is expected (an entry, a nested model: its section, `true` or `false`), a value of the
  wrong type, outside its `enum`, a time span, a uuid or an uri that doesn't parse, a value that only the build writes
  (`[ConfigurationBuildOutput]`, `x-ck-buildOutput`: its fix removes it), and a missing
  required key (a valid time span whose days are implicit, `"24:00:00"` is 24 days, is a warning with its fix), looked up along the levels of the section ([`EditorLevels`](Editor/EditorLevels.cs): the party, the
  `Defaults` above it, the central `Defaults:App`; not in a `Defaults` section: the defaults are partial). The names of
  the options of its owner are reserved keys. What only code checks (the model's `Validate`) is the builders'.
  [`EditorDefaults`](Editor/EditorDefaults.cs) gives the values that the absent keys of a modeled section take from a
  `Defaults` level (key by key, as the reader of the models), for the forms. `GetLevelItemsAsync`
  ([`EditorLevelItems`](Editor/EditorLevelItems.cs)) gives the items of a level: the configurable types of its kind in
  the set of the App or excluded from it (a party: the features of its side), with their state and where it comes from
  (written there, the nearest of its levels, `EditorLevels`: a `Defaults` above, the central `Defaults:App`; the type;
  or, for an option enabled by default, a requirement that is off: the checker's rule,
  `ConfigurationChecker.DisabledOptions`, the cascade that it reports as an "Info"), then the ones that another package
  brings (state "Package"). `GetPlugImpactAsync`
  ([`EditorPlugImpact`](Editor/EditorPlugImpact.cs)) gives what plugging or unplugging an item changes, since the run
  time never unplugs a feature whose requirement is missing (its party fails): unplugging unplugs the items that lose a
  requirement, plugging plugs the requirements that a single available item satisfies (or the chosen one), transitively;
  the other requirements are to be chosen. A local party and its clients are one scope (a client feature can require a
  party feature of its party). `SetValuesAsync` applies the edits in one undo step. `SetValueAsync` with `createPath`
  writes a key with the missing objects of its path (a section that is `true` becomes an object). An edit never leaves
  an AppContext without App, in the central configuration or in the merged view of a deployment: it is refused (an App
  is removed with its projects, `RemoveAppAsync`, the last one with its AppContext; a deployment that doesn't deploy an
  AppContext leaves it out of its `"Deployment": { "AppContexts": [ ... ] }`). An AppContext without App before the edit
  (a file edited by hand) is the checker's error, and any edit can fix it.
- **The CKonf plugins of the profile analyze the sections** ([`EditorPluginReports`](Editor/EditorPluginReports.cs), KP4):
  at each edit, once the sets of the Apps are computed, the editor asks the worker of the catalog for the models that
  its plugins analyze (`CatalogWorkerServer.GetPluginsAsync`, once per opened catalog), then, for each App of the central
  view, the analysis of its sections of these models (`AnalyzeAsync`: the section, its model and its owner, the nearest
  section above it that has a model; `ConfigurationChecker.SectionModels` gives the models of the sections, the checker's
  walk). The worker configures the App as its build does (the projection of the central configuration, the
  contributors) and runs the analyzers of CK.CKonf. A request already answered is not sent again. The problems of the
  plugins are the ones of the layer "Plugin": on the deepest property of the view (an entry of a list: its list, with
  "RemoveEntry" and the entry), their fixes "AddEntry" (an entry added to a list of type names) and "SetValue" (a JSON
  value written at the path). Their entries and their previews are the state (`EditorSnapshot.SectionReports`,
  `IEditorState.SectionReports`): the frontier editor shows them. An App that the plugins skip (a contributor fails, or
  the profile predates the plugins) has an Info that says why. The central view only: a deployment changes no compile
  time choice. An App whose AppContext has a running worker of its local code (below) is analyzed by it, with its
  local code (`AnalyzeRequest.LocalAssemblies`: a local command in a frontier is known); the worker of the catalog
  analyzes it when that worker has no plugins or doesn't load them, with an Info on the AppContext that says why (the
  versions of the solution that are not the ones of the profile: the fixes "SyncEngines" and "AlignVersions"). Without a
  worker of the local code (the solution is opened, not checked yet), the entries of the local assemblies are not judged
  (the worker of the catalog doesn't know them): no error, an Info on the App lists them, and the frontier editor shows
  what the last analysis of the local code says of them.
- **Once saved, the Builders check the configuration** ([`SolutionCheckRunner`](Editor/SolutionCheckRunner.cs)): the
  Builder of each of the `"AppContexts"` (`{RootPath}/{Name}.Builder`) is restored, built without running it
  (`-p:CKAppBuilderRunAfterBuild=false`) and run with `--check <file>` (CK.AppBuilder: the run stops before the engine),
  two at a time. A Builder whose CK.AppBuilder package doesn't have the check is neither built nor run (its build would
  run the whole Builder). Their warnings and errors are the problems of the "Build" layer: on the property that starts
  their message when it is found, otherwise on their AppContext; the ones about a deployment are in its view.
- **The local code** ([`EditorLocalCode`](Editor/EditorLocalCode.cs)): after the build of a Builder, the check analyzes
  the local code of the Apps of its AppContext (`EditorAppSet.LocalProjects`), as the Builder sees it
  (`CatalogWorker.StartLocalServerAsync`: a worker project per AppContext that references its Builder and the packages
  of the CKonf plugins of the profile, with the analyzer of the opened catalog; built without the plugins when it
  doesn't build with them). The worker keeps running after the check: it hosts the plugins with the local code
  (`EditorLocalCode.FindServer`). The next check keeps it when the local code didn't change (the MVIDs of the outputs
  of the Builder) and starts it again otherwise; closing the solution stops it. Its analysis is kept in the cache of the configurator, one file per AppContext
  (`local/{solution}-{hash}/{AppContext}.v{Format}.json` under `ConfiguratorCatalogService.Cache`), read when the
  solution is opened; a failed analysis keeps the last one. The catalog of the solution is the one of its source with
  the local code (`Catalog.WithLocalCode`: a local assembly is a pseudo package, `PackageAnalysis.IsLocal`), so its
  types are typed everywhere (a section such as the sample's `"Demo"`: its form, its secrets, its values per
  deployment, its documentation; its commands). A type of the local code is in the set of its App only: written in
  another App, it is a warning (no package can bring it); an entry of `"ExcludedTypes"` excludes it. An App whose local
  code is not analyzed yet (or whose last analysis failed) has an Info (a warning when it has no analysis at all). The
  configurable types of the local code are in the state (`EditorSnapshot.Catalog`, `IEditorState.LocalTypes`), with
  their local source files (`TypeAnalysis.SourcePath`), that `OpenItemAsync` opens. A local assembly replaces the
  package of the source that has its name (the configurator's own solution builds the CK.Configurator package of its
  profile).
- The commands are serialized.
