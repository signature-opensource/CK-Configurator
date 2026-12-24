using CK.Configurator.Catalog;
using CK.Setup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CK.Configurator;

/// <summary>
/// The architecture of the System in a view, as the parties see it (the "Partytecture"): the AppContexts with their
/// configured real objects, the parties of their Apps with their clients and their tenant domains, and the connections
/// between the parties with the Cris frontier of each end. The frontiers are the ones of the configuration (written or
/// taken from a "Defaults"); their number of commands is the one of the last build (<see cref="EditorAppCommands"/>): the
/// configurator never computes it. The CKonf plugins draw the sections that they know (<see cref="EditorPluginReports"/>):
/// a real object of an AppContext, or a badge on the party, the client or the tenant domain that has the section.
/// </summary>
static class EditorPartytecture
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;
    const string _allExchangeable = "AllExchangeable";

    /// <summary>
    /// Computes the architecture of a view.
    /// </summary>
    /// <param name="central">The central configuration (its AppContexts and their Apps).</param>
    /// <param name="nodes">The properties of the view, typed when the catalog is opened.</param>
    /// <param name="parties">The parties and the connections of the view.</param>
    /// <param name="readBuild">Reads the last build of an App: null when it was never built.</param>
    /// <param name="reports">The reports of the CKonf plugins on the sections of the view.</param>
    /// <param name="realObjectApps">The paths of the Apps that have a real object, by the path of its section.</param>
    /// <returns>The architecture.</returns>
    public static PartytectureData Compute( CentralConfiguration central,
                                            IReadOnlyList<EditorNodeData> nodes,
                                            EditorParties.Result parties,
                                            Func<CentralApp, (EditorAppCommands.Description Description, bool IsOutdated)?> readBuild,
                                            IReadOnlyList<SectionReport> reports,
                                            IReadOnlyDictionary<string, IReadOnlyList<string>> realObjectApps )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin != EditorTree.RemovedOrigin && n.Kind != EditorAnnotations.AbsentKind ) byPath[n.Path] = n;
        }
        var children = byPath.Values.Where( n => n.Path.Length > n.Name.Length )
                                    .ToLookup( n => n.Path[..^(n.Name.Length + 1)], StringComparer.OrdinalIgnoreCase );
        var connected = parties.Connections.ToDictionary( c => c.Path, StringComparer.OrdinalIgnoreCase );
        var drawings = new Dictionary<string, ReportDrawing>( StringComparer.OrdinalIgnoreCase );
        foreach( var r in reports )
        {
            if( r.Drawing != null ) drawings.TryAdd( r.Path, r.Drawing );
        }
        // The badges are in document order, the ones of the inherited sections last.
        var drawn = nodes.Where( n => drawings.ContainsKey( n.Path ) && byPath.ContainsKey( n.Path ) ).Select( n => n.Path ).ToList();
        drawn.AddRange( drawings.Keys.Except( nodes.Select( n => n.Path ), StringComparer.OrdinalIgnoreCase ) );
        var appContexts = new List<PartytectureAppContextData>();
        var connections = new List<PartytectureConnectionData>();
        // The remotes that are the other side of a connection that is already there.
        var done = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        // The ends first: a connection needs the ones of its two Apps.
        var ends = new Dictionary<string, PartytectureEndData>( StringComparer.OrdinalIgnoreCase );
        var levels = new List<(string Party, EditorNodeData Remote)>();
        foreach( var c in central.AppContexts )
        {
            var path = $"{CentralConfiguration.AppContextsKey}:{c.Name}";
            var realObjects = children[path].Where( n => n.Role == "RealObject" && n.Kind != EditorAppSets.ImplicitKind && n.Value != "false" )
                                            .Select( n => new PartytectureItemData( n.Path, n.Name, drawings.GetValueOrDefault( n.Path ), realObjectApps.GetValueOrDefault( n.Path ) ?? [] ) )
                                            .ToList();
            appContexts.Add( new PartytectureAppContextData( path, c.Name, realObjects, c.Apps.Select( ReadParty ).ToList() ) );
        }
        foreach( var (party, remote) in levels )
        {
            if( done.Contains( remote.Path ) ) continue;
            var from = ends[remote.Path];
            if( !connected.TryGetValue( remote.Path, out var connection ) )
            {
                connections.Add( new PartytectureConnectionData( from, new PartytectureEndData( null, null, null ), remote.Name, false ) );
                continue;
            }
            // The other side: its party is the App that the remote is. An App that is a remote of itself is an error of its own.
            var reverse = connection.ReversePaths.FirstOrDefault( ends.ContainsKey );
            if( reverse != null ) done.Add( reverse );
            connections.Add( new PartytectureConnectionData( from,
                                                             reverse != null ? ends[reverse] : new PartytectureEndData( connection.AppPath, null, null ),
                                                             null,
                                                             connection.IsReverseMissing ) );
        }
        return new PartytectureData( appContexts, connections );

        PartytecturePartyData ReadParty( CentralApp app )
        {
            var appPath = ConfiguratorEditorService.DocumentPath( app );
            var identity = $"{appPath}:AppIdentity";
            var build = readBuild( app );
            var party = parties.Parties.First( p => p.AppPath.Equals( appPath, _comparison ) );
            AddRemotes( appPath, identity );
            var tenants = new List<PartytectureTenantData>();
            foreach( var t in Entries( $"{identity}:Tenants" ) )
            {
                AddRemotes( t.Path, t.Path );
                tenants.Add( new PartytectureTenantData( t.Path, t.Name, t.Name.Contains( '{' ), ReadInt( $"{t.Path}:MaxInstanceCount" ), ReadClients( t.Path, null ), ReadBadges( $"{t.Path}:Local" ) ) );
            }
            return new PartytecturePartyData( appPath,
                                              party.Party,
                                              party.Domain,
                                              party.IsFleet,
                                              ReadInt( $"{appPath}:InstanceCount" ) ?? ReadList( $"{appPath}:Instances" )?.Count,
                                              ReadInt( $"{appPath}:MaxInstanceCount" ),
                                              build?.Description.Date,
                                              ReadClients( identity, build ),
                                              tenants,
                                              ReadBadges( appPath, $"{identity}:Tenants", $"{identity}:Remotes" ) );

            void AddRemotes( string owner, string level )
            {
                foreach( var r in Entries( $"{level}:Remotes" ) )
                {
                    levels.Add( (owner, r) );
                    var relative = r.Path[(appPath.Length + 1)..];
                    var commands = build?.Description.Remotes.FirstOrDefault( x => x.Path.Equals( relative, _comparison ) )?.Commands;
                    ends[r.Path] = new PartytectureEndData( owner, r.Path, ReadFrontier( r.Path, "CrisChannel", commands?.Count, build?.IsOutdated ?? false ) );
                }
            }
        }

        // The build describes the clients of the App by their name: the ones of its tenant domains have no count.
        IReadOnlyList<PartytectureClientData> ReadClients( string level, (EditorAppCommands.Description Description, bool IsOutdated)? build )
            => Entries( $"{level}:Local:PartyClient" )
               .Select( c =>
               {
                   var commands = build?.Description.Clients.FirstOrDefault( x => x.Name.Equals( c.Name, _comparison ) )?.Commands;
                   return new PartytectureClientData( c.Path, c.Name, ReadFrontier( c.Path, "Cris", commands?.Count, build?.IsOutdated ?? false ), ReadBadges( c.Path ) );
               } )
               .ToList();

        // The drawn sections at or below a path: the ones of the clients are theirs, and so are the excluded paths. The
        // section of a "Defaults" is not one of the party.
        IReadOnlyList<PartytectureBadgeData> ReadBadges( string owner, params string[] excluded )
            => drawn.Where( p => IsIn( p, owner )
                                 && !excluded.Any( e => IsIn( p, e ) )
                                 && !p.AsSpan( owner.Length ).Contains( ":PartyClient:", _comparison )
                                 && !p.AsSpan( owner.Length ).Contains( ":Defaults:", _comparison ) )
                    .Select( p => new PartytectureBadgeData( p, drawings[p], InheritedFrom( p ) ) )
                    .ToList();

        // The nearest level that writes a section that is not written at its path: null when it is written there (or
        // nowhere: a feature that is active by default).
        string? InheritedFrom( string path )
            => EditorLevels.Of( path ).FirstOrDefault( l => byPath.TryGetValue( l, out var n ) && n.Kind != EditorAppSets.ImplicitKind ) is { } level
               && !level.Equals( path, _comparison )
                    ? level
                    : null;

        static bool IsIn( string path, string owner )
            => path.StartsWith( owner, _comparison ) && (path.Length == owner.Length || path[owner.Length] == ':');

        // The frontier of a remote (of its Cris channel) or of a client (of its Cris feature), null when it has no Cris.
        PartytectureFrontierData? ReadFrontier( string owner, string feature, int? count, bool isOutdated )
        {
            var section = Nearest( $"{owner}:{feature}" );
            if( section?.Value == "false" || (section == null && count == null) ) return null;
            var written = $"{owner}:{feature}:Frontier";
            var path = byPath.TryGetValue( written, out var own ) && own.Kind != "Null" ? own.Path : owner;
            string? name = null;
            string? text = null;
            if( Nearest( written ) is { } frontier )
            {
                var types = ReadList( $"{frontier.Path}:Types" ) ?? [];
                var excluded = ReadList( $"{frontier.Path}:ExcludedTypes" ) ?? [];
                text = string.Join( '\n', types.Concat( excluded.Select( e => $"- {e}" ) ) );
                if( types.Count == 1 && excluded.Count == 0 ) name = ShortName( types[0] );
            }
            return new PartytectureFrontierData( path, name, name == _allExchangeable, text, count, count != null && isOutdated );
        }

        // The nearest level that has a property (a "Defaults").
        EditorNodeData? Nearest( string path )
            => EditorLevels.Of( path ).Select( l => byPath.GetValueOrDefault( l ) ).FirstOrDefault( n => n != null && n.Kind != "Null" );

        // The active entries of a dictionary of remotes, tenants or clients: not its "Defaults" nor its "$" keys.
        IEnumerable<EditorNodeData> Entries( string path )
            => children[path].Where( n => !n.Name.Equals( "Defaults", _comparison )
                                          && !n.Name.StartsWith( '$' )
                                          && (n.Kind is "Object" or EditorAppSets.ImplicitKind || (n.Kind == "Boolean" && n.Value == "true")) );

        int? ReadInt( string path ) => byPath.TryGetValue( path, out var n ) && int.TryParse( n.Value, out var i ) ? i : null;

        IReadOnlyList<string>? ReadList( string path )
        {
            if( !byPath.TryGetValue( path, out var n ) || n.Kind != "Array" || n.Value == null ) return null;
            try
            {
                // The source text of the value: it may have comments.
                return JsonSerializer.Deserialize<List<JsonElement>>( n.Value, _jsonOptions )?.Select( e => e.ToString() ).ToList();
            }
            catch( JsonException )
            {
                return null;
            }
        }
    }

    static readonly JsonSerializerOptions _jsonOptions = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // "AllExchangeable", a named frontier, "CK.IO.Actor" for "*, CK.IO.Actor", "ICommand" for "Some.ICommand, Some.Assembly".
    static string ShortName( string type )
    {
        int comma = type.IndexOf( ',' );
        if( comma < 0 ) return type;
        var name = type[..comma].Trim();
        return name == "*" ? type[(comma + 1)..].Trim() : name[(name.LastIndexOf( '.' ) + 1)..];
    }
}

/// <summary>
/// The architecture of the System in a view (<see cref="ConfiguratorEditorService.GetPartytectureAsync"/>).
/// </summary>
/// <param name="AppContexts">The AppContexts, in document order.</param>
/// <param name="Connections">The connections of the parties, in document order.</param>
public sealed record PartytectureData( IReadOnlyList<PartytectureAppContextData> AppContexts, IReadOnlyList<PartytectureConnectionData> Connections );

/// <summary>
/// An AppContext.
/// </summary>
/// <param name="Path">Its path ("AppContexts:Front").</param>
/// <param name="Name">Its name.</param>
/// <param name="RealObjects">Its configured real objects (known once the catalog is opened).</param>
/// <param name="Parties">The parties of its Apps.</param>
public sealed record PartytectureAppContextData( string Path,
                                                 string Name,
                                                 IReadOnlyList<PartytectureItemData> RealObjects,
                                                 IReadOnlyList<PartytecturePartyData> Parties );

/// <summary>
/// A configured real object of an AppContext.
/// </summary>
/// <param name="Path">Its path ("AppContexts:Auth3:SqlServer").</param>
/// <param name="Name">Its name.</param>
/// <param name="Drawing">How its CKonf plugin draws it, null without a plugin.</param>
/// <param name="AppPaths">The Apps that have it, empty when it is unknown (no plugin analyzes it).</param>
public sealed record PartytectureItemData( string Path, string Name, ReportDrawing? Drawing, IReadOnlyList<string> AppPaths );

/// <summary>
/// A section of a party, of a client or of a tenant domain that a CKonf plugin draws.
/// </summary>
/// <param name="Path">The path of the section.</param>
/// <param name="Drawing">Its drawing.</param>
/// <param name="InheritedFrom">The path of the nearest section that writes it (in a "Defaults") when the owner doesn't, null otherwise.</param>
public sealed record PartytectureBadgeData( string Path, ReportDrawing Drawing, string? InheritedFrom );

/// <summary>
/// The party of an App.
/// </summary>
/// <param name="AppPath">The path of the App.</param>
/// <param name="Name">Its party name ("$Front").</param>
/// <param name="Domain">Its domain, null without a domain.</param>
/// <param name="IsFleet">Whether it is a fleet.</param>
/// <param name="InstanceCount">The number of configured instances of a fleet.</param>
/// <param name="MaxInstanceCount">The bound of an Opened fleet.</param>
/// <param name="BuiltAt">The date of its last build in the view (UTC), null when it was never built: it has no count.</param>
/// <param name="Clients">Its clients.</param>
/// <param name="Tenants">Its tenant domains.</param>
/// <param name="Badges">Its drawn sections (not the ones of its clients and of its tenant domains).</param>
public sealed record PartytecturePartyData( string AppPath,
                                            string Name,
                                            string? Domain,
                                            bool IsFleet,
                                            int? InstanceCount,
                                            int? MaxInstanceCount,
                                            DateTime? BuiltAt,
                                            IReadOnlyList<PartytectureClientData> Clients,
                                            IReadOnlyList<PartytectureTenantData> Tenants,
                                            IReadOnlyList<PartytectureBadgeData> Badges );

/// <summary>
/// A client of a party.
/// </summary>
/// <param name="Path">Its path.</param>
/// <param name="Name">Its name.</param>
/// <param name="Frontier">What its code can send, null when it has no Cris.</param>
/// <param name="Badges">Its drawn sections.</param>
public sealed record PartytectureClientData( string Path, string Name, PartytectureFrontierData? Frontier, IReadOnlyList<PartytectureBadgeData> Badges );

/// <summary>
/// A tenant domain of an App, or a tenant template.
/// </summary>
/// <param name="Path">Its path.</param>
/// <param name="Name">Its party name without its '$' (its key).</param>
/// <param name="IsTemplate">Whether it is a template ("{Name}").</param>
/// <param name="MaxInstanceCount">The bound of an Opened template.</param>
/// <param name="Clients">Its clients.</param>
/// <param name="Badges">Its drawn sections (not the ones of its clients).</param>
public sealed record PartytectureTenantData( string Path,
                                             string Name,
                                             bool IsTemplate,
                                             int? MaxInstanceCount,
                                             IReadOnlyList<PartytectureClientData> Clients,
                                             IReadOnlyList<PartytectureBadgeData> Badges );

/// <summary>
/// A connection between two parties.
/// </summary>
/// <param name="From">The end of the party that declares it (the first one in document order).</param>
/// <param name="To">The other end.</param>
/// <param name="ExternalName">The name of the other party when it is outside the solution, null otherwise.</param>
/// <param name="IsOneSided">Whether the other App doesn't have its side: an error.</param>
public sealed record PartytectureConnectionData( PartytectureEndData From, PartytectureEndData To, string? ExternalName, bool IsOneSided );

/// <summary>
/// The end of a connection at a party.
/// </summary>
/// <param name="PartyPath">The path of the App or of the tenant domain, null for a party outside the solution.</param>
/// <param name="RemotePath">The path of the remote, in this party, that is the party of the other end; null when it has none.</param>
/// <param name="Frontier">What the other party can send to this one, null when the remote has no Cris channel.</param>
public sealed record PartytectureEndData( string? PartyPath, string? RemotePath, PartytectureFrontierData? Frontier );

/// <summary>
/// A Cris frontier.
/// </summary>
/// <param name="Path">The path to select: the frontier when its owner writes it, otherwise its owner (it is inherited).</param>
/// <param name="Name">Its short name when it has a single type or named frontier, null otherwise.</param>
/// <param name="IsAll">Whether it is "AllExchangeable".</param>
/// <param name="Text">Its types, one per line (the excluded ones after a "- "), null when it is not configured.</param>
/// <param name="Count">The number of commands that it lets through in the last build, null when it is unknown.</param>
/// <param name="IsOutdated">Whether the configuration changed since this build.</param>
public sealed record PartytectureFrontierData( string Path, string? Name, bool IsAll, string? Text, int? Count, bool IsOutdated );
