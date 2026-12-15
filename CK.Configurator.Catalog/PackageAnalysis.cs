using System.Collections.Generic;

namespace CK.Configurator.Catalog;

/// <summary>
/// What a package version declares that the configurator needs: its assembly, its role and the declarations of its
/// types. One package is one assembly: the one named as the package (see <see cref="Assembly"/>). An analysis is immutable: it is computed once per package version (and per <see cref="Format"/>) and
/// kept in the <see cref="CatalogCache"/>.
/// <para>
/// It is what the package declares, nothing more: the closures (what a selection brings in) and the command families
/// depend on the other packages that are present, they are computed by the catalog.
/// </para>
/// </summary>
public sealed class PackageAnalysis
{
    /// <summary>
    /// The format of the analyses. It is part of the key of an analysis in the cache: an analysis written by an older
    /// analyzer is not read, the package is analyzed again.
    /// </summary>
    public const int Format = 5;

    /// <summary>
    /// Gets the package identifier.
    /// </summary>
    public required string PackageId { get; init; }

    /// <summary>
    /// Gets the package version.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Gets the assembly of the package: its runtime assembly named as the package (one package is one assembly: its
    /// other assemblies are ignored). Null for a package without it: it is out of the scope of the configurator (the
    /// <see cref="Catalog"/> ignores it), except a tombstone (it has no assembly: its description says what replaces it).
    /// </summary>
    public AssemblyAnalysis? Assembly { get; init; }

    /// <summary>
    /// Gets the types of its <see cref="Assembly"/> (empty without one).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<TypeAnalysis> Types => Assembly?.Types ?? [];

    /// <summary>
    /// Gets whether its <see cref="Assembly"/> is a <see cref="AssemblyRole.Model"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsModel => Assembly?.Role == AssemblyRole.Model;

    /// <summary>
    /// Gets the readme of the package (its NuGet readme, the <c>docs/Package.md</c> of a project of the stack), in
    /// Markdown. Null when the package has none.
    /// </summary>
    public string? Readme { get; init; }

    /// <summary>
    /// Gets the description of the package (the <c>&lt;description&gt;</c> of its nuspec). Null when it has none.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the direct dependencies of the package (for the target framework of the worker).
    /// </summary>
    public IReadOnlyList<PackageDependency> Dependencies { get => field ?? []; init; }

    /// <summary>
    /// The <see cref="Version"/> of the pseudo package of an assembly of the local code of an App (see
    /// <see cref="LocalCodeAnalysis"/>): its identifier is the assembly name.
    /// </summary>
    public const string LocalVersion = "local";

    /// <summary>
    /// Gets whether this is the pseudo package of an assembly of the local code of an App (a project of the solution,
    /// not a package): its <see cref="Version"/> is <see cref="LocalVersion"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLocal => Version == LocalVersion;

    /// <summary>
    /// Returns "PackageId@Version".
    /// </summary>
    /// <returns>The package instance.</returns>
    public override string ToString() => $"{PackageId}@{Version}";
}

/// <summary>
/// A direct dependency of a <see cref="PackageAnalysis"/>.
/// </summary>
/// <param name="PackageId">The package identifier.</param>
/// <param name="VersionRange">The version range (NuGet syntax: "[1.0.0, )").</param>
public sealed record PackageDependency( string PackageId, string VersionRange );

/// <summary>
/// An assembly of a <see cref="PackageAnalysis"/>.
/// </summary>
public sealed class AssemblyAnalysis
{
    /// <summary>
    /// Gets the simple name of the assembly.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the role of the assembly in a CKomposable application.
    /// </summary>
    public AssemblyRole Role { get; init; }

    /// <summary>
    /// Gets the engines that the assembly requires (<c>[assembly: RequiredEngine( ... )]</c>).
    /// </summary>
    public IReadOnlyList<RequiredEngine> RequiredEngines { get => field ?? []; init; }

    /// <summary>
    /// Gets the types of the assembly that declare something for the configurator. Only the types of a
    /// <see cref="AssemblyRole.Model"/> are analyzed.
    /// </summary>
    public IReadOnlyList<TypeAnalysis> Types { get => field ?? []; init; }

    /// <summary>
    /// Gets the values per deployment of the parties declared by the assembly
    /// (<c>[assembly: ConfigurationPerDeployment( "Remote:Address" )]</c>: the kind of the parties, then the path in
    /// the party). An engine of the structure of the parties declares them.
    /// </summary>
    public IReadOnlyList<string> PerDeployment { get => field ?? []; init; }

    /// <summary>
    /// Gets the root keys of the central configuration that the assembly declares (<c>[assembly: CentralConfigurationKey]</c>):
    /// the keys that its engine reads.
    /// </summary>
    public IReadOnlyList<CentralKey> CentralKeys { get => field ?? []; init; }

    /// <summary>
    /// Gets the sections of the host's configuration that the code of the assembly reads (<c>[assembly: ConfigurationHostSection]</c>):
    /// root keys of an App, outside its parties and its singletons.
    /// </summary>
    public IReadOnlyList<HostSection> HostSections { get => field ?? []; init; }
}

/// <summary>
/// A section of the host's configuration declared by an assembly (<c>[assembly: ConfigurationHostSection]</c>).
/// </summary>
/// <param name="Name">The name of the section (a root key of an App).</param>
/// <param name="SchemaUri">The URI of the external JSON Schema that describes it, if any.</param>
/// <param name="Model">The full name of its configuration model (<c>ConfigurationHostSection&lt;TModel&gt;</c>), if any.</param>
/// <param name="Schema">The JSON Schema of its <paramref name="Model"/>, if any.</param>
public sealed record HostSection( string Name, string? SchemaUri, string? Model, System.Text.Json.Nodes.JsonObject? Schema );

/// <summary>
/// A root key of the central configuration.
/// </summary>
/// <param name="Key">The root key.</param>
/// <param name="PerDeployment">The patterns of its values per deployment, relative to the key.</param>
public sealed record CentralKey( string Key, IReadOnlyList<string> PerDeployment )
{
    /// <summary>
    /// Gets the patterns of the values per deployment, relative to the key (an empty list is not written in the JSON:
    /// it is read as null).
    /// </summary>
    public IReadOnlyList<string> PerDeployment { get; init; } = PerDeployment ?? [];
}

/// <summary>
/// The role of an assembly.
/// </summary>
public enum AssemblyRole
{
    /// <summary>
    /// A regular assembly: its types are not considered by the engines.
    /// </summary>
    Basic,

    /// <summary>
    /// A model (<c>[IsModel]</c>): its types are the ones the engines process.
    /// </summary>
    Model,

    /// <summary>
    /// A model definer (<c>[IsModelDefiner]</c>): the assemblies that reference it are models.
    /// </summary>
    ModelDefiner,

    /// <summary>
    /// An engine: it runs at build time, required by the models.
    /// </summary>
    Engine
}

/// <summary>
/// An engine required by an assembly.
/// </summary>
/// <param name="Name">The name of the engine (an assembly name, the package of the same name).</param>
/// <param name="VersionRange">The optional version range.</param>
public sealed record RequiredEngine( string Name, string? VersionRange );
