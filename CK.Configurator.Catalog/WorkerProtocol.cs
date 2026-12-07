using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace CK.Configurator.Catalog;

/// <summary>
/// A request to a worker server (see <see cref="CatalogWorkerServer"/>): one JSON line on its standard input. Exactly
/// one request member is set.
/// </summary>
public sealed class WorkerRequest
{
    /// <summary>
    /// Gets the identifier of the request, echoed by its <see cref="WorkerResponse"/>.
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// Gets the closure request.
    /// </summary>
    public ClosureRequest? Closure { get; init; }

    /// <summary>
    /// Gets the request of the set of an App.
    /// </summary>
    public AppSetRequest? AppSet { get; init; }

    /// <summary>
    /// Gets the request of the public types of packages.
    /// </summary>
    public PublicTypesRequest? PublicTypes { get; init; }
}

/// <summary>
/// The response of a worker server: one JSON line on its standard output.
/// </summary>
public sealed class WorkerResponse
{
    /// <summary>
    /// Gets the identifier of the request.
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// Gets the errors (the error and fatal logs of the request). A response with errors has no result.
    /// </summary>
    public IReadOnlyList<string> Errors { get => field ?? []; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.Closure"/>.
    /// </summary>
    public ClosureResult? Closure { get; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.AppSet"/>.
    /// </summary>
    public AppSetResult? AppSet { get; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.PublicTypes"/>.
    /// </summary>
    public PublicTypesResult? PublicTypes { get; init; }
}

/// <summary>
/// Lists the public types of the assemblies of packages (every role): the names that a single type entry of the
/// <c>"Types"</c> of an App can take.
/// </summary>
public sealed class PublicTypesRequest
{
    /// <summary>
    /// Gets the identifiers of the packages.
    /// </summary>
    public IReadOnlyList<string> Packages { get => field ?? []; init; }
}

/// <summary>
/// The result of a <see cref="PublicTypesRequest"/>.
/// </summary>
public sealed class PublicTypesResult
{
    /// <summary>
    /// Gets the assembly qualified names (<c>"Namespace.Type, Assembly"</c>) of the public types that are not generic
    /// definitions, ordered.
    /// </summary>
    public IReadOnlyList<string> Types { get => field ?? []; init; }
}

/// <summary>
/// Computes the packages that a ResourceSpace keeps from candidates and roots (the rule of <c>ResPackageClosure</c>
/// in CK.ResourceSpace, run on the types of the worker): the roots are kept, the required references of a kept package
/// are kept (forward only), the optional ones never keep a package, a reference to a single abstraction keeps its
/// implementation.
/// </summary>
public sealed class ClosureRequest
{
    /// <summary>
    /// Gets the full names of the root packages (registered as required).
    /// </summary>
    public IReadOnlyList<string> Roots { get => field ?? []; init; }

    /// <summary>
    /// Gets the full names of the packages of the assemblies that provide the candidates: every resource group of these
    /// packages is a candidate (registered as optional, the roots as required).
    /// </summary>
    public IReadOnlyList<string> Packages { get => field ?? []; init; }
}

/// <summary>
/// The result of a <see cref="ClosureRequest"/>.
/// </summary>
public sealed class ClosureResult
{
    /// <summary>
    /// Gets the full names of the kept packages, ordered.
    /// </summary>
    public IReadOnlyList<string> Kept { get => field ?? []; init; }
}

/// <summary>
/// Computes the set of an App, as the engine computes it (<c>PackageSelection</c> of CK.TypeCache, the Liskov exclusion
/// of the single types): from the Model assemblies of the packages that the App references (the references of its App
/// project and what they bring), its excluded packages and its excluded single types.
/// </summary>
public sealed class AppSetRequest
{
    /// <summary>
    /// Gets the identifiers of the packages that the App references: their Model assemblies are the heads.
    /// </summary>
    public IReadOnlyList<string> References { get => field ?? []; init; }

    /// <summary>
    /// Gets the excluded packages (the names of their assemblies).
    /// </summary>
    public IReadOnlyList<string> ExcludedPackages { get => field ?? []; init; }

    /// <summary>
    /// Gets the excluded single types (their assembly qualified names).
    /// </summary>
    public IReadOnlyList<string> ExcludedTypes { get => field ?? []; init; }
}

/// <summary>
/// The result of an <see cref="AppSetRequest"/>. The assemblies are the Model assemblies of the references and their
/// closures, by name, ordered.
/// </summary>
public sealed class AppSetResult
{
    /// <summary>
    /// Gets all the Model assemblies of the references (the heads and their closures).
    /// </summary>
    public IReadOnlyList<string> Models { get => field ?? []; init; }

    /// <summary>
    /// Gets the assemblies whose types are in the set.
    /// </summary>
    public IReadOnlyList<string> Kept { get => field ?? []; init; }

    /// <summary>
    /// Gets the assemblies that the excluded packages remove: the excluded ones and the ones that only they bring.
    /// </summary>
    public IReadOnlyList<string> Cut { get => field ?? []; init; }

    /// <summary>
    /// Gets the excluded packages that the references don't bring.
    /// </summary>
    public IReadOnlyList<string> UnmatchedExclusions { get => field ?? []; init; }

    /// <summary>
    /// Gets the excluded single types that exclude no type of the set (or that are not found).
    /// </summary>
    public IReadOnlyList<string> UnmatchedExcludedTypes { get => field ?? []; init; }

    /// <summary>
    /// Gets the types of the kept assemblies that the excluded single types exclude, with the entry that excludes each one.
    /// An excluded type excludes every type that is it (its specializations, the implementations of an interface, the
    /// constructed types of a generic definition): the engine's rule, that only the worker can apply.
    /// </summary>
    public IReadOnlyList<ExcludedModelType> ExcludedModelTypes { get => field ?? []; init; }

    /// <summary>
    /// Gets the requirements that an exclusion breaks: a type of the set that requires an excluded type.
    /// </summary>
    public IReadOnlyList<BrokenRequirement> BrokenRequirements { get => field ?? []; init; }
}

/// <summary>
/// A type of a kept assembly that an excluded single type excludes.
/// </summary>
public sealed class ExcludedModelType
{
    /// <summary>
    /// Gets the full name of the type.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the entry of the "ExcludedTypes" that excludes it (as written).
    /// </summary>
    public required string ExcludedBy { get; init; }
}

/// <summary>
/// A type of the set of an App that requires an excluded type: the engine fails on it.
/// </summary>
public sealed class BrokenRequirement
{
    /// <summary>
    /// Gets the full name of the type of the set.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the relation: "Requires" or "AlsoRegisterType".
    /// </summary>
    public required string Relation { get; init; }

    /// <summary>
    /// Gets the full name of the required type.
    /// </summary>
    public required string Target { get; init; }

    /// <summary>
    /// Gets the exclusion that removes the target: an excluded single type (its full name) or a package
    /// (<c>"*, Assembly"</c>, an excluded or a cut one).
    /// </summary>
    public required string ExcludedBy { get; init; }
}

/// <summary>
/// The JSON of the worker protocol: compact (one line per message).
/// </summary>
public static class WorkerProtocol
{
    static readonly JsonSerializerOptions _options = new JsonSerializerOptions( WorkerJsonContext.Default.Options )
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = WorkerJsonContext.Default
    };

    /// <summary>
    /// Writes a request on one line.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The JSON line.</returns>
    public static string Write( WorkerRequest request ) => JsonSerializer.Serialize( request, Info<WorkerRequest>() );

    /// <summary>
    /// Writes a response on one line.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>The JSON line.</returns>
    public static string Write( WorkerResponse response ) => JsonSerializer.Serialize( response, Info<WorkerResponse>() );

    /// <summary>
    /// Reads a request.
    /// </summary>
    /// <param name="line">The JSON line.</param>
    /// <returns>The request.</returns>
    public static WorkerRequest ReadRequest( string line ) => JsonSerializer.Deserialize( line, Info<WorkerRequest>() )
                                                              ?? throw new JsonException( "Null request." );

    /// <summary>
    /// Reads a response.
    /// </summary>
    /// <param name="line">The JSON line.</param>
    /// <returns>The response.</returns>
    public static WorkerResponse ReadResponse( string line ) => JsonSerializer.Deserialize( line, Info<WorkerResponse>() )
                                                                ?? throw new JsonException( "Null response." );

    static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)_options.GetTypeInfo( typeof( T ) );
}

[JsonSourceGenerationOptions( DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull )]
[JsonSerializable( typeof( WorkerRequest ) )]
[JsonSerializable( typeof( WorkerResponse ) )]
sealed partial class WorkerJsonContext : JsonSerializerContext
{
}
