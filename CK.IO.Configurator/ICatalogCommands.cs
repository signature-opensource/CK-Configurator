using CK.Core;
using CK.Cris;
using System.Collections.Generic;

namespace CK.IO.Configurator;

/// <summary>
/// The World that a command targets: a Stack and, for a Long Term Support World, its LTS name.
/// </summary>
public partial interface ICommandCatalogWorld : ICommandPart
{
    /// <summary>
    /// Gets or sets the World: the URL of the GitHub repository of its Stack ("https://github.com/signature-opensource/CK-Stack"
    /// is its default World, ".../CK-Stack/tree/main/@net8" its "@net8" LTS World) or the local folder of the clone of
    /// the Stack (its "@net8" sub folder for the LTS World).
    /// </summary>
    string World { get; set; }
}

/// <summary>
/// The catalog that a command targets: a published profile of a World (its version names its branch and its CI build).
/// The backend keeps the opened catalogs by their source.
/// </summary>
[CKTypeDefiner]
public partial interface ICommandCatalogSource : ICommandCatalogWorld
{
    /// <summary>
    /// Gets or sets the version of the profile ("2026.11.23-0.uc.0.ci.0").
    /// </summary>
    string Version { get; set; }
}

/// <summary>
/// Lists the Worlds of the Stack of a World: its default World first, then its Long Term Support Worlds (the ones that
/// the index of the default World names). Returns the Worlds as <see cref="ICommandCatalogWorld.World"/> expects them.
/// </summary>
public partial interface IGetWorldsQCommand : ICommand<IList<string>>, ICommandCatalogWorld
{
}

/// <summary>
/// Lists the branches of a World, each with its latest profile (its regular and CI builds together): the stable line
/// first, then by name.
/// </summary>
public partial interface IGetBranchesQCommand : ICommand<IList<IBranchInfo>>, ICommandCatalogWorld
{
    /// <summary>
    /// Gets or sets whether the deprecated profiles are considered (a branch whose profiles are all deprecated is
    /// listed only then).
    /// </summary>
    bool IncludeDeprecated { get; set; }
}

/// <summary>
/// A branch of a World.
/// </summary>
public partial interface IBranchInfo : IPoco
{
    /// <summary>
    /// Gets or sets the branch name: "stable" for the stable line, "alpha" to "zulu", "explo/{name}".
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets its latest profile.
    /// </summary>
    IProfileInfo Latest { get; }
}

/// <summary>
/// Lists the profiles of a branch of a World (its regular and CI builds together), the latest first.
/// </summary>
public partial interface IGetProfilesQCommand : ICommand<IList<IProfileInfo>>, ICommandCatalogWorld
{
    /// <summary>
    /// Gets or sets the branch: "stable" (or empty) for the stable line, "alpha" to "zulu", "explo/{name}".
    /// </summary>
    string Branch { get; set; }

    /// <summary>
    /// Gets or sets whether the deprecated profiles are listed.
    /// </summary>
    bool IncludeDeprecated { get; set; }
}

/// <summary>
/// A published profile of a World.
/// </summary>
public partial interface IProfileInfo : IPoco
{
    /// <summary>
    /// Gets or sets the version of the profile (the <see cref="ICommandCatalogSource.Version"/> of a catalog).
    /// </summary>
    string Version { get; set; }

    /// <summary>
    /// Gets or sets the day of the publication ("2026.11.23").
    /// </summary>
    string Date { get; set; }

    /// <summary>
    /// Gets or sets the number that tells apart the publications of the same day (0 for the first one).
    /// </summary>
    int ClashNumber { get; set; }

    /// <summary>
    /// Gets or sets whether the profile is a CI build.
    /// </summary>
    bool IsCI { get; set; }

    /// <summary>
    /// Gets or sets whether the profile is deprecated.
    /// </summary>
    bool IsDeprecated { get; set; }

    /// <summary>
    /// Gets or sets whether the profile has its feeds: a profile published before the profiles carried their feeds has
    /// none (nor has a profile that can't be read), a catalog can't be opened on it.
    /// </summary>
    bool HasFeeds { get; set; }

    /// <summary>
    /// Gets or sets the branch of the profile: "stable" for the stable line, "alpha" to "zulu", "explo/{name}" (the
    /// <see cref="IBranchInfo.Name"/> of its branch).
    /// </summary>
    string Branch { get; set; }
}

/// <summary>
/// Opens a catalog: its source is resolved, the packages that are not analyzed yet are analyzed (about a minute when
/// nothing is: the packages are restored and their types are loaded). Returns when the catalog is ready.
/// </summary>
public partial interface IOpenCatalogCommand : ICommand<ICatalogInfo>, ICommandCatalogSource
{
}

/// <summary>
/// What an opened catalog is.
/// </summary>
public partial interface ICatalogInfo : IPoco
{
    /// <summary>
    /// Gets or sets the number of packages of the catalog.
    /// </summary>
    int PackageCount { get; set; }

    /// <summary>
    /// Gets or sets the number of configurable types.
    /// </summary>
    int ConfigurableTypeCount { get; set; }

    /// <summary>
    /// Gets or sets the number of commands.
    /// </summary>
    int CommandCount { get; set; }

    /// <summary>
    /// Gets the upstream profiles of the profile, the closest first ("CK/v2026.12.18"): the profiles of the upstream
    /// Worlds it was aligned on, whose packages are in the catalog. Empty when the profile records no upstream.
    /// </summary>
    IList<string> Upstreams { get; }
}

/// <summary>
/// Lists the configurable types of a catalog: the party features and their options, the client features and their
/// options, the configurable real objects.
/// </summary>
public partial interface IGetConfigurableTypesQCommand : ICommand<IList<IConfigurableTypeInfo>>, ICommandCatalogSource
{
}

/// <summary>
/// A configurable type: the configuration names it, configures it and switches it.
/// </summary>
public partial interface IConfigurableTypeInfo : IPoco
{
    /// <summary>
    /// Gets or sets the configuration name ("HttpEndpoint").
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the kind: "PartyFeature", "PartyFeatureOption", "PartyClientFeature", "PartyClientFeatureOption",
    /// "ConfigurableRealObject" or "ConfigurableSingleton" (they have no activation: there when their type is, never
    /// <c>false</c>).
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets whether the type is opt-out: there unless the configuration turns it off (<c>"Name": false</c>).
    /// False for an opt-in type (there only when the configuration declares it: <c>true</c> or its section; a client
    /// feature always is) and for a "ConfigurableRealObject" or a "ConfigurableSingleton" (they have no activation).
    /// </summary>
    bool OptOut { get; set; }

    /// <summary>
    /// Gets the specializations of a "ConfigurableRealObject" or of a "ConfigurableSingleton" in the catalog (empty for
    /// the other kinds): their keys are valid only if the AppContext (the App for a singleton) holds them (the catalog
    /// doesn't know the type set of an App).
    /// </summary>
    IList<IConfigurableTypeSpecializationInfo> Specializations { get; }

    /// <summary>
    /// Gets or sets the full name of the type (the name of its package in the ResourceSpace, see <see cref="IGetClosureQCommand"/>).
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets the NuGet package that offers it (the assembly name of the local code, see <see cref="IsLocal"/>).
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets whether the type is the local code of an App (a project of the solution: <see cref="PackageId"/> is
    /// its assembly name). The editor state has them (<see cref="IEditorState.LocalTypes"/>), never the catalog.
    /// </summary>
    bool IsLocal { get; set; }

    /// <summary>
    /// Gets the paths of the values that each deployment must write ("Party:Urls": the kind of the parties, then the path
    /// in the section).
    /// </summary>
    IList<string> PerDeployment { get; }

    /// <summary>
    /// Gets the paths of the secrets.
    /// </summary>
    IList<string> Secrets { get; }

    /// <summary>
    /// Gets the restrictions that the type declares.
    /// </summary>
    IList<ILockInfo> Locks { get; }

    /// <summary>
    /// Gets the capabilities of its properties.
    /// </summary>
    IList<IPropertyLevelInfo> PropertyLevels { get; }

    /// <summary>
    /// Gets the full names of the components of which it is an option (empty when it is not an option).
    /// </summary>
    IList<string> OptionOwners { get; }

    /// <summary>
    /// Gets or sets the summary of the type (its Xml documentation, in Markdown).
    /// </summary>
    string? Summary { get; set; }

    /// <summary>
    /// Gets or sets the remarks of the type (its Xml documentation, in Markdown).
    /// </summary>
    string? Remarks { get; set; }

    /// <summary>
    /// Gets or sets the full name of the configuration model of the type. Null when it has none.
    /// </summary>
    string? ConfigurationModel { get; set; }

    /// <summary>
    /// Gets or sets the URL of the page of the source file of the type (at the tag of the version of its package).
    /// Null when it is unknown.
    /// </summary>
    string? SourceUrl { get; set; }

    /// <summary>
    /// Gets or sets the URL of the page of the source file of the <see cref="ConfigurationModel"/> (at the tag of the
    /// version of the package when the model comes from the same commit, at its commit otherwise). Null when it is unknown.
    /// </summary>
    string? ConfigurationModelSourceUrl { get; set; }

    /// <summary>
    /// Gets or sets the local path of the source file of a type of the local code (see <see cref="IsLocal"/>): the editor
    /// opens it (the item "TypeSource" of <see cref="IOpenSolutionItemCommand"/>). Null for a type of a package or when it
    /// is unknown (a deterministic build of its assembly).
    /// </summary>
    string? SourcePath { get; set; }

    /// <summary>
    /// Gets or sets the local path of the source file of the <see cref="ConfigurationModel"/> when it is a type of the
    /// local code (the item "ModelSource" of <see cref="IOpenSolutionItemCommand"/>). Null otherwise.
    /// </summary>
    string? ConfigurationModelSourcePath { get; set; }

    /// <summary>
    /// Gets or sets the JSON Schema of the configuration model (indented JSON text). Null when the type has no model.
    /// </summary>
    string? ConfigurationSchema { get; set; }
}

/// <summary>
/// A specialization of a configurable real object or singleton: a type of the catalog that inherits its name.
/// </summary>
public partial interface IConfigurableTypeSpecializationInfo : IPoco
{
    /// <summary>
    /// Gets or sets the full name of the specialization.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets the NuGet package that offers it.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets the keys that it adds to the keys of the type that declares the real object.
    /// </summary>
    IList<string> Keys { get; }
}

/// <summary>
/// A restriction declared by a configurable type.
/// </summary>
public partial interface ILockInfo : IPoco
{
    /// <summary>
    /// Gets or sets the path (the kind of the parties, then the path in the section of the type).
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the level: "Compile", "Init" or "Run".
    /// </summary>
    string Level { get; set; }

    /// <summary>
    /// Gets or sets the value that the restriction burns in, if any.
    /// </summary>
    string? Value { get; set; }
}

/// <summary>
/// The capability of a property of a configurable type: the highest level its code supports.
/// </summary>
public partial interface IPropertyLevelInfo : IPoco
{
    /// <summary>
    /// Gets or sets the property name.
    /// </summary>
    string Property { get; set; }

    /// <summary>
    /// Gets or sets the level: "Compile", "Init" or "Run".
    /// </summary>
    string Level { get; set; }
}

/// <summary>
/// Computes what a selection brings in: the packages that a ResourceSpace keeps from the resource groups of some NuGet
/// packages when some of them are the roots (the required references are kept, the optional ones never keep a package,
/// a reference to a single abstraction keeps its implementation). Returns their full names, ordered.
/// </summary>
public partial interface IGetClosureQCommand : ICommand<IList<string>>, ICommandCatalogSource
{
    /// <summary>
    /// Gets the full names of the roots (see <see cref="IConfigurableTypeInfo.TypeName"/>).
    /// </summary>
    IList<string> Roots { get; }

    /// <summary>
    /// Gets the NuGet packages whose resource groups are the candidates.
    /// </summary>
    IList<string> Packages { get; }
}

/// <summary>
/// Lists the commands of a catalog.
/// </summary>
public partial interface IGetCommandsQCommand : ICommand<IList<ICommandInfo>>, ICommandCatalogSource
{
}

/// <summary>
/// A command of a catalog: the family of its command interfaces.
/// </summary>
public partial interface ICommandInfo : IPoco
{
    /// <summary>
    /// Gets or sets the name of the command (its external name or the C# name of its primary interface).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets who may send it: "Public", "Internal" (inside the System) or "Private" (inside the process).
    /// </summary>
    string Exposure { get; set; }

    /// <summary>
    /// Gets or sets the full name of its primary interface.
    /// </summary>
    string PrimaryInterface { get; set; }

    /// <summary>
    /// Gets or sets the URL of the page of the source file of its primary interface (at the tag of the version of its
    /// package). Null when it is unknown.
    /// </summary>
    string? SourceUrl { get; set; }

    /// <summary>
    /// Gets the NuGet packages of its interfaces (the primary one first).
    /// </summary>
    IList<string> Packages { get; }

    /// <summary>
    /// Gets or sets the summary of its primary interface (its Xml documentation, in Markdown).
    /// </summary>
    string? Summary { get; set; }

    /// <summary>
    /// Gets or sets the remarks of its primary interface (its Xml documentation, in Markdown).
    /// </summary>
    string? Remarks { get; set; }
}

/// <summary>
/// Lists the packages of a catalog, ordered by identifier.
/// </summary>
public partial interface IGetPackagesQCommand : ICommand<IList<ICatalogPackageInfo>>, ICommandCatalogSource
{
}

/// <summary>
/// A package of a catalog in the list of its packages (its readme is read by <see cref="IGetPackageQCommand"/>).
/// </summary>
public partial interface ICatalogPackageInfo : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets the package version.
    /// </summary>
    string Version { get; set; }

    /// <summary>
    /// Gets or sets its description (the description of its nuspec). Null when it has none.
    /// </summary>
    string? Description { get; set; }

    /// <summary>
    /// Gets or sets whether it has a readme.
    /// </summary>
    bool HasReadme { get; set; }

    /// <summary>
    /// Gets or sets whether it is a tombstone: the profile publishes it to retire it (a project that references it fails
    /// to build, its description says what replaces it). It is never offered to an App.
    /// </summary>
    bool IsTombstone { get; set; }

    /// <summary>
    /// Gets or sets the upstream World that produces it ("CK", see <see cref="ICatalogInfo.Upstreams"/>). Null for a
    /// package of the World of the profile.
    /// </summary>
    string? World { get; set; }

    /// <summary>
    /// Gets its direct dependencies, ordered by identifier.
    /// </summary>
    IList<IPackageDependencyInfo> Dependencies { get; }

    /// <summary>
    /// Gets the full names of its configurable types (see <see cref="IConfigurableTypeInfo.TypeName"/>).
    /// </summary>
    IList<string> ConfigurableTypes { get; }

    /// <summary>
    /// Gets or sets the number of its CKomposable Types: the types of interest of the configurator (real objects, auto
    /// services, Pocos, resource groups and configuration models).
    /// </summary>
    int CKomposableTypeCount { get; set; }

    /// <summary>
    /// Gets the names of the commands that have an interface in it (see <see cref="ICommandInfo.Name"/>).
    /// </summary>
    IList<string> Commands { get; }

    /// <summary>
    /// Gets the spaces of its types (DS4), each one named by the least client feature that covers it ("TypeScript",
    /// "NgApp"), ordered: the features that a client needs to name them.
    /// </summary>
    IList<string> Spaces { get; }
}

/// <summary>
/// A direct dependency of a package.
/// </summary>
public partial interface IPackageDependencyInfo : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets the version range (NuGet syntax: "[1.0.0, )").
    /// </summary>
    string VersionRange { get; set; }
}

/// <summary>
/// Gets a package of a catalog.
/// </summary>
public partial interface IGetPackageQCommand : ICommand<IPackageInfo>, ICommandCatalogSource
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }
}

/// <summary>
/// A package of a catalog.
/// </summary>
public partial interface IPackageInfo : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets the package version.
    /// </summary>
    string Version { get; set; }

    /// <summary>
    /// Gets or sets its readme (the NuGet readme of the package, in Markdown). Null when it has none.
    /// </summary>
    string? Readme { get; set; }
}
