using CK.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace CK.Configurator;

/// <summary>
/// The commands of an App as its last build describes them: the <c>"Cris"</c> section of the <c>"architecture.json"</c>
/// of its host (CK.AppBuilder writes it after a successful engine run). The configurator never computes whether a command
/// is handled: the Cris engine says it. Read on demand, kept by file and write time.
/// </summary>
public sealed class EditorAppCommands
{
    internal EditorAppCommands() { }

    /// <summary>
    /// The name of the description of an App, in the folder of its host.
    /// </summary>
    public const string FileName = "architecture.json";

    readonly Lock _lock = new();
    readonly Dictionary<string, (DateTime Date, Description Description)> _cache = new( StringComparer.OrdinalIgnoreCase );

    /// <summary>
    /// A command of the App.
    /// </summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">"Command", "CommandWithResult"...</param>
    /// <param name="Exposure">"Public", "Internal" or "Private".</param>
    /// <param name="Result">The C# name of its result type, null for a command without result.</param>
    /// <param name="Sensitive">Whether it carries sensitive data.</param>
    /// <param name="AmbientValues">Its ambient value fields.</param>
    /// <param name="Handler">Its handler ("Type.Method"), null when the App doesn't handle it.</param>
    /// <param name="IncomingValidators">Its incoming validators.</param>
    /// <param name="HandlingValidators">Its handling validators.</param>
    /// <param name="Configurators">Its ambient service configurators.</param>
    /// <param name="Restorers">Its ambient service restorers.</param>
    /// <param name="PostHandlers">Its post handlers.</param>
    /// <param name="Route">The route that receives it from the clients, null when the App has none.</param>
    public sealed record Command( string Name,
                                  string Kind,
                                  string Exposure,
                                  string? Result,
                                  bool Sensitive,
                                  IReadOnlyList<string> AmbientValues,
                                  string? Handler,
                                  IReadOnlyList<string> IncomingValidators,
                                  IReadOnlyList<string> HandlingValidators,
                                  IReadOnlyList<string> Configurators,
                                  IReadOnlyList<string> Restorers,
                                  IReadOnlyList<string> PostHandlers,
                                  string? Route );

    /// <summary>
    /// An event of the App.
    /// </summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">"LocalEvent", "RoutedEvent"...</param>
    /// <param name="Exposure">"Public", "Internal" or "Private".</param>
    /// <param name="Handlers">Its handlers ("Type.Method").</param>
    public sealed record Event( string Name, string Kind, string Exposure, IReadOnlyList<string> Handlers );

    /// <summary>
    /// The description read in a file.
    /// </summary>
    /// <param name="Date">The write time of the file (UTC).</param>
    /// <param name="Commands">The commands, ordered by name.</param>
    /// <param name="Events">The events, ordered by name.</param>
    /// <param name="Error">The reason why the file can't be read (no command then), null when it is read.</param>
    public sealed record Description( DateTime Date, IReadOnlyList<Command> Commands, IReadOnlyList<Event> Events, string? Error );

    /// <summary>
    /// Reads the description of an App.
    /// </summary>
    /// <param name="hostFolder">The folder of its host.</param>
    /// <returns>The description, null when the App has never been built (no file).</returns>
    internal Description? Read( string hostFolder )
    {
        var file = Path.Combine( hostFolder, FileName );
        if( !File.Exists( file ) ) return null;
        var date = File.GetLastWriteTimeUtc( file );
        lock( _lock )
        {
            if( _cache.TryGetValue( file, out var c ) && c.Date == date ) return c.Description;
        }
        var d = Parse( file, date );
        lock( _lock )
        {
            _cache[file] = (date, d);
        }
        return d;
    }

    static Description Parse( string file, DateTime date )
    {
        try
        {
            var root = JsonNode.Parse( File.ReadAllText( file ) ) as JsonObject
                       ?? Throw.CKException<JsonObject>( "It is not a JSON object." );
            // An App without Cris (no section): no command.
            var cris = root["Cris"] as JsonObject;
            var commands = Items( cris?["Commands"] )
                           .Select( c => new Command( Text( c["Name"] ) ?? Throw.CKException<string>( "A command has no name." ),
                                                      Text( c["Kind"] ) ?? "",
                                                      Text( c["Exposure"] ) ?? "",
                                                      Text( c["Result"] ),
                                                      c["Sensitive"]?.GetValue<bool>() ?? false,
                                                      Texts( c["AmbientValues"] ),
                                                      c["Handler"] is JsonObject h ? $"{Text( h["Type"] )}.{Text( h["Method"] )}" : null,
                                                      Texts( c["IncomingValidators"] ),
                                                      Texts( c["HandlingValidators"] ),
                                                      Texts( c["Configurators"] ),
                                                      Texts( c["Restorers"] ),
                                                      Texts( c["PostHandlers"] ),
                                                      Text( c["Route"] ) ) )
                           .OrderBy( c => c.Name, StringComparer.Ordinal )
                           .ToList();
            var events = Items( cris?["Events"] )
                         .Select( e => new Event( Text( e["Name"] ) ?? Throw.CKException<string>( "An event has no name." ),
                                                  Text( e["Kind"] ) ?? "",
                                                  Text( e["Exposure"] ) ?? "",
                                                  Texts( e["Handlers"] ) ) )
                         .OrderBy( e => e.Name, StringComparer.Ordinal )
                         .ToList();
            return new Description( date, commands, events, null );
        }
        catch( Exception ex )
        {
            return new Description( date, [], [], $"'{file}' can't be read: {ex.Message}" );
        }

        static IEnumerable<JsonObject> Items( JsonNode? n ) => n is JsonArray a ? a.OfType<JsonObject>() : [];

        static string? Text( JsonNode? n ) => n is JsonValue v && v.TryGetValue<string>( out var s ) ? s : null;

        static IReadOnlyList<string> Texts( JsonNode? n ) => n is JsonArray a ? a.Select( Text ).OfType<string>().ToList() : [];
    }
}
