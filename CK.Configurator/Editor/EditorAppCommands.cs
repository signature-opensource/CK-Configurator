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
/// of its host (CK.AppBuilder writes it after a successful engine run), the remotes that can send them (its
/// <c>"CrisChannel"</c> section) and the frontiers of its client applications (its <c>"CrisClients"</c> section). The
/// configurator never computes whether a command is handled or accepted: the engines say it. Read on demand, kept by file
/// and write time.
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
    /// A handler, a validator, a configurator... of a command or of an event: a method of the App.
    /// </summary>
    /// <param name="Type">The C# name of its owner class.</param>
    /// <param name="Method">The name of the method.</param>
    /// <param name="Assembly">The name of the assembly of its owner class, null in the description of an older build.</param>
    /// <param name="Parameter">
    /// The C# name of the type of its command, event or part parameter (it identifies an overload), null in the
    /// description of an older build.
    /// </param>
    public sealed record Handler( string Type, string Method, string? Assembly = null, string? Parameter = null );

    /// <summary>
    /// A command of the App.
    /// </summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">"Command", "CommandWithResult"...</param>
    /// <param name="Exposure">"Public", "Internal" or "Private".</param>
    /// <param name="Result">The C# name of its result type, null for a command without result.</param>
    /// <param name="Sensitive">Whether it carries sensitive data.</param>
    /// <param name="AmbientValues">Its ambient value fields.</param>
    /// <param name="Handler">Its handler, null when the App doesn't handle it.</param>
    /// <param name="IncomingValidators">Its incoming validators.</param>
    /// <param name="HandlingValidators">Its handling validators.</param>
    /// <param name="Configurators">Its ambient service configurators.</param>
    /// <param name="Restorers">Its ambient service restorers.</param>
    /// <param name="PostHandlers">Its post handlers.</param>
    /// <param name="Route">The route that receives it from the clients, null when the App has none.</param>
    /// <param name="Remotes">The paths of the remotes that can send it (<see cref="Remote.Commands"/>), ordered.</param>
    /// <param name="Clients">The names of the client applications that can send it (<see cref="Client.Commands"/>), ordered.</param>
    public sealed record Command( string Name,
                                  string Kind,
                                  string Exposure,
                                  string? Result,
                                  bool Sensitive,
                                  IReadOnlyList<string> AmbientValues,
                                  Handler? Handler,
                                  IReadOnlyList<Handler> IncomingValidators,
                                  IReadOnlyList<Handler> HandlingValidators,
                                  IReadOnlyList<Handler> Configurators,
                                  IReadOnlyList<Handler> Restorers,
                                  IReadOnlyList<Handler> PostHandlers,
                                  string? Route,
                                  IReadOnlyList<string> Remotes,
                                  IReadOnlyList<string> Clients );

    /// <summary>
    /// An event of the App.
    /// </summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">"LocalEvent", "RoutedEvent"...</param>
    /// <param name="Exposure">"Public", "Internal" or "Private".</param>
    /// <param name="Handlers">Its handlers.</param>
    public sealed record Event( string Name, string Kind, string Exposure, IReadOnlyList<Handler> Handlers );

    /// <summary>
    /// A remote of a party of the App that has the Cris channel: what its frontier lets it make the App execute.
    /// </summary>
    /// <param name="Path">Its path in the App ("AppIdentity:Remotes:Worker").</param>
    /// <param name="Frontier">The name of its compiled frontier ("AllExchangeable", "Frontier:Who"...).</param>
    /// <param name="IsTemplate">Whether it is a remote template: its instances are declared at run time.</param>
    /// <param name="InsideSystem">Whether it is inside the System, null for a template.</param>
    /// <param name="Commands">
    /// The commands it can send, ordered: the ones of its frontier that the App accepts from it. A template is counted
    /// inside the System (its [Internal] commands reach the App from its instances inside the System only).
    /// </param>
    /// <param name="Refused">The commands named in its frontier that it can't send, with the reason.</param>
    public sealed record Remote( string Path,
                                 string Frontier,
                                 bool IsTemplate,
                                 bool? InsideSystem,
                                 IReadOnlyList<string> Commands,
                                 IReadOnlyList<RefusedCommand> Refused );

    /// <summary>
    /// A command named in the frontier of a remote that it can't send (<see cref="Remote.Refused"/>).
    /// </summary>
    /// <param name="Command">The command, as the frontier names it.</param>
    /// <param name="Reason">Why the App doesn't accept it from the remote.</param>
    public sealed record RefusedCommand( string Command, string Reason );

    /// <summary>
    /// A client application of the App that sends Cris commands to its "/.cris" endpoint: what its frontier lets it send.
    /// There is no verdict: a command that the App doesn't handle may be relayed by its host (to an AuthCenter).
    /// </summary>
    /// <param name="Name">Its name ("App").</param>
    /// <param name="Frontier">Its frontier, as it could be written (<c>{ "Types": [ "*, Acme.Front" ] }</c>).</param>
    /// <param name="Filter">The name of its run time filter ("Client:App").</param>
    /// <param name="Commands">The commands it can send, ordered.</param>
    public sealed record Client( string Name, string Frontier, string Filter, IReadOnlyList<string> Commands );

    /// <summary>
    /// The description read in a file.
    /// </summary>
    /// <param name="Date">The write time of the file (UTC).</param>
    /// <param name="Commands">The commands, ordered by name.</param>
    /// <param name="Events">The events, ordered by name.</param>
    /// <param name="Remotes">The remotes that have the Cris channel, ordered by path.</param>
    /// <param name="Clients">The client applications that send Cris commands, ordered by name.</param>
    /// <param name="Error">The reason why the file can't be read (no command then), null when it is read.</param>
    public sealed record Description( DateTime Date,
                                      IReadOnlyList<Command> Commands,
                                      IReadOnlyList<Event> Events,
                                      IReadOnlyList<Remote> Remotes,
                                      IReadOnlyList<Client> Clients,
                                      string? Error );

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
            // The remotes (CK.AppIdentity.Cris.Engine): no section, no Cris channel. Their commands are the ones that
            // their frontier accepts, from inside the System or from outside.
            var channel = root["CrisChannel"] as JsonObject;
            var frontiers = Items( channel?["Frontiers"] )
                            .Select( f => (Name: Text( f["Name"] ) ?? Throw.CKException<string>( "A frontier has no name." ),
                                           Inside: Texts( f["AcceptedFromInside"] ),
                                           Outside: Texts( f["AcceptedFromOutside"] )) )
                            .ToDictionary( f => f.Name, StringComparer.Ordinal );
            var remotes = Items( channel?["Remotes"] )
                          .Select( r =>
                          {
                              var path = Text( r["Remote"] ) ?? Throw.CKException<string>( "A remote has no path." );
                              var frontier = Text( r["Frontier"] ) ?? Throw.CKException<string>( $"The remote '{path}' has no frontier." );
                              if( !frontiers.TryGetValue( frontier, out var f ) )
                              {
                                  Throw.CKException( $"The frontier '{frontier}' of the remote '{path}' is not described." );
                              }
                              var insideSystem = r["InsideSystem"]?.GetValue<bool>();
                              return new Remote( path,
                                                 frontier,
                                                 r["IsTemplate"]?.GetValue<bool>() ?? false,
                                                 insideSystem,
                                                 (insideSystem ?? true ? f.Inside : f.Outside).Order( StringComparer.Ordinal ).ToList(),
                                                 Items( r["Refused"] ).Select( x => new RefusedCommand( Text( x["Command"] ) ?? "", Text( x["Reason"] ) ?? "" ) )
                                                                      .ToList() );
                          } )
                          .OrderBy( r => r.Path, StringComparer.Ordinal )
                          .ToList();
            var senders = remotes.SelectMany( r => r.Commands.Select( c => (Command: c, Remote: r.Path) ) )
                                 .ToLookup( x => x.Command, x => x.Remote, StringComparer.Ordinal );
            // The client applications (CK.Cris.AspNet.Engine): no section, no client sends Cris commands.
            var clients = Items( (root["CrisClients"] as JsonObject)?["Clients"] )
                          .Select( c =>
                          {
                              var name = Text( c["Name"] ) ?? Throw.CKException<string>( "A client has no name." );
                              return new Client( name,
                                                 Text( c["Frontier"] ) ?? Throw.CKException<string>( $"The client '{name}' has no frontier." ),
                                                 Text( c["Filter"] ) ?? "",
                                                 Texts( c["Commands"] ).Order( StringComparer.Ordinal ).ToList() );
                          } )
                          .OrderBy( c => c.Name, StringComparer.Ordinal )
                          .ToList();
            var clientSenders = clients.SelectMany( c => c.Commands.Select( x => (Command: x, Client: c.Name) ) )
                                       .ToLookup( x => x.Command, x => x.Client, StringComparer.Ordinal );
            // An App without Cris (no section): no command.
            var cris = root["Cris"] as JsonObject;
            var commands = Items( cris?["Commands"] )
                           .Select( c => new Command( Text( c["Name"] ) ?? Throw.CKException<string>( "A command has no name." ),
                                                      Text( c["Kind"] ) ?? "",
                                                      Text( c["Exposure"] ) ?? "",
                                                      Text( c["Result"] ),
                                                      c["Sensitive"]?.GetValue<bool>() ?? false,
                                                      Texts( c["AmbientValues"] ),
                                                      ReadHandler( c["Handler"] ),
                                                      Handlers( c["IncomingValidators"] ),
                                                      Handlers( c["HandlingValidators"] ),
                                                      Handlers( c["Configurators"] ),
                                                      Handlers( c["Restorers"] ),
                                                      Handlers( c["PostHandlers"] ),
                                                      Text( c["Route"] ),
                                                      senders[Text( c["Name"] )!].ToList(),
                                                      clientSenders[Text( c["Name"] )!].ToList() ) )
                           .OrderBy( c => c.Name, StringComparer.Ordinal )
                           .ToList();
            var events = Items( cris?["Events"] )
                         .Select( e => new Event( Text( e["Name"] ) ?? Throw.CKException<string>( "An event has no name." ),
                                                  Text( e["Kind"] ) ?? "",
                                                  Text( e["Exposure"] ) ?? "",
                                                  Handlers( e["Handlers"] ) ) )
                         .OrderBy( e => e.Name, StringComparer.Ordinal )
                         .ToList();
            return new Description( date, commands, events, remotes, clients, null );
        }
        catch( Exception ex )
        {
            return new Description( date, [], [], [], [], $"'{file}' can't be read: {ex.Message}" );
        }

        static IEnumerable<JsonObject> Items( JsonNode? n ) => n is JsonArray a ? a.OfType<JsonObject>() : [];

        // An older build describes the validators and the other methods by their "Type.Method".
        static Handler? ReadHandler( JsonNode? n )
        {
            if( n is JsonObject h ) return new Handler( Text( h["Type"] ) ?? "", Text( h["Method"] ) ?? "", Text( h["Assembly"] ), Text( h["Parameter"] ) );
            if( Text( n ) is not string s ) return null;
            int dot = s.LastIndexOf( '.' );
            return dot < 0 ? new Handler( "", s ) : new Handler( s[..dot], s[(dot + 1)..] );
        }

        static IReadOnlyList<Handler> Handlers( JsonNode? n ) => n is JsonArray a ? a.Select( ReadHandler ).OfType<Handler>().ToList() : [];

        static string? Text( JsonNode? n ) => n is JsonValue v && v.TryGetValue<string>( out var s ) ? s : null;

        static IReadOnlyList<string> Texts( JsonNode? n ) => n is JsonArray a ? a.Select( Text ).OfType<string>().ToList() : [];
    }
}
