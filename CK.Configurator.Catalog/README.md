# CK.Configurator.Catalog

The catalog of what can be configured: for a source (one published profile of a World and its NuGet feeds), what each
package declares that a configuration uses. It is the foundation of the configurator, the application that edits a
Unified Configuration: the catalog tells it which configurable types exist, what they configure and how they relate.

## The source

A `CatalogSource` is a `PublishedProfile` (CK.Packaging.Abstractions: one version of each package produced by a
World) with the profiles of its upstream Worlds (a `ProfileChain`, see [The upstream profiles](#the-upstream-profiles)),
and the `PublishedFeed`s from which their packages are restored: the feeds of the profiles (`ProfileChain.Feeds`),
unless others are given (a profile that predates them has none). The secrets of a feed are never in the source: NuGet finds them where it
always does (the user's NuGet configuration, the environment); the public read credentials (not secrets) are written in
the nuget.config of the worker.

### The World of a source

A `CatalogWorld` is where the profiles are published: a Stack and, for a Long Term Support World, its LTS name.
`CatalogWorld.Parse` reads:

| World | Its `Published` folder |
|---|---|
| `https://github.com/signature-opensource/CK-Stack` (the default World) | `Published/` of the `main` branch |
| `https://github.com/signature-opensource/CK-Stack/tree/main/@net8` (the `CK@net8` LTS World) | `@net8/Published/` of the `main` branch |
| a local folder (the clone of a Stack), or its `@net8` sub folder | `Published/`, `@net8/Published/` |

`CatalogWorld.GetLocation` gives the raw content URL (GitHub) or the file path (local) of a file of that folder.

### Reading a World

`CatalogSources` reads the `Published` folder of a World:

- `CatalogSources.GetWorldsAsync`: the Worlds of the Stack of a World, its default World first, then the LTS Worlds that
  the index of the default World names (`PublishedIndex.LTSWorlds`); `CatalogWorld.DefaultWorld` and
  `CatalogWorld.GetWorld( ltsName )` move between them;
- `CatalogSources.ReadIndexAsync`: its `index.json`, read each time (it changes with every publication);
- `CatalogSources.ReadProfileAsync`: a profile, read once and kept (in memory, and as a file under the cache folder
  given to the constructor for a remote World). A profile never changes, except its deprecation, which is read from the
  index (when the published files are rewritten anyway, the folder given changes: see
  `ConfiguratorCatalogService.ProfilesFolderName`). The file of a profile published before the `TimeVersion` is found by its legacy name
  (`PublishedProfile.GetLegacyProfilePath`);
- `CatalogSources.GetBranchesAsync`: the branches ("stable", "alpha"... "explo/{name}"), each with its latest profile
  (a `CatalogBranch`), the stable line first;
- `CatalogSources.GetProfilesAsync`: the profiles of a branch, its regular and CI builds together, the latest first
  (a `CatalogProfileEntry`: its version, whether it is deprecated, whether it has feeds);
- `CatalogSources.FindProfileAsync`: the latest profile that carries the versions of a solution (its `PackageReference`s):
  it produces every referenced package of the World at its referenced version (`PublishedProfile.Carries`, shared with
  CKli in CK.Packaging.Abstractions). The candidates are the ones of the index (`PublishedIndex.GetCandidates`: the
  groups that the versions name, as a profile carries the packages of a parent branch too), the alive ones first; the
  packages of the World are the ones they produce, the third-party references are ignored. The local profile, when
  one is given, is the last candidate (and the only one when the index can't be read);
- `CatalogSources.ReadLocalProfileAsync`: the local profile of a World for a solution folder, the World as CKli last
  built it on this machine (`$Local/LocalProfile.json`, written after each successful build). The folder must be in a
  clone of the Stack of the World (`CatalogSources.GetLocalProfilePath`: the Stack repository found above the folder is
  the World's folder for a local World, or has its URL as "origin" for a GitHub one). It changes with each build: it is
  read each time, never kept. The latest wins: the same versions of the referenced packages mean the same packages in their closure (a
  change of a package changes the versions of its consumers).

The deprecated profiles are left out unless asked for. A profile without feeds (published before the profiles carried
them, or that can't be read) is listed: a catalog can't be opened on it unless feeds are given.

`CatalogSources.ResolveAsync` obtains the source of a profile of a World, given its version (the branch and the CI build
are in the version).

`CatalogSource.CatalogPackages` are the packages produced by the profiles of the source that the catalog considers.
`CatalogSource.IsCatalogPackage` excludes the test packages (`CK.Testing.*`, `*.Tests`), `CK.AppBuilder` and
`CK.Configurator.Catalog.Worker`.

### The upstream profiles

A World that consumes the packages of another one (a downstream World on CK) records, in each profile, the profile of
each upstream World it was aligned on (`PublishedProfile.Upstreams`). The packages of a solution on the downstream
World are the ones of its profile and the ones of these upstream profiles: `CatalogSources.ResolveChainAsync` follows
them (the upstream profiles, then theirs, the closest first) into a `ProfileChain`:

- an upstream World is read from its `UpstreamProfile.StackUrl` (a GitHub Stack, or a local folder for a `file:` URL)
  and its `UpstreamProfile.World`;
- the recorded version is used. A profile that a fix deprecated since is replaced by the alive profile that superseded
  it: the same date and branch, a greater clash number, the same packages, the fixed ones in a greater version of the
  same Major.Minor. When the index of the upstream World can't be read (offline), the recorded version is used, with a
  warning;
- a World reached at two versions (two upstream Worlds aligned on different profiles of a third one) or a package
  produced by two profiles is an error: no winner is picked;
- a profile without upstreams (it predates them, or its World has no reference) is a chain of one profile: nothing is
  inferred.

The chain answers what a profile answers: `ProfileChain.ProducedPackages` (all the profiles), `ProfileChain.IsTombstone`
and `ProfileChain.TryGetRetired` (the profile that produces the package, otherwise the first one that retired it),
`ProfileChain.Carries` (the versions of a solution). `ProfileChain.GetProducer` gives the profile of a package.

The catalog of a downstream World therefore has every package of its upstream Worlds (not only the ones it consumes),
in the versions of the profiles it was aligned on, and is analyzed by the worker of the upstream World that produces
it (`CatalogSource.Worker`: CK's). `CatalogSources.FindProfileAsync` keeps a candidate only when its chain carries the
versions of the references to the upstream packages too.

## The analysis of a package

A `PackageAnalysis` is what a package version declares, nothing more:

| Level | Content |
|---|---|
| `PackageAnalysis` | `PackageId`, `Version`, its `Assembly` (one package is one assembly: the runtime assembly named as the package, null when it has none; `Types` and `IsModel` read it), its `Readme` (the file that the `<readme>` of its nuspec names, its root `Package.md` without one), its `Description` (the `<description>` of its nuspec), its direct `Dependencies` (the dependencies of the package in the `project.assets.json` of the worker). |
| `AssemblyAnalysis` | `Name`, `Role` (`Basic`, `Model`, `ModelDefiner`, `Engine`), `RequiredEngines`, `Types` (the types of a model that declare something), and what any assembly (an engine included) declares: `PerDeployment` (`[assembly: ConfigurationPerDeployment( "Kind:Path" )]`, a property of the anchors of a kind), `CentralKeys` (`[assembly: CentralConfigurationKey]`: the root keys of the central configuration that its engine reads, with their values per deployment) and `HostSections` (`[assembly: ConfigurationHostSection( "Logging" )]`: the root keys of an App that the host reads, each with its external `SchemaUri` or the `Model` and `Schema` of `ConfigurationHostSection<TModel>`). |
| `TypeAnalysis` | `FullName` (the name by which the ResourceSpace identifies a package), `CSharpName`, `ResourceGroup` (`None`, `Group`, `Package`), `Kinds` (what makes it a CKomposable Type, a type of interest of the configurator that the engine handles: `CKomposableKinds` flags `RealObject`, `AutoService` (a service interface or a class that implements one), `Poco` (an `IPoco` interface), `ResourceGroup`, `ConfigurationModel` (an `IConfigurationModel` class); a type that declares nothing else is in the analysis for them, the definers are not analyzed), `Configurable` (`IConfigurableTypeAttribute`: its kind, name and `OptOut`; for a client feature, its `Space`: the space kind of `PartyClientFeatureAttribute.Space` and the ones that it extends; the type that declares a configurable real object is one, of kind "ConfigurableRealObject", without activation), `RealObject` (the name of a configurable real object, inherited by its specializations: `Catalog.FindRealObject` gives the type that declares it, `Catalog.FindRealObjectSpecializations` the others), `Singleton` (the name of a configurable singleton, read on the base that declares it: the declaring type is a configurable type of kind "ConfigurableSingleton", without activation), `Locks` (`[ConfigurationLock]`), `Secrets` and `PerDeployment` (the `ConfigurationSecretValue` and `[ConfigurationPerDeployment]` properties of the model of a party or client component, placed as the kind-and-path form of `[ConfigurationPerDeployment]` on the type: `"Party:Urls"`; of the model of a configurable singleton or real object, relative to its section, found by its name: `"Singleton:Remotes:*:Address"`, `"RealObject:DefaultDatabaseConnectionString"`), `PropertyLevels` (the `[Compile]`, `[Init]`, `[Run]` attributes), `Relations` (the topology attributes as declared: `[Requires]`, `[RequiredBy]`, `[Children]`, `[Groups]`, `[Package]`, their `[Optional...]` forms, `IResourceGroupTopologyAttribute`), `OptionOwners` (the owners of an option of any level: `IConfigurableOption<TOwner>`, a relation that the engine of the level adds), `Abstractions` (the party component abstractions that it implements: its interfaces that extend `CK.AppIdentity.IPartyComponentAbstraction`, as the engine of CK.AppIdentity finds them; a party component can require one), `Facts` (`[PartyClientFact]`), `TypeScriptPackage` (`[TypeScriptPackage]` and its specializations), `Spaces` (the space kinds of its own attributes, with the ones that they extend: CK.Abstractions' `ISpaceKindAttribute`; `Catalog.GetCoveringFeatures` gives the client features whose space covers them, the least first), `Command` (a command interface, abstract or not: its direct bases, its own `[Internal]`/`[Private]`, its `[ExternalName]`), `Summary` and `Remarks` (its Xml documentation in Markdown: CK.CodeGen's `XmlDocumentationReader` and `DocumentationTextBuilder`), `ConfigurationModel` and `ConfigurationSchema` (the one model of the type, designated by its constructor, by its base type for a feature driver: each key with its level, `"x-ck-level"`), `SourceUrl` and `ConfigurationModelSourceUrl` (the raw URLs of the source files, from the SourceLink of the PDB: `SourceFileUrl` derives their pages), `SourcePath` and `ConfigurationModelSourcePath` (for a type of the local code only: the local paths of the source files, that the PDB of a non deterministic build names). |

What depends on the other packages that are present is not in an analysis: the closures of the relations and the
command families are computed from the analyses of a catalog.

`CatalogJson` writes and reads an analysis (System.Text.Json, source generated; the null values and the empty lists
are not written).

## The cache

A `CatalogCache` keeps the analyses as flat files, one immutable file per package version and per
`PackageAnalysis.Format`: `packages/<package id>/<version>.v<format>.json` (lower case) under its root
(`CatalogCache.DefaultRoot` is `CK-Configurator/Catalog` in the local application data folder). The analysis of a
package version doesn't depend on the source that lists it: the cache is shared by all the sources.

## The worker

`CatalogWorker.AnalyzeAsync` analyzes the packages of a source that are not in the cache. The analysis loads the
types of the packages (the TypeCache of the engine loads the assemblies of its base directory, and the configurator
runs the code of the engines), so it runs in a process whose folder holds exactly the packages of the source: the
**worker**, a generated project in a folder per source. The analyzer runs with the packages of the profile: when they
predate a type or a member that it uses, the worker exits with `CatalogWorker.TooOldExitCode` and `AnalyzeAsync` raises
a `CatalogProfileTooOldException` ("The profile '...' is too old for this configurator"): the configurator shows it.
A published profile that has its own worker is analyzed by it (built with its packages).

- `CatalogWorker.WriteProject` writes `CatalogWorker.csproj` (an executable that references the catalog packages of
  the source, at their exact versions, without their build files, and the analyzer), `Program.cs`, a `nuget.config`
  with the feeds of the source (and an empty package source mapping: the mappings of the parent folders and of the user
  don't apply) and empty `Directory.Build.props`/`.targets` (nothing above the folder is imported). The documentation
  files of the packages are copied next to their assemblies (`CopyDocumentationFilesFromPackages`).
- The project is built (`dotnet build -c Release`) and run with the `CatalogWorker.Arguments`: the
  `project.assets.json` of the build (it maps a package to its assemblies), the root of the cache and the packages to
  analyze.
- The analyzer is the [CK.Configurator.Catalog.Worker](../CK.Configurator.Catalog.Worker/README.md) package
  (`AnalyzerReference.FromPackage`: the one of the profiles of the source, `CatalogSource.Worker`, or the one of the configurator) or
  its project (`AnalyzerReference.FromProject`: a development build, the tests). An analyzer writes the analyses of
  its own `PackageAnalysis.Format`: `CatalogCache.HasOtherFormat` detects the ones of another analyzer, and
  `CatalogCache.SetIncompatibleWorker` remembers a worker version that writes another format.

One source, one worker process: another source is another worker, nothing is unloaded.

The methods of `CatalogWorker` take an optional `onStep` callback: the steps that take time (`CatalogWorkerStep`:
`Building` the project, `Loading` the packages in the worker server, `Analyzing`), shown to the user while they wait.

### The worker of the local code

`CatalogWorker.StartLocalServerAsync` starts the worker of the local code of the Apps of an AppContext of a solution
(the assemblies of its projects: they have no version, they are not in the cache). Its worker is a generated project per
AppContext (`CatalogWorker.WriteLocalProject`) that references the Builder of the AppContext (its App projects, with the
NuGet unification of the build, never the Apps of another AppContext, and its engines: the App builder contributors),
the packages of the CKonf plugins of the profile at the profile's versions (`PluginsResult.Packages`) and the analyzer;
its `nuget.config` has the package sources of the solution (`CatalogWorker.ReadSolutionSources`: the nuget.config files
of its folder and of its parents, up to a `<clear />`) and the feeds of the source. It is built in Debug (the projects
are the ones of the check's build of the Builder) and runs as a server (below): the returned `LocalWorkerServer`
analyzes its local assemblies (`LocalWorkerServer.AnalyzeAsync`, a `LocalRequest`: a `LocalCodeAnalysis`, the
`AssemblyAnalysis` of each assembly with its MVID, and the date; the previous analysis when the MVIDs are its ones) and
its `Server` hosts the plugins with the local code (`AnalyzeRequest.LocalAssemblies`). A running worker given to
`StartLocalServerAsync` is kept when its generated project is the same and its local assemblies are the ones of the
Debug outputs of the referenced projects (their MVIDs); it is otherwise stopped (it locks its assemblies) before the
build. `CatalogWorker.AnalyzeLocalAsync` starts it, analyzes once and stops it. `CatalogJson.WriteLocal` and
`CatalogJson.ReadLocal` write and read an analysis.

### The worker as a server

`CatalogWorker.StartServerAsync` builds the worker of a source (when needed) and starts it as a server
(`CatalogWorker.Arguments.Serve`): the packages are loaded once and the rules run on their real types. It returns once
the worker is ready (`CatalogWorkerServer.WaitReadyAsync`: its "Ready." log). The project is not built again when its
generated files are the ones of its last successful build and its outputs are there (the hash of the generated files
is in `obj/ck-worker-build.stamp`, `CatalogWorker.BuildStampFileName`): a no-op build costs 3 seconds. With the analyzer
as a project, the project is always built (the analyzer can change without the generated files); the analysis of
packages (`CatalogWorker.AnalyzeAsync`) always builds it too (it reads the global packages folder). The returned
`CatalogWorkerServer` sends the requests one at a time: a `WorkerRequest` is a JSON line on the standard input of the
worker, its `WorkerResponse` a JSON line on its standard output (`WorkerProtocol`); the logs of the worker are its
standard error, relayed to the monitor of the request. Disposing the server closes the input: the worker exits. This
channel is internal to the configurator's backend, it is never exposed.

| Request | Result |
|---|---|
| `ClosureRequest` (`CatalogWorkerServer.GetClosureAsync`) | The packages that a ResourceSpace keeps (`ResPackageClosure.Compute` of CK.ResourceSpace): the `Roots` (full names) are kept, every resource group of the models of the `Packages` (package identifiers) is a candidate. |
| `AppSetRequest` (`CatalogWorkerServer.GetAppSetAsync`) | The set of an App, as the engine computes it: from the Model assemblies of its `References` (package identifiers: the references of its App project and what they bring), its `ExcludedPackages` (assembly names, that are the package identifiers: `PackageSelection` of CK.TypeCache) and its `ExcludedTypes` (assembly qualified names, the Liskov exclusion). The `AppSetResult` gives the `Models` of the references, the `Kept` and `Cut` assemblies, the `UnmatchedExclusions` and `UnmatchedExcludedTypes`, the `ExcludedModelTypes` (each type of the kept assemblies that an excluded type excludes, with its entry: the editor shows the engine's rule, it doesn't apply it) and the `BrokenRequirements`: a type of the set whose `[AlsoRegisterType]` or (non optional) `[Requires]` targets an excluded type. |
| `PublicTypesRequest` (`CatalogWorkerServer.GetPublicTypesAsync`) | The public types of the assemblies of the `Packages` (package identifiers, every role of assembly), generic definitions excluded: their assembly qualified names, ordered (`PublicTypesResult.Types`). |
| `PluginsRequest` (`CatalogWorkerServer.GetPluginsAsync`) | The full names of the configuration models that the CKonf plugins of the profile analyze (`PluginsResult.Models`), or why the profile has none (`PluginsResult.Unavailable`: its packages predate CK.CKonf), and the packages of the plugins, "PackageId/Version" (`PluginsResult.Packages`). |
| `AnalyzeRequest` (`CatalogWorkerServer.AnalyzeAsync`) | The analysis of sections of an App by the CKonf plugins: the worker configures the App as its build does (its `AppSet`, its `Types`, the central configuration `Configuration` of the file `CentralFile`, the App `App` at `AppPath`) and runs the analyzers of the model of each of the `Sections` (`AnalyzedSection`: its path, its model, its owner). `AnalyzeResult.Reports` has a `SectionReport` per section (its entries, its problems with their fixes, its previews, its drawing); the section of a real object of the AppContext has no report when the types of the App don't have it, `AnalyzeResult.Skipped` says why the App is not analyzed (a contributor fails), `AnalyzeResult.IsLoadError` when its packages don't load together. In the worker of the local code, the `LocalAssemblies` of the App are in its BinPath. |
| `LocalRequest` (`CatalogWorkerServer.AnalyzeLocalAsync`) | The worker of the local code only: the `LocalCodeAnalysis` of the `Assemblies`, written in the `Output` file. |

A request that logs an error answers its errors (`WorkerResponse.Errors`) and no result.

## The catalog

`Catalog.Load` reads the analyses of the catalog packages of a source from the cache (they must all be there),
ignores the ones without their assembly (out of the scope of the configurator) but the tombstones of the profile (their
description says what replaces them), and indexes them in memory: `Catalog.FindType` by full name, `Catalog.FindConfigurable` by configuration name (case
insensitive), `Catalog.ConfigurableNames`. `Catalog.WithLocalCode` adds the local code of a solution: each local
assembly is a pseudo package (its identifier is the assembly name, its version `PackageAnalysis.LocalVersion`:
`PackageAnalysis.IsLocal`), after the packages of the source. A local assembly replaces the package of the source that
has its name: the solution builds that package (the configurator's own solution and the CK.Configurator package of its
profile), its Apps use the local code.

### The commands

`Catalog.Commands` (by name) and `Catalog.FindCommandByInterface` give the `CommandFamily` of the command interfaces,
computed with the rules of the Poco and Cris engines:
- the primary interface of a non abstract command interface is the single primary interface of its non abstract
  command bases, or itself when it has none (two different ones: a warning, the interface is in no family);
- the family is the primary interface and the interfaces whose primary interface it is, from any package;
- its name (`CommandFamily.Name`) is the `[ExternalName]` of the primary interface, its C# name otherwise;
- its exposure (`CommandFamily.Exposure`) is the most restrictive one declared by its interfaces and all their bases,
  the abstract ones included (a command part): `Private`, then `Internal`, then `Public`.
