using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace CK.Configurator.Catalog;

/// <summary>
/// The declarations of a type that matter to the configurator. A type that declares nothing and is no CKomposable Type
/// (<see cref="Kinds"/>) is not in the analysis.
/// </summary>
public sealed class TypeAnalysis
{
    /// <summary>
    /// Gets the full name of the type (<see cref="System.Type.FullName"/>): the name by which the ResourceSpace
    /// identifies a package and the name based relations (<c>[Requires( "..." )]</c>) designate it.
    /// </summary>
    public required string FullName { get; init; }

    /// <summary>
    /// Gets the C# name of the type (for display).
    /// </summary>
    public required string CSharpName { get; init; }

    /// <summary>
    /// Gets whether the type is a resource group, a resource package or neither.
    /// </summary>
    public ResourceGroupKind ResourceGroup { get; init; }

    /// <summary>
    /// Gets what makes the type a CKomposable Type (a type of interest of the configurator), <see cref="CKomposableKinds.None"/>
    /// when it is not one.
    /// </summary>
    public CKomposableKinds Kinds { get; init; }

    /// <summary>
    /// Gets the configurable type declaration (<c>IConfigurableTypeAttribute</c>) when the type is configurable.
    /// </summary>
    public ConfigurableType? Configurable { get; init; }

    /// <summary>
    /// Gets the name of a configurable singleton (<c>[ConfigurableSingleton]</c>, read on the base that declares it):
    /// its root key in an App. A specialization has the name of its base: its schema has the keys of the specialization.
    /// The type that declares it is also a configurable type (<see cref="Configurable"/>, of kind
    /// "ConfigurableSingleton": it has no activation).
    /// </summary>
    public string? Singleton { get; init; }

    /// <summary>
    /// Gets the name of a configurable real object (<c>[ConfigurableRealObject]</c>, read on the base that declares it):
    /// its root key in an AppContext. A specialization has the name of its base: its schema has the keys of the
    /// specialization. The type that declares it is also a configurable type (<see cref="Configurable"/>, of kind
    /// "ConfigurableRealObject": it has no activation).
    /// </summary>
    public string? RealObject { get; init; }

    /// <summary>
    /// Gets the restrictions that the type declares (<c>[ConfigurationLock]</c>).
    /// </summary>
    public IReadOnlyList<ConfigurationLock> Locks { get => field ?? []; init; }

    /// <summary>
    /// Gets the secrets: the <c>ConfigurationSecretValue</c> properties of the model of a party or client component, at
    /// "{kind of the anchors}:{path in the section}" ("Party:Senders:*:Password"), or of a configurable singleton or real
    /// object, whose section is found by its name ("Singleton:Password", "RealObject:Databases:*").
    /// </summary>
    public IReadOnlyList<SecretDeclaration> Secrets { get => field ?? []; init; }

    /// <summary>
    /// Gets the paths of the values that each deployment must write, as "{kind of the anchors}:{path in the section}"
    /// ("Party:Urls"): the <c>[ConfigurationPerDeployment]</c> properties of the model of a party or client component, or
    /// of a configurable singleton or real object ("Singleton:Remotes:*:Address"), and the kind-and-path form of the
    /// attribute on the type.
    /// </summary>
    public IReadOnlyList<string> PerDeployment { get => field ?? []; init; }

    /// <summary>
    /// Gets the levels of the own properties of the type (<c>[Compile]</c>, <c>[Init]</c>, <c>[Run]</c>).
    /// </summary>
    public IReadOnlyList<PropertyLevel> PropertyLevels { get => field ?? []; init; }

    /// <summary>
    /// Gets the full name of the configuration model of the type (designated by its constructor; by its base type for a
    /// feature driver; the type itself for a singleton or a configurable real object that is its own model): the type
    /// receives its configuration as this
    /// model. Null when the type has none.
    /// </summary>
    public string? ConfigurationModel { get; init; }

    /// <summary>
    /// Gets the JSON Schema (2020-12 with the <c>x-ck-*</c> vocabulary) of the <see cref="ConfigurationModel"/>: the
    /// shape of the section of the type, each key with its level (<c>"x-ck-level"</c>). Null when the type has no model.
    /// </summary>
    public JsonObject? ConfigurationSchema { get; init; }

    /// <summary>
    /// Gets the raw URL of the source file of the type, from the SourceLink of the PDB of its assembly (see
    /// <see cref="SourceFileUrl"/>). Null when the assembly has no PDB, no SourceLink or the type no source document.
    /// </summary>
    public string? SourceUrl { get; init; }

    /// <summary>
    /// Gets the local path of the source file of a type of the local code (see <see cref="LocalCodeAnalysis"/>): the
    /// document that the PDB of its assembly names (a deterministic build names "/_/...": it has none). Null for a type
    /// of a package.
    /// </summary>
    public string? SourcePath { get; init; }

    /// <summary>
    /// Gets the raw URL of the source file of the <see cref="ConfigurationModel"/> (see <see cref="SourceUrl"/>).
    /// </summary>
    public string? ConfigurationModelSourceUrl { get; init; }

    /// <summary>
    /// Gets the local path of the source file of the <see cref="ConfigurationModel"/> when it is a type of the local code
    /// (see <see cref="SourcePath"/>).
    /// </summary>
    public string? ConfigurationModelSourcePath { get; init; }

    /// <summary>
    /// Gets the topology relations of the type, as declared.
    /// </summary>
    public IReadOnlyList<TypeRelation> Relations { get => field ?? []; init; }

    /// <summary>
    /// Gets the party component abstractions that the type implements: the full names of its interfaces that extend
    /// <c>CK.AppIdentity.IPartyComponentAbstraction</c> ("CK.AppIdentity.IWebAppBuild" for the "NgApp" client feature). A
    /// party component can require an abstraction: one of the components of its scope implements it.
    /// </summary>
    public IReadOnlyList<string> Abstractions { get => field ?? []; init; }

    /// <summary>
    /// Gets the full names of the owners (a party feature, a client feature) of which the type is an option
    /// (<c>IConfigurableOption&lt;TOwner&gt;</c>): the engine of a level attaches an option to its owner (a relation that
    /// the ResourceSpace doesn't see). An abstract owner stands for each of its concrete implementations.
    /// </summary>
    public IReadOnlyList<string> OptionOwners { get => field ?? []; init; }

    /// <summary>
    /// Gets the client application facts (<c>[PartyClientFact]</c>).
    /// </summary>
    public IReadOnlyList<ClientFact> Facts { get => field ?? []; init; }

    /// <summary>
    /// Gets the TypeScript package declaration when the type is a TypeScript package.
    /// </summary>
    public TypeScriptPackage? TypeScriptPackage { get; init; }

    /// <summary>
    /// Gets the space kinds of the type (CK.Abstractions' <c>ISpaceKindAttribute</c>): the full names of the space kinds
    /// that its own attributes implement, with the space kinds that they extend (an Angular package is in the Angular and
    /// the TypeScript spaces). A client has the type only when its declared features cover all of them
    /// (<see cref="ConfigurableType.Space"/>). Empty for a type in no space.
    /// </summary>
    public IReadOnlyList<string> Spaces { get => field ?? []; init; }

    /// <summary>
    /// Gets the command declaration when the type is a command interface.
    /// </summary>
    public CommandDeclaration? Command { get; init; }

    /// <summary>
    /// Gets the &lt;summary&gt; of the Xml documentation of the type, in Markdown (null when it has none).
    /// </summary>
    public string? Summary { get; init; }

    /// <summary>
    /// Gets the &lt;remarks&gt; of the Xml documentation of the type, in Markdown (null when it has none).
    /// </summary>
    public string? Remarks { get; init; }

    /// <summary>
    /// Returns the <see cref="CSharpName"/>.
    /// </summary>
    /// <returns>The C# name.</returns>
    public override string ToString() => CSharpName;
}

/// <summary>
/// What makes a type a CKomposable Type: a type of interest of the configurator, that the engine handles. A type may be
/// several of them (a configurable singleton is an auto service and its own configuration model). The definers (the
/// abstract types of the engine) are not analyzed: they are none.
/// </summary>
[Flags]
public enum CKomposableKinds
{
    /// <summary>
    /// Not a CKomposable Type.
    /// </summary>
    None = 0,

    /// <summary>
    /// A real object (<c>IRealObject</c>).
    /// </summary>
    RealObject = 1,

    /// <summary>
    /// An auto service (<c>IAutoService</c>): a service interface or a class that implements one.
    /// </summary>
    AutoService = 2,

    /// <summary>
    /// A Poco interface (<c>IPoco</c>).
    /// </summary>
    Poco = 4,

    /// <summary>
    /// A resource group (<c>IResourceGroup</c>, a resource package included).
    /// </summary>
    ResourceGroup = 8,

    /// <summary>
    /// A configuration model (<c>IConfigurationModel</c>).
    /// </summary>
    ConfigurationModel = 16
}

/// <summary>
/// Whether a type is a resource group (<c>IResourceGroup</c>), a resource package (<c>IResourcePackage</c>) or neither.
/// </summary>
public enum ResourceGroupKind
{
    /// <summary>
    /// Neither a group nor a package.
    /// </summary>
    None,

    /// <summary>
    /// A resource group.
    /// </summary>
    Group,

    /// <summary>
    /// A resource package (a group with resources).
    /// </summary>
    Package
}

/// <summary>
/// A configurable type: the configuration names it and configures it; it also switches a configurable package (a feature,
/// an option).
/// </summary>
/// <param name="Kind">
/// The attribute without its "Attribute" suffix: "PartyFeature", "PartyClientFeatureOption", "ConfigurableRealObject",
/// "ConfigurableSingleton"...
/// </param>
/// <param name="Name">The configuration name.</param>
/// <param name="OptOut">
/// Whether the type is opt-out (<c>IConfigurablePackageAttribute.OptOut</c>): there unless the configuration turns it off.
/// False for an opt-in type (there only when the configuration declares it) and for a configurable real object or
/// singleton (they have no activation: there when their type is, never <c>false</c>).
/// </param>
/// <param name="ParentSectionKind">
/// The section kind of the parent of the type's section (<c>IConfigurableTypeAttribute.ParentSectionKind</c>): "Party"
/// (every party), "Local" (the local parties), "Remote" (the remotes), "Client" (the clients of a local party). An option
/// is in the section of its owner: its owner's kind. Null for a type that fills no slot (a configurable real object or
/// singleton).
/// </param>
/// <param name="SectionKey">The key of its section in its parent section (<c>IConfigurableTypeAttribute.SectionKey</c>): its name by default.</param>
/// <param name="Space">
/// The space of a client feature (CK.AppIdentity's <c>PartyClientFeatureAttribute.Space</c>): the full name of its space
/// kind first, then the space kinds that it extends (they are covered too). Null for a type that declares no space.
/// </param>
public sealed record ConfigurableType( string Kind, string Name, bool OptOut, string? ParentSectionKind = null, string? SectionKey = null, IReadOnlyList<string>? Space = null );

/// <summary>
/// A restriction declared by a type.
/// </summary>
/// <param name="Path">The path (the kind of the parties, then the path in the section of the type).</param>
/// <param name="Level">The level: "Compile", "Init" or "Run".</param>
/// <param name="Value">The optional value that the restriction burns in.</param>
public sealed record ConfigurationLock( string Path, string Level, string? Value );

/// <summary>
/// A secret declared by the model of a type: the code decides whether it may be missing and its development default.
/// </summary>
/// <param name="Path">The path (the kind of the anchors, then the path in the section of the type).</param>
/// <param name="IsOptional">Whether it may be missing: a nullable property (the builder writes <c>"$SECRET?"</c>).</param>
/// <param name="DevDefault">
/// The template of its development default (<c>[ConfigurationDevDefault]</c>, with its <c>{Domain}</c>, <c>{AppContext}</c>,
/// <c>{App}</c> and <c>{Entry}</c> placeholders), or null.
/// </param>
public sealed record SecretDeclaration( string Path, bool IsOptional = false, string? DevDefault = null );

/// <summary>
/// The capability of a property.
/// </summary>
/// <param name="Property">The property name.</param>
/// <param name="Level">The highest level the code supports: "Compile", "Init" or "Run".</param>
public sealed record PropertyLevel( string Property, string Level );

/// <summary>
/// A topology relation as declared by a type.
/// </summary>
/// <param name="Kind">"Requires", "RequiredBy", "Children", "Groups" or "Package".</param>
/// <param name="Target">The full name of the target (as written in a name based attribute, the <see cref="System.Type.FullName"/> otherwise).</param>
/// <param name="IsOptional">True for the [Optional...] relations.</param>
public sealed record TypeRelation( string Kind, string Target, bool IsOptional );

/// <summary>
/// A fact that a client application states.
/// </summary>
/// <param name="Key">The fact key.</param>
/// <param name="Value">The fact value (can be empty).</param>
public sealed record ClientFact( string Key, string Value );

/// <summary>
/// A TypeScript package declaration.
/// </summary>
/// <param name="Kind">The attribute without its "Attribute" suffix ("TypeScriptPackage" or a specialization).</param>
/// <param name="IsOptional">Whether the package is optional.</param>
/// <param name="TypeScriptFolder">The optional TypeScript folder.</param>
public sealed record TypeScriptPackage( string Kind, bool IsOptional, string? TypeScriptFolder );

/// <summary>
/// A command interface as declared (a command, a command part, an abstract base): the families are computed by the
/// catalog (see <see cref="CommandFamily"/>).
/// </summary>
/// <param name="IsAbstract">
/// True for an abstract interface (a definer: a command part, a base like <c>ICommandTargetParty</c>): it is never a
/// member of a family, it only takes part in the exposure of the families that extend it.
/// </param>
/// <param name="Bases">The full names of the direct base interfaces (the C# name of a generic one: <c>CK.Cris.ICommand&lt;CK.Cris.ICrisBasicCommandResult&gt;</c>).</param>
/// <param name="Exposure">"Public", "Internal" or "Private" (the declaration on this interface only).</param>
/// <param name="ExternalName">The name of the <c>[ExternalName]</c> of the interface (only the primary interface of a family should have one).</param>
public sealed record CommandDeclaration( bool IsAbstract, IReadOnlyList<string> Bases, string Exposure, string? ExternalName )
{
    /// <summary>
    /// Gets the full names of the direct base interfaces (an empty list is not written in the JSON: it is read as null).
    /// </summary>
    public IReadOnlyList<string> Bases { get; init; } = Bases ?? [];
}
