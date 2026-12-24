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

    /// <summary>
    /// Gets the request of the CKonf plugins of the profile (the models of their analyzers).
    /// </summary>
    public PluginsRequest? Plugins { get; init; }

    /// <summary>
    /// Gets the request of the analysis of the sections of an App by the CKonf plugins.
    /// </summary>
    public AnalyzeRequest? Analyze { get; init; }

    /// <summary>
    /// Gets the request of the analysis of the local code of an AppContext (the worker of its local code only).
    /// </summary>
    public LocalRequest? Local { get; init; }

    /// <summary>
    /// Gets the request of the source files of handler methods.
    /// </summary>
    public HandlerSourcesRequest? HandlerSources { get; init; }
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

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.Plugins"/>.
    /// </summary>
    public PluginsResult? Plugins { get; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.Analyze"/>.
    /// </summary>
    public AnalyzeResult? Analyze { get; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.Local"/>.
    /// </summary>
    public LocalResult? Local { get; init; }

    /// <summary>
    /// Gets the result of a <see cref="WorkerRequest.HandlerSources"/>.
    /// </summary>
    public HandlerSourcesResult? HandlerSources { get; init; }
}

/// <summary>
/// A handler method, as the <c>architecture.json</c> of an App identifies it.
/// </summary>
/// <param name="Assembly">The name of the assembly of its owner class.</param>
/// <param name="Type">The C# name of its owner class.</param>
/// <param name="Method">The name of the method.</param>
/// <param name="Parameter">The C# name of the type of its command, event or part parameter (it identifies an overload).</param>
public sealed record HandlerIdentity( string Assembly, string Type, string Method, string Parameter );

/// <summary>
/// Finds the source file and the line of handler methods: the ones that their attribute captured
/// (<c>[CallerFilePath]</c> and <c>[CallerLineNumber]</c>), mapped by the SourceLink of the assembly.
/// </summary>
public sealed class HandlerSourcesRequest
{
    /// <summary>
    /// Gets the handlers.
    /// </summary>
    public IReadOnlyList<HandlerIdentity> Handlers { get => field ?? []; init; }

    /// <summary>
    /// Gets the names of the local assemblies: their handlers have their local path.
    /// </summary>
    public IReadOnlyList<string> LocalAssemblies { get => field ?? []; init; }
}

/// <summary>
/// The result of a <see cref="HandlerSourcesRequest"/>.
/// </summary>
public sealed class HandlerSourcesResult
{
    /// <summary>
    /// Gets the sources of the handlers that are found.
    /// </summary>
    public IReadOnlyList<HandlerSource> Sources { get => field ?? []; init; }
}

/// <summary>
/// The source of a handler method.
/// </summary>
/// <param name="Handler">The handler.</param>
/// <param name="Line">The line of its attribute.</param>
/// <param name="Path">The local path of its file (a handler of a local assembly), null when it is unknown.</param>
/// <param name="Url">The raw URL of its file (see <see cref="SourceFileUrl"/>), null when it is unknown.</param>
public sealed record HandlerSource( HandlerIdentity Handler, int Line, string? Path, string? Url );

/// <summary>
/// Analyzes the local assemblies of the worker of the local code of an AppContext (LW4): their
/// <see cref="LocalCodeAnalysis"/> is written in a file (<see cref="CatalogJson.WriteLocal"/>).
/// </summary>
public sealed class LocalRequest
{
    /// <summary>
    /// Gets the assembly names of the local code (the App projects and the local projects that they reference).
    /// </summary>
    public required IReadOnlyList<string> Assemblies { get; init; }

    /// <summary>
    /// Gets the file to write.
    /// </summary>
    public required string Output { get; init; }
}

/// <summary>
/// The result of a <see cref="LocalRequest"/>: the analysis is written.
/// </summary>
public sealed class LocalResult
{
    /// <summary>
    /// Gets the file that has been written.
    /// </summary>
    public required string Output { get; init; }
}

/// <summary>
/// Asks for the CKonf plugins of the profile: the packages of the worker that have a <c>CK.Setup.ICKonfPlugin</c>
/// (the <c>XXX.CKonf</c> assemblies).
/// </summary>
public sealed class PluginsRequest
{
}

/// <summary>
/// The CKonf plugins of the profile.
/// </summary>
public sealed class PluginsResult
{
    /// <summary>
    /// Gets the full names of the models that have analyzers: the sections to send in an <see cref="AnalyzeRequest"/>.
    /// </summary>
    public IReadOnlyList<string> Models { get => field ?? []; init; }

    /// <summary>
    /// Gets why the profile has no plugins although it has packages (a profile that predates the contract), or null.
    /// </summary>
    public string? Unavailable { get; init; }

    /// <summary>
    /// Gets the packages of the plugins (the ones of their <c>XXX.CKonf</c> assemblies), "PackageId/Version" (
    /// the versions that the worker has restored): the worker of the local code of an AppContext references them (LW3).
    /// </summary>
    public IReadOnlyList<string> Packages { get => field ?? []; init; }
}

/// <summary>
/// Analyzes the sections of an App with the CKonf plugins of the profile. The worker configures the App as its build
/// does: the projection of its AppContext from the configuration of the view, the App builder contributors of the profile
/// (the type sets of its clients), the BinPath of its packages.
/// </summary>
public sealed class AnalyzeRequest
{
    /// <summary>
    /// Gets the packages of the App (its references, its excluded packages and types).
    /// </summary>
    public required AppSetRequest AppSet { get; init; }

    /// <summary>
    /// Gets the single types written in the <c>"Types"</c> of the App (their assembly qualified names).
    /// </summary>
    public IReadOnlyList<string> Types { get => field ?? []; init; }

    /// <summary>
    /// Gets the assembly names of the local code of the App (its App project and the local projects that it references):
    /// they are in its BinPath when the worker has them (the worker of the local code of its AppContext, LW6).
    /// </summary>
    public IReadOnlyList<string> LocalAssemblies { get => field ?? []; init; }

    /// <summary>
    /// Gets the file of the central configuration (its folder is the root of the solution).
    /// </summary>
    public required string CentralFile { get; init; }

    /// <summary>
    /// Gets the configuration of the view: the central configuration or the merged configuration of a deployment (JSON).
    /// </summary>
    public required string Configuration { get; init; }

    /// <summary>
    /// Gets the name of the App ("$Front").
    /// </summary>
    public required string App { get; init; }

    /// <summary>
    /// Gets the path of the App in the document ("AppContexts:Front:App"): the paths of the sections and of the reports
    /// are the ones of the document.
    /// </summary>
    public required string AppPath { get; init; }

    /// <summary>
    /// Gets the sections to analyze.
    /// </summary>
    public IReadOnlyList<AnalyzedSection> Sections { get => field ?? []; init; }
}

/// <summary>
/// A section to analyze: a section of a model that has analyzers, in the App or a configurable real object of its AppContext
/// ("AppContexts:Auth3:SqlServer": it is skipped when the types of the App don't have it).
/// </summary>
public sealed class AnalyzedSection
{
    /// <summary>
    /// Gets the path of the section in the document.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the full name of its model.
    /// </summary>
    public required string Model { get; init; }

    /// <summary>
    /// Gets the path of the section of the model that owns it (the client feature of a frontier), or null.
    /// </summary>
    public string? OwnerPath { get; init; }

    /// <summary>
    /// Gets the full name of the model of the owner, or null.
    /// </summary>
    public string? OwnerModel { get; init; }

    /// <summary>
    /// Gets the paths of the levels above the section, the nearest first (the "Defaults" that complete it): the analyzers
    /// have the effective section, the values that the application reads. A path that is not in the App is ignored.
    /// </summary>
    public IReadOnlyList<string> Levels { get => field ?? []; init; }

    /// <summary>
    /// Gets the paths of the levels above the section of the owner.
    /// </summary>
    public IReadOnlyList<string> OwnerLevels { get => field ?? []; init; }

    /// <summary>
    /// Gets whether the section is active without being written: its values are the ones of its <see cref="Levels"/>, or only
    /// the defaults of its model (a feature that is active by default).
    /// </summary>
    public bool IsInherited { get; init; }
}

/// <summary>
/// The result of an <see cref="AnalyzeRequest"/>.
/// </summary>
public sealed class AnalyzeResult
{
    /// <summary>
    /// Gets the reports of the sections that the worker analyzed (a section that is not in the projection is skipped).
    /// </summary>
    public IReadOnlyList<SectionReport> Reports { get => field ?? []; init; }

    /// <summary>
    /// Gets why the App is not analyzed (its configuration doesn't project, the contributors failed...), or null.
    /// </summary>
    public string? Skipped { get; init; }

    /// <summary>
    /// Gets whether the App is <see cref="Skipped"/> because the packages of the worker don't load together (they
    /// predate the analysis, or their versions don't match): another worker may analyze it.
    /// </summary>
    public bool IsLoadError { get; init; }
}

/// <summary>
/// What the analyzers of a section report (<c>CK.Setup.CKonfReport</c>).
/// </summary>
public sealed class SectionReport
{
    /// <summary>
    /// Gets the path of the section.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the entries: what the values of the section are.
    /// </summary>
    public IReadOnlyList<ReportEntry> Entries { get => field ?? []; init; }

    /// <summary>
    /// Gets the problems.
    /// </summary>
    public IReadOnlyList<ReportProblem> Problems { get => field ?? []; init; }

    /// <summary>
    /// Gets the preview items, by group.
    /// </summary>
    public IReadOnlyList<ReportPreview> Previews { get => field ?? []; init; }

    /// <summary>
    /// Gets how the section is drawn in the architecture of the System, null when no analyzer draws it.
    /// </summary>
    public ReportDrawing? Drawing { get; init; }
}

/// <summary>
/// How a section is drawn (<c>CK.Setup.CKonfDrawing</c>).
/// </summary>
/// <param name="Shape">Its shape: the name of a <c>CK.Setup.CKonfShape</c> ("Database"), possibly an unknown one (a more recent profile).</param>
/// <param name="Text">Its text.</param>
/// <param name="Size">Its size: "Small", "Medium" or "Big".</param>
/// <param name="Items">Its items.</param>
public sealed record ReportDrawing( string Shape, string Text, string Size, IReadOnlyList<ReportDrawingItem> Items );

/// <summary>
/// An item of a <see cref="ReportDrawing"/>.
/// </summary>
/// <param name="Shape">Its shape.</param>
/// <param name="Text">Its text.</param>
/// <param name="Detail">Its detail, or null.</param>
/// <param name="Path">The path that it selects, or null.</param>
public sealed record ReportDrawingItem( string Shape, string Text, string? Detail, string? Path );

/// <summary>
/// An entry of a <see cref="SectionReport"/>: what a value of the section is.
/// </summary>
/// <param name="Path">The path of the value.</param>
/// <param name="Kind">Its kind ("Type", "Glob", "Name"...).</param>
/// <param name="Detail">Its detail, or null.</param>
/// <param name="State">"Known", "Unknown" or "Refused".</param>
public sealed record ReportEntry( string Path, string Kind, string? Detail, string State );

/// <summary>
/// A problem of a <see cref="SectionReport"/>.
/// </summary>
/// <param name="Path">The path of the problem.</param>
/// <param name="Severity">"Error", "Warning" or "Info".</param>
/// <param name="Message">The message.</param>
/// <param name="Fix">The fix ("AddEntry", "RemoveEntry", "SetValue"), or null.</param>
/// <param name="FixArgument">The argument of the fix, or null.</param>
public sealed record ReportProblem( string Path, string Severity, string Message, string? Fix, string? FixArgument );

/// <summary>
/// A preview item of a <see cref="SectionReport"/>.
/// </summary>
/// <param name="Group">Its group ("Commands"...).</param>
/// <param name="Text">Its text.</param>
/// <param name="Detail">Its detail, or null.</param>
/// <param name="Path">The path of the value that it comes from, or null.</param>
/// <param name="Fix">Its fix, or null.</param>
/// <param name="FixArgument">The argument of its fix, or null.</param>
public sealed record ReportPreview( string Group, string Text, string? Detail, string? Path, string? Fix, string? FixArgument );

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
