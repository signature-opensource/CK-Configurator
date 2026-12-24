# CK.Configurator.Catalog.Worker

The analyzer of the catalog: it runs in the worker of a source (see [CK.Configurator.Catalog](../CK.Configurator.Catalog/README.md)),
whose generated `Program.cs` is `return CK.Configurator.Catalog.Worker.WorkerProgram.Run( args );`.

`WorkerProgram.Run` loads every assembly of the worker's base directory with the TypeCache (`AssemblyCache.Run`, the
discover mode on `AppContext.BaseDirectory`; the assemblies are opened in parallel first: an antivirus scans a new file
when it is first opened, and the first launch after a build waited for 400 scans in a row, 17 s instead of 5 s), maps each requested package to its runtime assemblies
(`WorkerProgram.ReadPackageAssemblies` reads the `project.assets.json`) and saves the `PackageAnalysis` of each one in
the `CatalogCache`. One package is one assembly: the worker analyzes the assembly named as the package and ignores the
others; a package without it (a tombstone, a meta package) is saved without an assembly.

The role of an assembly is its `AssemblyKind` (engine, model, model definer, or basic). Only the types of a model are
analyzed: its type set when the assembly cache computed it, its exported types otherwise. The assembly attributes are
read on every assembly: an engine declares the structure it reads.

The attributes of CK.ResourceSpace.Abstractions (the configurable types, the `[Configuration...]` attributes, the
topology) are read as known types. The attributes and interfaces of the packages that the analyzer doesn't reference
are read by their full name: `CK.Core.CentralConfigurationKeyAttribute` (an older profile doesn't have it), `CK.AppIdentity.IPartyComponentOption<TOwner>`, `CK.AppIdentity.PartyClientFactAttribute`, `CK.TypeScript.TypeScriptPackageAttribute`
(and its specializations), `CK.Cris.IAbstractCommand`, `CK.Cris.ICommandPart`, `CK.Cris.InternalAttribute` and
`CK.Cris.PrivateAttribute`.

The source file of a type and of its configuration model comes from the PDB of its assembly (embedded, or the `.pdb`
file next to it): `SourceLocator` reads the documents of the type (those of its methods, the `TypeDefinitionDocuments`
of a type without method bodies; the one named after the type for a partial type) and maps them with the SourceLink
of the PDB. The analysis keeps this raw URL; `SourceFileUrl` (CK.Configurator.Catalog) derives the page of the file on
GitHub, GitLab or Gitea, at the tag of the package version (`v{Version}`) or at the commit. A type of the local code
also keeps the local path of the document when the PDB names a full path (a deterministic build names `/_/...`): the
editor opens it.

The packages of the analyzer (`CatalogWorker.IsAnalyzerPackage`: CK.Configurator.Catalog, its worker and the reader of
the configuration models, CK.ConfigurationReader) are never referenced at the version of the profile: the worker runs its
own code, and analyzes its own assemblies for them. The reader runs on the CK.Abstractions of the profile: it reads by
name what an older one doesn't have (`[ConfigurationDevDefault]`). So do the spaces: a space kind is an interface that
extends `CK.Core.ISpaceKindAttribute` and only space kinds (found by name), and the `Space` of a client feature is read
by reflection (`PartyClientFeatureAttribute.Space`).

The secrets of a model (`TypeAnalysis.Secrets`) come from `ConfigurationModelDescription.GetSecrets`: their path, whether
the code lets them be missing (a nullable property) and the template of their development default.

With `--serve` (`CatalogWorker.Arguments.Serve`), `WorkerProgram.Run` loads the assemblies once and answers the
`WorkerRequest` lines of its standard input (its logs go to its standard error) until the input is closed. A
`ClosureRequest` runs `ResPackageClosure.Compute` (CK.ResourceSpace) on the concrete resource groups of the models of
the requested packages (an abstraction is never a candidate). An `AppSetRequest` runs `PackageSelection.Compute`
(CK.TypeCache) on the Model assemblies of the references, then excludes the single types from the types of the kept
assemblies (`TypeExclusion` of CK.Engine.Configuration) and reads the requirements of the kept types
(`ICachedType.AlsoRegisterTypes`, the `Requires` of `ResPackageRelationReader`). A `PublicTypesRequest` lists the
exported types of the assemblies of the requested packages. In the worker of the local code of an AppContext, a
`LocalRequest` analyzes its local assemblies and writes their `LocalCodeAnalysis` (with the MVID of each one) in the
requested file.

The worker hosts the **CKonf plugins** of the profile ([`WorkerPlugins`](WorkerPlugins.cs), KP4): the CK.CKonf host
(`CKonfHost.Create` on the assemblies of the worker: the `XXX.CKonf` assemblies of the profile's packages) and the
contributors of the build (`AppBuilderContributors.FindTypes` of CK.AppBuilder). A profile whose packages predate
CK.CKonf has no plugins: `PluginsRequest` says why. An `AnalyzeRequest` configures the App as its build does:
the projection of the central configuration (`CentralConfiguration.Project` of CK.Engine.Configuration, with new
contributors), its BinPath (the Model assemblies of its references, without the engines and the plugins, its
`ExcludedPackages`, its `ExcludedTypes` and its `Types`: its configurable types, cached by the engine configuration),
then the contributors (`AppBuilderContributors.Run`). The App is created by the host (`CKonfHost.CreateApp`, that keeps
its types per engine configuration) and the analyzers of the model of each requested section run on it: a section of the
App, or a configurable real object of its AppContext when its types have it. The value of a section is the effective one,
as the application reads it: its `Levels` (the "Defaults" above it) complete it (`ConfigurationEffectiveSection` of
CK.ConfigurationReader). The errors of
the configuration skip the App (`AnalyzeResult.Skipped`): they are not the problems of a section; a load error (the
packages don't load together) is `AnalyzeResult.IsLoadError`, another worker may analyze the App. `PluginsResult.Packages`
gives the packages of the plugins with their versions. The worker of the local code of an AppContext hosts the plugins
too: the `AnalyzeRequest.LocalAssemblies` of the App are in its BinPath (in the worker of the catalog, the local code is
unknown to the plugins). The worker doesn't project the sections of the configurable real objects (the
`ConfigurableTypeSections` of the build): they are at the root of the AppContext, outside every App, and the editor
sends only the sections of an App. No plugin analyzes a real object today.
