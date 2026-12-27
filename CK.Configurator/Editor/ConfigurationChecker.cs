using CK.Configurator.Catalog;
using CK.Core;
using CK.Setup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The static checks of a central configuration (the first layer of the validation of the editor): the properties of
/// the document are typed by the catalog (their <see cref="EditorNodeData.Role"/>) and checked with the rules of the
/// build, without running anything.
/// <list type="bullet">
///   <item>
///   The structure: the root keys (<c>$schema</c>, <c>$configurator</c>, <c>Deployment</c>, <c>Domain</c>,
///   <c>GlobalDomainPrefix</c>, <c>AppContexts</c>, <c>Defaults</c> and the keys that the packages declare:
///   <c>[assembly: CentralConfigurationKey]</c>), the keys of an AppContext (its structural keys, <c>RootPath</c>,
///   <c>App</c> and <c>Apps</c>: <see cref="AppContextConfiguration.StructuralKeys"/>; its other keys are its
///   configurable real objects, by their name), the root keys of an App (its structural keys:
///   <see cref="AppContextConfiguration.AppStructuralKeys"/>; its configurable singletons, by their name, "AppIdentity"
///   included; the sections of the host that the packages declare,
///   <c>[assembly: ConfigurationHostSection]</c>). Another root key of an App is a warning: the build doesn't judge it, the
///   host reads it.
///   </item>
///   <item>
///   The configurable real objects of an AppContext (<c>[ConfigurableRealObject]</c>: a root key of the AppContext) and
///   the configurable singletons of an App (<c>[ConfigurableSingleton]</c>: a root key of the App) have no activation:
///   <c>true</c> or a section, <c>false</c> is an error. A root key of an AppContext that is no real object of the
///   catalog is a warning (the build refuses it unless a package of the AppContext declares it); a real object in an App
///   and a singleton in an AppContext are errors.
///   </item>
///   <item>
///   The configurator never guesses the most specialized type of a real object or of a singleton (the catalog holds every
///   package, not the type set of an App): the keys of the type that declares the name are checked strictly against its
///   schema; a key that exists only in specializations is a warning that names them and their packages ("valid only if
///   the AppContext holds it"), its value is checked against the schema of each of them (an error when none accepts
///   it); a key in none is an error.
///   </item>
///   <item>
///   The descriptions drive: a section is checked against the JSON Schema of its model (<see cref="SchemaChecker"/>), the
///   "AppIdentity" singleton included. A key that a model with slots (<c>x-ck-slots</c>: a party, a client) doesn't
///   describe is a slot: the configurable type whose parent section kind and section key it is (<see cref="ConfigurableType.ParentSectionKind"/>,
///   <see cref="ConfigurableType.SectionKey"/>), a party feature or a client feature; a key of a model with entries
///   (<c>x-ck-entries</c>: the clients of "PartyClient") is an entry; the top-level keys of a "Defaults" are the keys that
///   the sections below read (the properties of their models and their slots).
///   </item>
///   <item>
///   The configurable types: a party feature, a client feature and their options must be
///   known by the catalog (a key of a party that is no feature is left to the run time by the build: a warning); an
///   option under another owner is a warning; a configurable type is <c>true</c>, <c>false</c> or a section, <c>false</c>
///   turns a type off (on an opt-in type, it is what the switch of the form writes: nothing to say).
///   </item>
///   <item>
///   The requirements of a declared feature (R1): a required feature or abstraction (an interface that a feature
///   implements) must be in its scope (a client, the party; for a client, its party too), as the build and the run time
///   check them; a missing one is an error, with the fix <see cref="EditorProblemData.DeclareFix"/> (R2).
///   </item>
///   <item>
///   The required types of the options ("only with it", as the build selects the options): an option enabled explicitly
///   that requires a disabled type (another option of its owner, a party feature or a client feature) is an error; an opt-out option that is not declared is disabled with it (an information on its owner), and so are
///   the options that require it in turn. A declaration is looked up as the run time does: in the party (or the client),
///   then in the "Defaults" above it (<see cref="EditorLevels"/>), the central "Defaults:App" merged under each App.
///   </item>
///   <item>
///   The syntax of <c>"$LOCK"</c> (levels "Compile", "Init" or "Run"), <c>"$PER_DEPLOYMENT"</c> (an array of paths) and
///   <c>{ "$SECRET": "..." }</c> (the only key of its object, a valid name or <c>"(auto)"</c>, the automatic name); an
///   optional handle (<c>"$SECRET?"</c>: the code decides, a nullable property) and a secret of a type written as a
///   plain value are errors.
///   </item>
///   <item>
///   The sealed sections (<c>"SealedSection": true</c>, the rule of CK.ConfigurationReader's reader): a section or a value
///   whose levels (<see cref="EditorLevels"/>) have a sealed farther level is an error; a "SealedSection" that is not a
///   boolean is an error. Only a section of a "Defaults" can be sealed: elsewhere (nothing is nearer) it is an error,
///   and so is a sealed <c>"Defaults:App"</c> (every App is a nearer level of it: CK.Engine.Configuration's projection).
///   </item>
///   <item>
///   The Cris frontiers (the sections of the model <c>CK.Cris.CrisFrontierConfiguration</c>): the same frontier written
///   twice in an App is an information: a named frontier to be. What a frontier is (its entries, the commands of a client)
///   is the analysis of the CKonf plugins of the profile (<see cref="EditorPluginReports"/>), as the build reads it.
///   </item>
///   <item>
///   The spaces of a client (DS5, as the build checks them): a type of its <c>"Types"</c> that is in a space
///   (<see cref="TypeAnalysis.Spaces"/>) must be in the spaces of its client features (<see cref="ConfigurableType.Space"/>);
///   an uncovered one is an error, with the fix that declares the feature (<see cref="EditorProblemData.DeclareFix"/>).
///   </item>
/// </list>
/// The keys of a section are free (a section is not declared yet, unless its type has a configuration model).
/// </summary>
public static class ConfigurationChecker
{
    /// <summary>
    /// The reserved key that seals a section (the <c>ConfigurationModelReader.SealedSectionKey</c> of CK.ConfigurationReader).
    /// </summary>
    public const string SealedSectionKey = "SealedSection";

    // "$PER_DEPLOYMENT" markers are accepted on any object (CentralDeployment.PerDeploymentKey). "Domain" and
    // "GlobalDomainPrefix" are the central configuration's own keys (the domain of the solution): no contributor claims them.
    static readonly HashSet<string> _rootKeys = new( StringComparer.OrdinalIgnoreCase )
    {
        "$schema", "$configurator", "$PER_DEPLOYMENT", "Deployment", "AppContexts", "Defaults",
        CentralConfiguration.DomainKey, CentralConfiguration.GlobalDomainPrefixKey
    };
    // The structural keys of an AppContext and of an App are the App builder's (AppContextConfiguration.StructuralKeys and
    // AppStructuralKeys: published once). The other root keys of an App are its configurable singletons, by their name
    // ("AppIdentity" included: its parties, their features and their clients are the slots and the entries of its
    // model), and the host sections that the packages declare ([assembly: ConfigurationHostSection]).
    static readonly HashSet<string> _lockLevels = new( StringComparer.Ordinal ) { "\"Compile\"", "\"Init\"", "\"Run\"" };

    /// <summary>
    /// Checks the properties of a document with a catalog.
    /// </summary>
    /// <param name="nodes">The properties of the document, in document order.</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The typed properties and the problems.</returns>
    /// <param name="isDeployment">True for the merged view of a deployment: its <c>"$BASE"</c> root key is accepted.</param>
    /// <param name="implicitFeatures">
    /// The party features that are active in a party without being written there, by the path of the party
    /// (<see cref="EditorAppSets.ImplicitFeatures"/>): they are checked as declared features (their requirements and their
    /// options), as the build and the run time do. In a party that is there, a feature that is neither written nor active
    /// without being written is not active (its App doesn't have it, even opt-out); without it, an opt-out feature that is
    /// not written is active.
    /// </param>
    public static (IReadOnlyList<EditorNodeData> Nodes, IReadOnlyList<EditorProblemData> Problems) Check( IReadOnlyList<EditorNodeData> nodes,
                                                                                                         CatalogModel catalog,
                                                                                                         bool isDeployment = false,
                                                                                                         IReadOnlyDictionary<string, IReadOnlyList<string>>? implicitFeatures = null )
    {
        var c = new Checker( nodes, catalog, isDeployment, implicitFeatures );
        c.Run();
        return (nodes.Select( n => c.Roles.TryGetValue( n.Path, out var r ) ? n with { Role = r.Role, TypeName = r.TypeName } : n ).ToList(),
                c.Problems.Distinct().ToList());
    }

    /// <summary>
    /// Gets the options enabled by default that a requirement disables (the cascade that <see cref="Check"/> reports as
    /// an "Info", as the run time does): the level of each one (the path of its feature in its party or in its client),
    /// the full name of its type and the name of the requirement that is off.
    /// </summary>
    /// <param name="nodes">The properties of the document, in document order.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="implicitFeatures">The party features active in a party without being written there (see <see cref="Check"/>).</param>
    /// <returns>The disabled options.</returns>
    internal static IReadOnlyList<(string LevelPath, string TypeName, string Requirement)> DisabledOptions( IReadOnlyList<EditorNodeData> nodes,
                                                                                                           CatalogModel catalog,
                                                                                                           IReadOnlyDictionary<string, IReadOnlyList<string>>? implicitFeatures )
    {
        var c = new Checker( nodes, catalog, isDeployment: false, implicitFeatures );
        c.Run();
        return c.DisabledOptions;
    }

    /// <summary>
    /// Gets the names of the named frontiers of an App, as the build reads them: the entries of the dictionaries of Cris
    /// frontiers (the model <c>CK.Cris.CrisFrontierConfiguration</c>) found in the levels of the App (its own ones, the
    /// central <c>"Defaults:App"</c>...: <see cref="EditorLevels"/>), ordered.
    /// </summary>
    /// <param name="nodes">The properties of the document, in document order.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="implicitFeatures">The party features active in a party without being written there (see <see cref="Check"/>).</param>
    /// <param name="appPath">The path of the App.</param>
    /// <returns>
    /// Its named frontiers, ordered by name, with their entries (FE4-a): the one of the App when the central
    /// <c>"Defaults:App"</c> has the same name (a frontier is written whole).
    /// </returns>
    internal static IReadOnlyList<EditorNamedFrontier> NamedFrontiers( IReadOnlyList<EditorNodeData> nodes,
                                                                       CatalogModel catalog,
                                                                       IReadOnlyDictionary<string, IReadOnlyList<string>>? implicitFeatures,
                                                                       string appPath )
    {
        var c = new Checker( nodes, catalog, isDeployment: false, implicitFeatures );
        c.Run();
        var inApp = appPath + ":";
        return c.Frontiers.Values
                .Where( f => f.IsEntry && EditorLevels.IsReadBy( Checker.ParentPath( f.Node.Path ), appPath ) )
                .GroupBy( f => f.Node.Name, StringComparer.OrdinalIgnoreCase )
                .Select( g => g.OrderBy( f => f.Node.Path.StartsWith( inApp, StringComparison.OrdinalIgnoreCase ) ? 0 : 1 ).First().Node )
                .Select( n => new EditorNamedFrontier( n.Name, c.Entries( n.Path + ":Types" ), c.Entries( n.Path + ":ExcludedTypes" ) ) )
                .OrderBy( f => f.Name, StringComparer.OrdinalIgnoreCase )
                .ToList();
    }

    /// <summary>
    /// Gets the models of the sections of a view, by their path: the configurable types written as a section or as true (their
    /// configuration model), the sections of nested models and the entries of dictionaries of models. The CKonf plugins
    /// analyze the sections of the models that they know (<see cref="EditorPluginReports"/>).
    /// </summary>
    /// <param name="nodes">The properties of the document, in document order.</param>
    /// <param name="catalog">The catalog.</param>
    /// <param name="implicitFeatures">The party features active in a party without being written there (see <see cref="Check"/>).</param>
    /// <returns>The full names of the models by section path.</returns>
    internal static IReadOnlyDictionary<string, string> SectionModels( IReadOnlyList<EditorNodeData> nodes,
                                                                       CatalogModel catalog,
                                                                       IReadOnlyDictionary<string, IReadOnlyList<string>>? implicitFeatures )
    {
        var c = new Checker( nodes, catalog, isDeployment: false, implicitFeatures );
        c.Run();
        return c.Models;
    }

    sealed class Checker : SchemaChecker.IWalker
    {
        readonly CatalogModel _catalog;
        readonly Dictionary<string, List<EditorNodeData>> _children = new( StringComparer.OrdinalIgnoreCase );
        readonly Dictionary<string, EditorNodeData> _byPath = new( StringComparer.OrdinalIgnoreCase );
        readonly HashSet<string> _centralKeys;
        // The host sections ([assembly: ConfigurationHostSection]).
        readonly HashSet<string> _hostSections;
        readonly bool _isDeployment;
        // The party features active in a party without being written there, by the path of the party.
        readonly IReadOnlyDictionary<string, IReadOnlyList<string>>? _implicit;
        public readonly Dictionary<string, (string Role, string? TypeName)> Roles = new( StringComparer.OrdinalIgnoreCase );
        public readonly List<EditorProblemData> Problems = new();
        // The options enabled by default that a requirement disables (see DisabledOptions).
        public readonly List<(string LevelPath, string TypeName, string Requirement)> DisabledOptions = new();

        public Checker( IReadOnlyList<EditorNodeData> nodes,
                        CatalogModel catalog,
                        bool isDeployment,
                        IReadOnlyDictionary<string, IReadOnlyList<string>>? implicitFeatures )
        {
            _catalog = catalog;
            _isDeployment = isDeployment;
            _implicit = implicitFeatures;
            // The parent of a property is the last one above it at a lower depth (document order): a key may contain ':'
            // (the patterns of a "$LOCK"), its path can't be cut at its last ':'.
            var ancestors = new List<string>();
            foreach( var n in nodes )
            {
                _byPath[n.Path] = n;
                if( ancestors.Count > n.Depth ) ancestors.RemoveRange( n.Depth, ancestors.Count - n.Depth );
                var parent = n.Depth == 0 || ancestors.Count < n.Depth ? ParentPath( n.Path ) : ancestors[n.Depth - 1];
                ancestors.Add( n.Path );
                if( !_children.TryGetValue( parent, out var list ) ) _children.Add( parent, list = new List<EditorNodeData>() );
                list.Add( n );
            }
            _centralKeys = new HashSet<string>( catalog.Packages.SelectMany( p => p.Assembly?.CentralKeys ?? [] ).Select( k => k.Key ),
                                                StringComparer.OrdinalIgnoreCase );
            _hostSections = new HashSet<string>( catalog.Packages.SelectMany( p => p.Assembly?.HostSections ?? [] ).Select( s => s.Name ),
                                                 StringComparer.OrdinalIgnoreCase );
        }

        // A section of a "Defaults": one of its ancestors is a "Defaults" (the "Defaults" itself is a bag, not a section).
        static bool IsInDefaults( string path )
        {
            var segments = path.Split( ':' );
            for( int i = 0; i < segments.Length - 1; ++i )
            {
                if( segments[i].Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) ) return true;
            }
            return false;
        }

        internal static string ParentPath( string path )
        {
            int i = path.LastIndexOf( ':' );
            return i < 0 ? "" : path.Substring( 0, i );
        }

        IReadOnlyList<EditorNodeData> Children( string path ) => _children.TryGetValue( path, out var l ) ? l : [];

        void Error( string path, string message ) => Problems.Add( new EditorProblemData( path, "Error", message ) );
        // A required secret that is missing (R2): its fix writes its handle, the automatic name.
        void MissingSecret( string path, string keyPath, string message ) => Problems.Add( new EditorProblemData( path, "Error", message, Fix: EditorProblemData.ConfigureSecretFix, FixArgument: keyPath ) );
        // Its fix writes the same duration, unambiguously.
        void AmbiguousTimeSpan( string path, string message, string text ) => Problems.Add( new EditorProblemData( path, "Warning", message, Fix: EditorPluginReports.SetValueFix, FixArgument: $"\"{text}\"" ) );
        void BuildOutput( string path, string message ) => Problems.Add( new EditorProblemData( path, "Error", message, Fix: EditorProblemData.RemoveFix ) );
        void Warn( string path, string message ) => Problems.Add( new EditorProblemData( path, "Warning", message ) );

        public void Run()
        {
            foreach( var n in Children( "" ) )
            {
                if( n.Name.Equals( "$configurator", StringComparison.OrdinalIgnoreCase ) ) CheckConfigurator( n );
                else if( n.Name.Equals( "AppContexts", StringComparison.OrdinalIgnoreCase ) ) CheckAppContexts( n );
                else if( n.Name.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) ) CheckDefaults( n );
                // A "$LOCK" is reported by CheckSyntax (it is outside the Apps and the configurable real objects).
                else if( _isDeployment && n.Name.Equals( "$BASE", StringComparison.OrdinalIgnoreCase ) ) continue;
                else if( !_rootKeys.Contains( n.Name ) && !_centralKeys.Contains( n.Name ) && !n.Name.Equals( "$LOCK", StringComparison.OrdinalIgnoreCase ) )
                {
                    Warn( n.Path, $"Unknown root key '{n.Name}': no package of the catalog declares it (the build refuses a key that no contributor claims)." );
                }
            }
            CheckSyntax();
            CheckSealedSections();
            CheckRequirements();
            if( !_isDeployment ) CheckSharedFrontiers();
        }

        // The model of a Cris frontier (CK.Cris, CrisFrontierConfiguration).
        const string CrisFrontierModel = "CK.Cris.CrisFrontierConfiguration";

        // The sections of the Cris frontiers, by their path (a section may be walked more than once): a frontier written
        // in place, or an entry of a dictionary of frontiers (a named frontier).
        public readonly Dictionary<string, (EditorNodeData Node, bool IsEntry)> Frontiers = new( StringComparer.OrdinalIgnoreCase );

        // The models of the sections, by their path: the configurable types written as a section (their configuration
        // model), the sections of nested models and the entries of dictionaries of models (see SectionModels).
        public readonly Dictionary<string, string> Models = new( StringComparer.OrdinalIgnoreCase );

        public void OnModel( EditorNodeData section, string modelName, bool isEntry )
        {
            Models[section.Path] = modelName;
            if( modelName == CrisFrontierModel ) Frontiers[section.Path] = (section, isEntry);
        }

        // A configurable type that is written as a section, or as true: its section with its default values.
        static bool IsSection( EditorNodeData n ) => n.Kind == "Object" || (n.Kind == "Boolean" && n.Value == "true");

        // The entries of the list of type names at a path.
        public List<string> Entries( string path ) => ReadEntries( _byPath.GetValueOrDefault( path ) );

        // The entries of a list of type names: an array of strings or one string.
        static List<string> ReadEntries( EditorNodeData? n )
        {
            if( n?.Value == null ) return [];
            try
            {
                using var d = JsonDocument.Parse( n.Value, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
                return d.RootElement.ValueKind == JsonValueKind.Array
                        ? d.RootElement.EnumerateArray().Select( e => e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText() ).ToList()
                        : [d.RootElement.ValueKind == JsonValueKind.String ? d.RootElement.GetString()! : d.RootElement.GetRawText()];
            }
            catch( JsonException )
            {
                return [];
            }
        }

        // FE5: the same Cris frontier written in place in two places of an App (a client's, a remote's: any section of the
        // frontier model that is not a named frontier) is a named frontier to be: written once, named where it is used. A
        // frontier that is one name is already shared.
        void CheckSharedFrontiers()
        {
            foreach( var app in Roles.Where( r => r.Value.Role == "App" && r.Key.StartsWith( "AppContexts:", StringComparison.OrdinalIgnoreCase ) ).Select( r => r.Key ) )
            {
                var prefix = app + ":";
                var written = Frontiers.Values.Where( f => !f.IsEntry
                                                           && f.Node.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
                                                           && !IsInDefaults( f.Node.Path[prefix.Length..] ) )
                                            .Select( f => (f.Node, Key: FrontierKey( f.Node )) )
                                            .Where( f => f.Key != null )
                                            .GroupBy( f => f.Key, StringComparer.Ordinal )
                                            .Where( g => g.Count() > 1 );
                foreach( var g in written )
                {
                    foreach( var (n, _) in g )
                    {
                        var others = g.Where( o => o.Node != n ).Select( o => $"'{o.Node.Path[prefix.Length..]}'" );
                        Problems.Add( new EditorProblemData( n.Path, "Info",
                            $"This frontier is also the one of {string.Join( ", ", others )}: make it a named frontier of the App (its \"Cris\": {{ \"Frontiers\": {{ ... }} }}) and name it here, it is written once." ) );
                    }
                }
            }
        }

        // The content of a frontier, its entries ordered (null for one name and no exclusion: a frontier already shared).
        string? FrontierKey( EditorNodeData frontier )
        {
            var types = Entries( _byPath.GetValueOrDefault( frontier.Path + ":Types" ) );
            var excluded = Entries( _byPath.GetValueOrDefault( frontier.Path + ":ExcludedTypes" ) );
            if( types.Count == 0 || (types.Count == 1 && !types[0].Contains( ',' ) && excluded.Count == 0) ) return null;
            return string.Join( "|", types ) + "||" + string.Join( "|", excluded );

            static List<string> Entries( EditorNodeData? n )
            {
                return ReadEntries( n ).Select( e => e.Replace( " ", "" ) ).Distinct().Order( StringComparer.Ordinal ).ToList();
            }
        }

        void CheckConfigurator( EditorNodeData n )
        {
            var keys = Children( n.Path );
            if( n.Kind != "Object"
                || keys.Count != 2
                || keys.Any( k => k.Kind != "String" || !(k.Name.Equals( "World", StringComparison.OrdinalIgnoreCase ) || k.Name.Equals( "Version", StringComparison.OrdinalIgnoreCase )) ) )
            {
                Error( n.Path, "\"$configurator\" must be { \"World\": \"...\", \"Version\": \"...\" } (the source of the catalog)." );
            }
        }

        void CheckDefaults( EditorNodeData n )
        {
            foreach( var c in Children( n.Path ) )
            {
                if( c.Name.Equals( "App", StringComparison.OrdinalIgnoreCase ) ) CheckApp( c );
                // A "SealedSection" here is reported by CheckSealedSections (a "Defaults" can't be sealed).
                else if( !c.Name.Equals( "$PER_DEPLOYMENT", StringComparison.OrdinalIgnoreCase )
                         && !c.Name.Equals( "$LOCK", StringComparison.OrdinalIgnoreCase )
                         && !c.Name.Equals( SealedSectionKey, StringComparison.OrdinalIgnoreCase ) )
                {
                    Warn( c.Path, $"Unknown key '{c.Name}' in \"Defaults\": the defaults are the ones of every App (\"Defaults:App\")." );
                }
            }
        }

        void CheckAppContexts( EditorNodeData appContexts )
        {
            foreach( var b in Children( appContexts.Path ) )
            {
                Roles[b.Path] = ("AppContext", null);
                if( b.Kind != "Object" )
                {
                    Error( b.Path, $"The AppContext '{b.Name}' must be an object." );
                    continue;
                }
                // An AppContext has one App ("App") or several ("Apps"), never none (CkonfReader.ReadApps).
                var keys = Children( b.Path );
                bool hasApp = keys.Any( k => k.Kind != "Null" && k.Name.Equals( "App", StringComparison.OrdinalIgnoreCase ) );
                bool hasApps = keys.Any( k => k.Kind != "Null" && k.Name.Equals( "Apps", StringComparison.OrdinalIgnoreCase ) );
                if( hasApp && hasApps )
                {
                    Error( b.Path, $"The AppContext '{b.Name}' defines \"App\" and \"Apps\": it has one App (\"App\": {{ ... }}) or several (\"Apps\": {{ \"$Party\": {{ ... }}, ... }}), not both." );
                }
                else if( !hasApp && !hasApps )
                {
                    Error( b.Path, $"The AppContext '{b.Name}' has no App: it has one App (\"App\": {{ ... }}) or several (\"Apps\": {{ \"$Party\": {{ ... }}, ... }})." );
                }
                foreach( var k in keys )
                {
                    if( k.Name.Equals( "App", StringComparison.OrdinalIgnoreCase ) ) CheckApp( k );
                    else if( k.Name.Equals( "Apps", StringComparison.OrdinalIgnoreCase ) ) CheckApps( b.Name, k );
                    else if( k.Name.StartsWith( '$' ) || AppContextConfiguration.StructuralKeys.Contains( k.Name ) ) continue;
                    // Another key is a configurable real object, by its name.
                    else if( _catalog.FindRealObject( k.Name )?.Type is { } realObject )
                    {
                        CheckWithoutActivation( k, realObject, "RealObject", "real object", _catalog.FindRealObjectSpecializations( realObject.RealObject! ) );
                    }
                    else if( _catalog.FindSingleton( k.Name ) != null )
                    {
                        Error( k.Path, $"'{k.Name}' is a configurable singleton: it is configured by an App (its root key \"{k.Name}\"), not by the AppContext." );
                    }
                    else
                    {
                        Warn( k.Path, $"Unknown key '{k.Name}' in the AppContext '{b.Name}': its keys are RootPath, App (or Apps) and its configurable real objects, and '{k.Name}' is not a configurable real object of the catalog (the build refuses it unless a package of the AppContext declares it)." );
                    }
                }
            }
        }

        // The Apps of an AppContext, keyed by their name (the build checks the names), at least one.
        void CheckApps( string appContextName, EditorNodeData apps )
        {
            if( apps.Kind != "Object" )
            {
                Error( apps.Path, "\"Apps\" must be an object: the Apps keyed by their name (\"Apps\": { \"$Party\": { ... } })." );
                return;
            }
            if( Children( apps.Path ).Count == 0 )
            {
                Error( apps.Path, $"\"Apps\" of the AppContext '{appContextName}' has no App: it has at least one (\"Apps\": {{ \"$Party\": {{ ... }}, ... }})." );
                return;
            }
            foreach( var a in Children( apps.Path ) )
            {
                if( a.Kind != "Object" )
                {
                    Error( a.Path, $"The App '{a.Name}' must be an object." );
                    continue;
                }
                if( Children( a.Path ).FirstOrDefault( k => k.Name.Equals( "Name", StringComparison.OrdinalIgnoreCase ) ) is { } name )
                {
                    Error( name.Path, $"An App of \"Apps\" is named by its key ('{a.Name}'): it has no \"Name\"." );
                }
                CheckApp( a );
            }
        }

        void CheckApp( EditorNodeData app )
        {
            Roles[app.Path] = ("App", null);
            foreach( var k in Children( app.Path ) )
            {
                if( k.Name.StartsWith( '$' ) || AppContextConfiguration.AppStructuralKeys.Contains( k.Name ) ) continue;
                // Reported by CheckSealedSections (an App can't be sealed).
                if( k.Name.Equals( SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                if( AppContextConfiguration.RetiredAppKeys.Contains( k.Name ) )
                {
                    Error( k.Path, $"An App has no \"{k.Name}\": its packages are the references of its App project (its heads and what they bring), its \"Types\" adds single types." );
                }
                // A configurable singleton, by its name.
                else if( _catalog.FindSingleton( k.Name )?.Type is { } singleton )
                {
                    CheckWithoutActivation( k, singleton, "Singleton", "singleton", _catalog.FindSingletonSpecializations( singleton.Singleton! ) );
                }
                else if( _catalog.FindRealObject( k.Name ) != null )
                {
                    Error( k.Path, $"'{k.Name}' is a configurable real object: it is configured by the AppContext (its root key \"{k.Name}\"), for all its Apps, not by an App." );
                }
                else if( _hostSections.Contains( k.Name ) ) Roles[k.Path] = ("HostSection", null);
                else
                {
                    Warn( k.Path, $"Unknown key '{k.Name}' of the App: no package of the catalog declares it (a configurable singleton, or a section of the host declared by [assembly: ConfigurationHostSection]). The build doesn't judge it: the host reads it." );
                }
            }
        }

        // A configurable real object (a root key of an AppContext) or a configurable singleton (a root key of an App,
        // or of the central "Defaults:App"): it has no activation (it applies when its type is there), it is true or a
        // section, never false.
        void CheckWithoutActivation( EditorNodeData n,
                                     TypeAnalysis declaring,
                                     string role,
                                     string kind,
                                     IReadOnlyList<(PackageAnalysis Package, TypeAnalysis Type)> specializations )
        {
            var name = declaring.Configurable?.Name ?? n.Name;
            Roles[n.Path] = (role, name);
            if( IsSection( n ) && declaring.ConfigurationModel != null ) Models[n.Path] = declaring.ConfigurationModel;
            // True, or not written (the set of an App holds it): its defaults are its configuration, its required keys
            // must come from the levels ("Defaults").
            bool defaults = (n.Kind == "Boolean" && n.Value == "true") || n.Kind == EditorAppSets.ImplicitKind;
            if( !defaults )
            {
                if( n.Kind != "Object" )
                {
                    Error( n.Path, $"The {kind} '{n.Name}' must be true or a section: it has no activation (it applies when {(role == "RealObject" ? "an App" : "the App")} contains it)." );
                    return;
                }
                // The secrets of the declaring type and of its specializations (the one that the AppContext, or the App,
                // holds is not known here).
                CheckSecrets( n, declaring );
                foreach( var s in specializations ) CheckSecrets( n, s.Type );
            }
            if( declaring.ConfigurationSchema != null ) CheckKeys( n, declaring, name, role, kind, specializations );
        }

        // The keys of a real object or of a singleton: the keys of the type that declares it are checked strictly; a key
        // that only specializations have is a warning that names them (valid only if the AppContext, or the App, holds
        // one of them), its value is checked against the schema of each of them: an error when none accepts it. A key in
        // none is an error (an unknown key of the declaring type).
        void CheckKeys( EditorNodeData r,
                        TypeAnalysis declaring,
                        string name,
                        string role,
                        string kind,
                        IReadOnlyList<(PackageAnalysis Package, TypeAnalysis Type)> specializations )
        {
            var holder = role == "RealObject" ? "AppContext" : "App";
            // The central defaults of the Apps ("Defaults:App"): the required keys are checked in the Apps.
            bool isDefaults = r.Path.StartsWith( "Defaults:", StringComparison.OrdinalIgnoreCase );
            var declared = SchemaChecker.PropertyNames( declaring.ConfigurationSchema );
            var byKey = new Dictionary<string, List<(PackageAnalysis Package, TypeAnalysis Type)>>( StringComparer.OrdinalIgnoreCase );
            foreach( var s in specializations )
            {
                foreach( var k in SchemaChecker.PropertyNames( s.Type.ConfigurationSchema ) )
                {
                    if( declared.Contains( k ) ) continue;
                    if( !byKey.TryGetValue( k, out var list ) ) byKey.Add( k, list = new List<(PackageAnalysis, TypeAnalysis)>() );
                    list.Add( s );
                }
            }
            var keys = Children( r.Path ).Where( c => !c.Name.StartsWith( '$' ) ).Select( c => c.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
            var ofSpecializations = keys.Where( byKey.ContainsKey ).ToHashSet( StringComparer.OrdinalIgnoreCase );
            new SchemaChecker( Children, p => _byPath.GetValueOrDefault( p ), Error, this, MissingSecret, AmbiguousTimeSpan, BuildOutput )
                .Check( r, declaring.ConfigurationSchema!, name, ofSpecializations, checkRequired: !isDefaults, isDefaults );
            foreach( var c in Children( r.Path ).Where( c => ofSpecializations.Contains( c.Name ) ) )
            {
                var owners = byKey[c.Name];
                var holders = string.Join( ", ", owners.Select( o => $"'{o.Type.CSharpName}' (package '{o.Package.PackageId}')" ) );
                Warn( c.Path, owners.Count == 1
                                ? $"'{c.Name}' is a key of {holders}, a specialization of the {kind} '{name}': valid only if the {holder} holds '{owners[0].Type.CSharpName}'."
                                : $"'{c.Name}' is a key of {holders}, specializations of the {kind} '{name}': valid only if the {holder} holds one of them." );
                // Its value, with the schema of each specialization that has it (the other keys are left to the first
                // check): the configurator can't know which one is held, the value is wrong when none accepts it.
                var others = keys.Where( k => !k.Equals( c.Name, StringComparison.OrdinalIgnoreCase ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
                List<(string Path, string Message)>? refused = null;
                foreach( var o in owners )
                {
                    var errors = new List<(string Path, string Message)>();
                    var ambiguous = new List<(string Path, string Message, string Text)>();
                    new SchemaChecker( Children, p => _byPath.GetValueOrDefault( p ), ( path, message ) => errors.Add( (path, message) ), ambiguousTimeSpan: ( path, message, text ) => ambiguous.Add( (path, message, text) ) )
                        .Check( r, o.Type.ConfigurationSchema!, name, others, checkRequired: false, isDefaults );
                    if( errors.Count == 0 )
                    {
                        refused = null;
                        foreach( var (path, message, text) in ambiguous ) AmbiguousTimeSpan( path, message, text );
                        break;
                    }
                    refused ??= errors;
                }
                if( refused != null )
                {
                    foreach( var (path, message) in refused )
                    {
                        Error( path, owners.Count == 1
                                        ? message
                                        : $"{message} No specialization that declares '{c.Name}' accepts this value (checked first with '{owners[0].Type.CSharpName}')." );
                    }
                }
            }
        }

        // A section read as a model with slots: its role by the kinds of its slots.
        public void OnSlotsOwner( EditorNodeData section, IReadOnlyList<string> kinds )
        {
            Roles[section.Path] = (kinds.Contains( "Client" ) ? "Client" : kinds.Contains( "Remote" ) ? "Remote" : "Party", null);
        }

        // A slot: the configurable type of one of the kinds whose key it is (a party feature, a client feature).
        public void OnSlot( EditorNodeData slot, IReadOnlyList<string> kinds )
        {
            var t = FindSlot( slot.Name, kinds );
            if( t == null )
            {
                Warn( slot.Path, kinds.Contains( "Client" )
                                    ? $"'{slot.Name}' is not a client feature of the catalog."
                                    : $"'{slot.Name}' is not a party feature of the catalog: the build leaves it to the run time." );
                return;
            }
            var role = RoleOf( t );
            Typed( slot, role, t );
            if( slot.Kind == "Object" ) CheckOptions( slot, t, t.Configurable!.Kind + "Option", role + "Option" );
        }

        // A "Defaults": its top-level keys are the keys that the sections below read. A slot is checked as in a section
        // (its model, without the required keys, and a key read on its owner's own section only is an error).
        public void OnDefaults( EditorNodeData defaults, IReadOnlySet<string> names, IReadOnlySet<string> kinds )
        {
            if( kinds.Count > 0 ) Roles[defaults.Path] = ("PartyDefaults", null);
            foreach( var k in Children( defaults.Path ) )
            {
                if( k.Name.StartsWith( '$' ) || names.Contains( k.Name ) ) continue;
                if( FindSlot( k.Name, kinds ) is { } t )
                {
                    var role = RoleOf( t );
                    Typed( k, role, t );
                    if( k.Kind == "Object" ) CheckOptions( k, t, t.Configurable!.Kind + "Option", role + "Option" );
                    continue;
                }
                Warn( k.Path, kinds.Count > 0
                                ? $"Unknown key '{k.Name}' in \"Defaults\": no section below reads it (their keys are the keys of their models and the {DescribeSlot( kinds )}s of the catalog)."
                                : $"Unknown key '{k.Name}' in \"Defaults\": no section below reads it (their keys are the keys of their models)." );
            }
        }

        static string RoleOf( TypeAnalysis t ) => t.Configurable!.Kind == "PartyClientFeature" ? "ClientFeature" : "PartyFeature";

        static string DescribeSlot( IEnumerable<string> kinds ) => kinds.Contains( "Client" ) ? "client feature" : "party feature";

        // The types that fill slots, by their slot key (the options are in the sections of their owners: no slot).
        ILookup<string, TypeAnalysis> SlotTypes => _slotTypes ??= AllTypes.Where( t => t.Configurable is { ParentSectionKind: not null } c && !c.Kind.EndsWith( "Option", StringComparison.Ordinal ) )
                                                                        .ToLookup( t => t.Configurable!.SectionKey ?? t.Configurable.Name, StringComparer.OrdinalIgnoreCase );
        ILookup<string, TypeAnalysis>? _slotTypes;

        TypeAnalysis? FindSlot( string key, IEnumerable<string> kinds )
        {
            return SlotTypes[key].FirstOrDefault( t => kinds.Contains( t.Configurable!.ParentSectionKind!, StringComparer.Ordinal ) );
        }

        // The options of an owner: a key that names an option of another owner is a warning; the other keys are free.
        void CheckOptions( EditorNodeData owner, TypeAnalysis ownerType, string optionKind, string role )
        {
            foreach( var k in Children( owner.Path ) )
            {
                if( k.Name.StartsWith( '$' ) ) continue;
                var options = _catalog.FindConfigurable( k.Name ).Where( c => c.Type.Configurable!.Kind == optionKind ).Select( c => c.Type ).ToList();
                if( options.Count == 0 ) continue;
                var mine = options.FirstOrDefault( o => o.OptionOwners.Contains( ownerType.FullName ) );
                if( mine == null )
                {
                    var owners = options.SelectMany( o => o.OptionOwners ).Distinct().Select( o => _catalog.FindType( o )?.Type.Configurable?.Name ?? o );
                    Warn( k.Path, $"'{k.Name}' is an option of '{string.Join( "', '", owners )}', not of '{owner.Name}'." );
                    continue;
                }
                Typed( k, role, mine );
            }
        }

        TypeAnalysis? FindConfigurable( string name, string kind )
        {
            return _catalog.FindConfigurable( name ).Where( c => c.Type.Configurable!.Kind == kind ).Select( c => c.Type ).FirstOrDefault();
        }

        // A configurable type: true, false or a section; its secrets are handles.
        void Typed( EditorNodeData n, string role, TypeAnalysis t )
        {
            Roles[n.Path] = (role, t.Configurable!.Name);
            if( IsSection( n ) && t.ConfigurationModel != null ) Models[n.Path] = t.ConfigurationModel;
            if( n.Kind is not ("Object" or "Boolean" or "Null") )
            {
                Error( n.Path, $"'{n.Name}' must be true, false or a section." );
                return;
            }
            if( n.Kind == "Object" ) CheckSecrets( n, t );
            if( n.Kind != "Object" && n.Value != "true" ) return;
            // The keys of a section: its options and the keys of its model. The model is checked against its schema (true
            // is its defaults), the options reserved.
            var options = AllTypes.Where( o => o.OptionOwners.Contains( t.FullName ) && o.Configurable != null )
                                  .Select( o => o.Configurable!.Name )
                                  .ToHashSet( StringComparer.OrdinalIgnoreCase );
            bool isDefaults = n.Path.StartsWith( "Defaults:", StringComparison.OrdinalIgnoreCase ) || n.Path.Contains( ":Defaults:", StringComparison.OrdinalIgnoreCase );
            var checker = new SchemaChecker( Children, p => _byPath.GetValueOrDefault( p ), Error, this, MissingSecret, AmbiguousTimeSpan, BuildOutput );
            if( t.ConfigurationSchema != null )
            {
                checker.Check( n, t.ConfigurationSchema, t.Configurable.Name, options, checkRequired: !isDefaults, isDefaults );
            }
            // No model, no configuration: a party component without model has only its options.
            if( t.ConfigurationSchema == null && t.Configurable.Kind is "PartyFeature" or "PartyClientFeature" )
            {
                foreach( var k in Children( n.Path ) )
                {
                    if( k.Name.StartsWith( '$' ) || options.Contains( k.Name ) ) continue;
                    // An option of another owner is reported by the check of the options.
                    if( _catalog.FindConfigurable( k.Name ).Any( c => c.Type.Configurable!.Kind is "PartyFeatureOption" or "PartyClientFeatureOption" ) ) continue;
                    Error( k.Path, $"Unknown key '{k.Name}': '{t.Configurable.Name}' has no configuration model, its keys are its options ({(options.Count > 0 ? $"'{string.Join( "', '", options )}'" : "none")})." );
                }
            }
        }

        // A secret path is "{kind of the slots of the type}:{path in the section}" ('*' matches any name): the section is
        // the type's, where its kind placed it (a singleton's or a real object's: its root key).
        void CheckSecrets( EditorNodeData section, TypeAnalysis t )
        {
            foreach( var secret in t.Secrets )
            {
                int i = secret.Path.IndexOf( ':' );
                if( i < 0 ) continue;
                foreach( var n in Match( section.Path, secret.Path.Substring( i + 1 ).Split( ':' ), 0 ) )
                {
                    if( n.Kind is "String" or "Number" or "Boolean" )
                    {
                        // As the builders: no fallback (a known, risk-free value is the development default of a handle).
                        Error( n.Path, $"'{n.Name}' is a secret: write a handle, {{ \"$SECRET\": \"(auto)\" }}, not its value (a known, risk-free value is its \"$DEV_DEFAULT\")." );
                    }
                }
            }
        }

        IEnumerable<EditorNodeData> Match( string path, string[] segments, int index )
        {
            foreach( var c in Children( path ) )
            {
                if( segments[index] != "*" && !segments[index].Equals( c.Name, StringComparison.OrdinalIgnoreCase ) ) continue;
                if( index == segments.Length - 1 ) yield return c;
                else foreach( var m in Match( c.Path, segments, index + 1 ) ) yield return m;
            }
        }

        // A scope where configurable types are declared: its levels, the nearest first (a declaration is looked up in each
        // level, the first one wins).
        sealed record Scope( IReadOnlyList<string> Levels );

        // The scope of a party of an App (a local party, a remote) and the scopes of its clients (a local party only).
        // As at run time (CK.AppIdentity's AppIdentityAgent.CheckPartyScopes), each party is a scope: the features of a
        // remote are its own, the ones of its local party don't count. Description names it in the errors.
        sealed record AppScopes( Scope Party, bool IsRemote, string Description, IReadOnlyList<(string Client, Scope Scope)> Clients );

        IEnumerable<AppScopes> GetScopes()
        {
            foreach( var app in Roles.Where( r => r.Value.Role == "App" && r.Key.StartsWith( "AppContexts:", StringComparison.OrdinalIgnoreCase ) ).Select( r => r.Key ) )
            {
                // The party of the App and its tenant domains ("AppIdentity:Tenants:{Name}"), each one with its twin in
                // the central "Defaults:App".
                foreach( var s in PartyScopes( $"{app}:AppIdentity", "Defaults:App:AppIdentity", "the party" ) ) yield return s;
                var tenants = Children( $"{app}:AppIdentity:Tenants" ).Concat( Children( "Defaults:App:AppIdentity:Tenants" ) )
                                                                      .Select( t => t.Name )
                                                                      .Where( t => !t.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) )
                                                                      .Distinct( StringComparer.OrdinalIgnoreCase );
                foreach( var t in tenants )
                {
                    foreach( var s in PartyScopes( $"{app}:AppIdentity:Tenants:{t}", $"Defaults:App:AppIdentity:Tenants:{t}", $"the tenant '{t}'" ) ) yield return s;
                }
            }

            IEnumerable<AppScopes> PartyScopes( string anchor, string twin, string description )
            {
                // The local party: "Local" and the "Defaults" above it (EditorLevels).
                var party = new Scope( EditorLevels.Of( $"{anchor}:Local" ) );
                // A party declares its own clients (no "Defaults"): its "Local" and its twin in "Defaults:App".
                string[] own = [$"{anchor}:Local", $"{twin}:Local"];
                var clients = own.SelectMany( l => Children( $"{l}:PartyClient" ) )
                                 .Where( c => Roles.TryGetValue( c.Path, out var r ) && r.Role == "Client" )
                                 .Select( c => c.Name )
                                 .Distinct( StringComparer.OrdinalIgnoreCase )
                                 .Select( c => (c, new Scope( own.Select( l => $"{l}:PartyClient:{c}" ).ToList() )) )
                                 .ToList();
                yield return new AppScopes( party, false, description, clients );
                // Its remotes: "Remotes:{Name}" (not their "Defaults") and the "Defaults" above them.
                var remotes = new[] { anchor, twin }.SelectMany( a => Children( $"{a}:Remotes" ) )
                                                   .Where( r => Roles.TryGetValue( r.Path, out var role ) && role.Role == "Remote" )
                                                   .Select( r => r.Name )
                                                   .Distinct( StringComparer.OrdinalIgnoreCase );
                foreach( var r in remotes )
                {
                    var of = anchor.EndsWith( ":AppIdentity", StringComparison.OrdinalIgnoreCase ) ? "" : $" of {description}";
                    yield return new AppScopes( new Scope( EditorLevels.Of( $"{anchor}:Remotes:{r}" ) ), true, $"the remote '{r}'{of}", [] );
                }
            }
        }

        // The key of a party feature in a party, null when the party never has it (CK.AppIdentity's
        // ApplicationIdentityFeatureDriver.GetFeatureName and IsAllowedFeature): its name; the two sides of an asymmetric
        // feature ("XXX" with ParentSectionKind "Local", "XXXRemote" with "Remote") read "XXX" on a local party and
        // "XXXRemote" on a remote; a feature of the local parties only (ParentSectionKind "Local" without a Remote side
        // in the catalog) is never on a remote.
        string? KeyOf( TypeAnalysis t, bool isRemote )
        {
            var c = t.Configurable!;
            return c.ParentSectionKind switch
            {
                "Local" => !isRemote ? c.Name : (IsLocalSide( c.Name ) ? c.Name + "Remote" : null),
                "Remote" => isRemote ? c.Name : (c.Name.EndsWith( "Remote", StringComparison.Ordinal ) ? c.Name[..^"Remote".Length] : null),
                _ => c.Name
            };

            bool IsLocalSide( string name ) => PartyFeatures.Any( r => r.Configurable!.ParentSectionKind == "Remote"
                                                                      && r.Configurable.Name.Equals( name + "Remote", StringComparison.OrdinalIgnoreCase ) );
        }

        IEnumerable<TypeAnalysis> PartyFeatures => _partyFeatures ??= AllTypes.Where( t => t.Configurable?.Kind == "PartyFeature" ).ToList();
        List<TypeAnalysis>? _partyFeatures;

        // The owners that a key declares in a scope: the party features whose key it is in the party (both sides of an
        // asymmetric feature), the client feature of its name.
        IEnumerable<TypeAnalysis> OwnersOf( string key, string ownerKind, bool isRemote )
        {
            if( ownerKind != "PartyFeature" ) return FindConfigurable( key, ownerKind ) is { } t ? [t] : [];
            return PartyFeatures.Where( t => string.Equals( KeyOf( t, isRemote ), key, StringComparison.OrdinalIgnoreCase ) );
        }

        // Whether a party feature is active in a party: its key is declared (not false), or active without being written.
        // Without declaration, in a party whose implicit features are unknown, it is active when it is opt-out.
        bool IsActiveIn( AppScopes scopes, TypeAnalysis t )
            => KeyOf( t, scopes.IsRemote ) is { } key
               && (Lookup( scopes.Party, key ) is { } declaration
                    ? !IsOff( declaration )
                    : !IsKnown( scopes.Party ) && t.Configurable!.OptOut);

        // The nearest declaration in the levels of a scope or, in the scope itself, a feature active without being written.
        EditorNodeData? Lookup( Scope scope, string relative )
        {
            foreach( var level in scope.Levels )
            {
                if( _byPath.TryGetValue( $"{level}:{relative}", out var n ) ) return n;
            }
            if( _implicit != null
                && _implicit.TryGetValue( scope.Levels[0], out var keys )
                && keys.Contains( relative, StringComparer.OrdinalIgnoreCase ) )
            {
                var path = $"{scope.Levels[0]}:{relative}";
                return new EditorNodeData( path, relative, path.Count( c => c == ':' ), EditorAppSets.ImplicitKind, null, null );
            }
            if( RequiredFeatures( scope ).FirstOrDefault( n => n.Equals( relative, StringComparison.OrdinalIgnoreCase ) ) is { } required )
            {
                var path = $"{scope.Levels[0]}:{required}";
                return new EditorNodeData( path, required, path.Count( c => c == ':' ), EditorAppSets.ImplicitKind, null, null );
            }
            return null;
        }

        // The client features that the ones of a client require: it has them without writing them. Empty for a party.
        IReadOnlyList<string> RequiredFeatures( Scope scope )
        {
            var path = scope.Levels[0];
            if( !EditorRequirements.IsClient( path ) ) return [];
            if( !_requiredFeatures.TryGetValue( path, out var names ) )
            {
                names = EditorRequirements.RequiredClientFeatures( _catalog, Children( path ) ).Select( r => r.Type.Configurable!.Name ).ToList();
                _requiredFeatures.Add( path, names );
            }
            return names;
        }
        readonly Dictionary<string, IReadOnlyList<string>> _requiredFeatures = new( StringComparer.OrdinalIgnoreCase );

        // Whether the features active without being written in a scope are known (the set of its App is computed).
        bool IsKnown( Scope scope ) => _implicit != null && _implicit.ContainsKey( scope.Levels[0] );

        static bool IsOff( EditorNodeData n ) => n.Kind == "Null" || (n.Kind == "Boolean" && n.Value == "false");

        // Active: its declaration (true or a section, not false) or, without declaration, whether it is opt-out.
        static bool IsActive( TypeAnalysis t, EditorNodeData? declaration )
            => declaration != null ? !IsOff( declaration ) : t.Configurable!.OptOut;

        IEnumerable<TypeAnalysis> AllTypes => _catalog.Packages.SelectMany( p => p.Types );

        void CheckRequirements()
        {
            foreach( var s in GetScopes() )
            {
                CheckOwners( s, s.Party, "PartyFeature" );
                foreach( var (name, client) in s.Clients )
                {
                    CheckOwners( s, client, "PartyClientFeature", client, name );
                    CheckClientSpaces( client, name );
                }
            }
        }

        // P4 and DS5, as the build checks them (CK.AppIdentity's PartyClientEngineAttributeImpl.CheckTypes): an entry of the
        // "Types" of a client that is in a space (TypeAnalysis.Spaces) must be in the spaces of the client features of the
        // client (ConfigurableType.Space: a space kind and the ones that it extends). An uncovered one is an error, with the
        // fix that declares the feature whose space covers it (the least one: "TypeScript" rather than "NgApp" for a
        // TypeScript package). A client feature is redundant (its key declares it, DS7): a warning. A Poco type is an error
        // (CT3: it travels by the frontier, or a package of the client registers it). Anything else (a service, a real
        // object, a party feature, a package in no space) is an error: a client uses the services of its App. A
        // "*, Assembly" brings the types of its spaces.
        void CheckClientSpaces( Scope client, string clientName )
        {
            List<TypeAnalysis>? features = null;
            HashSet<string>? covered = null;
            foreach( var level in client.Levels )
            {
                var types = _byPath.GetValueOrDefault( level + ":Types" );
                foreach( var e in ReadEntries( types ) )
                {
                    int comma = e.IndexOf( ',' );
                    if( comma < 0 ) continue;
                    var name = e[..comma].Trim();
                    if( name == "*" ) continue;
                    var t = _catalog.FindType( name )?.Type;
                    if( t == null ) continue;
                    if( t.Configurable is { Kind: "PartyClientFeature" } cf )
                    {
                        var key = cf.SectionKey ?? cf.Name;
                        var declared = Lookup( client, key ) is { } d && !IsOff( d );
                        Problems.Add( new EditorProblemData( types!.Path,
                                                             "Warning",
                                                             declared
                                                                ? $"'{e}' is the client feature \"{cf.Name}\": its key declares it in the client '{clientName}': remove it."
                                                                : $"'{e}' is the client feature \"{cf.Name}\": declare \"{cf.Name}\" in the client '{clientName}' and remove it.",
                                                             Fix: EditorProblemData.RemoveEntryFix,
                                                             FixArgument: e ) );
                        continue;
                    }
                    if( t.Spaces.Count == 0 )
                    {
                        if( t.Kinds.HasFlag( CKomposableKinds.Poco ) )
                        {
                            Problems.Add( new EditorProblemData( types!.Path,
                                                                 "Error",
                                                                 $"'{e}' is a Poco type: it is not a type of the client '{clientName}' (its \"Types\" are packages), it travels by its frontier (add it to its frontier) or a package of the client registers it: remove it.",
                                                                 Fix: EditorProblemData.RemoveEntryFix,
                                                                 FixArgument: e ) );
                            continue;
                        }
                        Problems.Add( new EditorProblemData( types!.Path,
                                                             "Error",
                                                             $"'{e}' is in no space of a client feature ({Describe( t )}): a client uses the services of its App, its types are the types of the spaces of its features: remove it.",
                                                             Fix: EditorProblemData.RemoveEntryFix,
                                                             FixArgument: e ) );
                        continue;
                    }
                    if( features == null )
                    {
                        features = AllTypes.Where( f => f.Configurable is { Kind: "PartyClientFeature", Space: not null } ).ToList();
                        covered = features.Where( f => IsActive( f, Lookup( client, f.Configurable!.SectionKey ?? f.Configurable.Name ) ) )
                                          .SelectMany( f => f.Configurable!.Space! )
                                          .ToHashSet( StringComparer.Ordinal );
                    }
                    var missing = t.Spaces.Where( s => !covered!.Contains( s ) ).ToList();
                    if( missing.Count == 0 ) continue;
                    var feature = features.Where( f => missing.All( f.Configurable!.Space!.Contains ) )
                                          .OrderBy( f => f.Configurable!.Space!.Count )
                                          .FirstOrDefault();
                    var kinds = string.Join( ", ", missing.Select( s => s[(s.LastIndexOf( '.' ) + 1)..] ) );
                    var fix = feature != null ? $"{level}:{feature.Configurable!.SectionKey ?? feature.Configurable.Name}" : null;
                    Problems.Add( new EditorProblemData( types!.Path,
                                                         "Error",
                                                         feature != null
                                                            ? $"'{e}' is in the space of {kinds} that the features of the client '{clientName}' don't cover: declare \"{feature.Configurable!.Name}\" or remove it."
                                                            : $"'{e}' is in the space of {kinds} that no client feature of the catalog covers: remove it.",
                                                         Fix: fix != null ? EditorProblemData.DeclareFix : EditorProblemData.RemoveEntryFix,
                                                         FixArgument: fix ?? e ) );
                }
                // P5: the "ExcludedTypes" of a client are its packages (its features, their options): a service or a real
                // object is its App's, a Poco type travels by the frontier.
                var excluded = _byPath.GetValueOrDefault( level + ":ExcludedTypes" );
                foreach( var e in ReadEntries( excluded ) )
                {
                    int comma = e.IndexOf( ',' );
                    if( comma < 0 ) continue;
                    var t = _catalog.FindType( e[..comma].Trim() )?.Type;
                    if( t == null || t.Kinds.HasFlag( CKomposableKinds.ResourceGroup ) ) continue;
                    string? message = t.Kinds.HasFlag( CKomposableKinds.Poco )
                                        ? $"'{e}' is a Poco type: it travels by the frontier of the client '{clientName}', exclude it from its frontier."
                                        : t.Kinds.HasFlag( CKomposableKinds.RealObject ) || t.Kinds.HasFlag( CKomposableKinds.AutoService )
                                            ? $"'{e}' is not a type of the client '{clientName}' ({Describe( t )}): a client uses the services of its App: remove it."
                                            : null;
                    if( message != null )
                    {
                        Problems.Add( new EditorProblemData( excluded!.Path, "Error", message, Fix: EditorProblemData.RemoveEntryFix, FixArgument: e ) );
                    }
                }
            }

            static string Describe( TypeAnalysis t ) => t.Kinds.HasFlag( CKomposableKinds.ResourceGroup )
                                                            ? (t.Configurable?.Kind == "PartyFeature" ? "a party feature" : "a package")
                                                            : t.Kinds.HasFlag( CKomposableKinds.RealObject )
                                                                ? "a real object"
                                                                : t.Kinds.HasFlag( CKomposableKinds.AutoService ) ? "a service" : "a type";
        }

        // The owners of a kind declared in a scope (and not disabled): their requirements and their options.
        void CheckOwners( AppScopes scopes, Scope scope, string ownerKind, Scope? client = null, string? clientName = null )
        {
            // What the levels write, and the features active without being written in the scope.
            var names = scope.Levels.SelectMany( Children )
                                    .Select( n => n.Name )
                                    .Concat( _implicit?.GetValueOrDefault( scope.Levels[0] ) ?? [] )
                                    .Concat( RequiredFeatures( scope ) )
                                    .Distinct( StringComparer.OrdinalIgnoreCase );
            foreach( var name in names )
            {
                var declaration = Lookup( scope, name )!;
                if( IsOff( declaration ) ) continue;
                foreach( var ownerType in OwnersOf( name, ownerKind, scopes.IsRemote && client == null ) )
                {
                    CheckFeatureRequirements( scopes, client, clientName, declaration, ownerType );
                    var options = AllTypes.Where( t => t.Configurable?.Kind == ownerKind + "Option" && t.OptionOwners.Contains( ownerType.FullName ) ).ToList();
                    if( options.Count == 0 ) continue;
                    CheckOptionRequirements( scopes, scope, client, declaration, name, options );
                }
            }
        }

        void CheckOptionRequirements( AppScopes scopes, Scope scope, Scope? client, EditorNodeData owner, string ownerName, List<TypeAnalysis> options )
        {
            var declarations = options.ToDictionary( o => o, o => Lookup( scope, $"{ownerName}:{o.Configurable!.Name}" ) );
            var enabled = options.Where( o => IsActive( o, declarations[o] ) ).ToHashSet();
            var reported = new HashSet<TypeAnalysis>();
            bool changed = true;
            while( changed )
            {
                changed = false;
                foreach( var o in options.Where( enabled.Contains ).ToList() )
                {
                    if( FindMissingRequirement( scopes, client, o, options, enabled ) is not var (missing, missingName) ) continue;
                    var declaration = declarations[o];
                    var name = o.Configurable!.Name;
                    if( declaration != null && !IsOff( declaration ) )
                    {
                        // The build fails: the option stays enabled for the others.
                        if( reported.Add( o ) ) Error( declaration?.Path ?? owner.Path, $"The option '{name}' requires {missing} that is disabled." );
                    }
                    else
                    {
                        enabled.Remove( o );
                        changed = true;
                        // The level of the option: its feature in the party (or the client) itself.
                        DisabledOptions.Add( ($"{scope.Levels[0]}:{ownerName}", o.FullName, missingName) );
                        Problems.Add( new EditorProblemData( owner.Path, "Info", $"The option '{name}' (enabled by default) is disabled: it requires {missing} that is disabled." ) );
                    }
                }
            }
        }

        // R1: the requirements of a declared feature, as the build and the run time check them (CK.AppIdentity's
        // PartyComponentDirectory.CheckScope): a required feature is in the scope of the feature (a client, a party: a
        // local party or a remote) or, for a client, a party feature of its party; a required abstraction is implemented
        // by a feature of the scope (or of the party of a client). A client has the client features that its features require
        // (RequiredFeatures): one is missing only when it is turned off. A missing one fails the build: an error, with the fix
        // that declares it (R2) when it is a feature, or an abstraction that one feature implements.
        void CheckFeatureRequirements( AppScopes scopes, Scope? client, string? clientName, EditorNodeData declaration, TypeAnalysis feature )
        {
            var where = clientName != null ? $"the client '{clientName}'" : scopes.Description;
            // A feature active without being written is said (the user didn't write it).
            var name = declaration.Kind == EditorAppSets.ImplicitKind ? $"'{declaration.Name}' (active without being written)" : $"'{declaration.Name}'";
            // The level where a feature of the party of a client is declared: the "Local" above "PartyClient".
            int iClient = declaration.Path.IndexOf( ":PartyClient:", StringComparison.OrdinalIgnoreCase );
            string? partyLevel = client != null && iClient > 0 ? declaration.Path.Substring( 0, iClient ) : null;
            foreach( var r in EditorRequirements.Of( feature, _catalog ) )
            {
                if( r.Type != null )
                {
                    if( IsAvailable( r.Type ) ) continue;
                    var fixPath = FixPath( r.Type );
                    Problems.Add( new EditorProblemData( declaration.Path,
                                                         "Error",
                                                         $"The {Describe( feature )} {name} requires the {Describe( r.Type )} '{NameOf( r.Type )}' that {where} doesn't have.",
                                                         Fix: fixPath != null ? EditorProblemData.DeclareFix : null,
                                                         FixArgument: fixPath ) );
                }
                else if( !r.Implementations.Any( IsAvailable ) )
                {
                    var placeable = r.Implementations.Select( i => (Type: i, Path: FixPath( i )) ).Where( x => x.Path != null ).ToList();
                    var fixPath = placeable.Count == 1 ? placeable[0].Path : null;
                    Problems.Add( new EditorProblemData( declaration.Path,
                                                         "Error",
                                                         $"The {Describe( feature )} {name} requires {r.DisplayName} that {where} doesn't have: a feature that implements it.",
                                                         Fix: fixPath != null ? EditorProblemData.DeclareFix : null,
                                                         FixArgument: fixPath ) );
                }
            }

            // A client feature is looked up in the client, a party feature in the party (by its key there).
            bool IsAvailable( TypeAnalysis t ) => t.Configurable!.Kind switch
            {
                "PartyClientFeature" => client != null && IsActive( t, Lookup( client, t.Configurable.Name ) ),
                "PartyFeature" => IsActiveIn( scopes, t ),
                _ => true
            };

            // Where the fix declares a feature: next to the declaration, or in the party of a client. A party feature
            // that the party can't have (a local only feature on a remote) has no fix.
            string? FixPath( TypeAnalysis t ) => t.Configurable!.Kind switch
            {
                "PartyClientFeature" => client != null ? $"{ParentPath( declaration.Path )}:{t.Configurable.Name}" : null,
                "PartyFeature" => KeyOf( t, scopes.IsRemote ) is not { } key
                                    ? null
                                    : client != null
                                        ? (partyLevel != null ? $"{partyLevel}:{key}" : null)
                                        : $"{ParentPath( declaration.Path )}:{key}",
                _ => null
            };

            // The name of a required feature: its key in the party.
            string NameOf( TypeAnalysis t ) => t.Configurable!.Kind == "PartyFeature"
                                                ? KeyOf( t, scopes.IsRemote ) ?? t.Configurable.Name
                                                : t.Configurable.Name;

            static string Describe( TypeAnalysis t ) => t.Configurable!.Kind == "PartyClientFeature" ? "client feature" : "party feature";
        }

        // Describes and names the first non optional requirement of an option that is not met, null when they are all met.
        // A requirement that the catalog doesn't know (or that is not a configurable type) is ignored.
        (string Description, string Name)? FindMissingRequirement( AppScopes scopes, Scope? client, TypeAnalysis option, List<TypeAnalysis> options, HashSet<TypeAnalysis> enabled )
        {
            foreach( var r in option.Relations )
            {
                if( r.Kind != "Requires" || r.IsOptional ) continue;
                var target = _catalog.FindType( r.Target )?.Type;
                if( target?.Configurable == null ) continue;
                var name = target.Configurable.Name;
                if( options.Contains( target ) )
                {
                    if( !enabled.Contains( target ) ) return ($"the option '{name}'", name);
                    continue;
                }
                // A party feature is the one of the party of the owner (a local party, a remote: by its key there, as
                // CK.AppIdentity's PartyComponentOptionDirectory.FindMissingRequirement), a client feature the one of its client,
                // an option of another feature must be enabled in the section of this feature, there.
                switch( target.Configurable.Kind )
                {
                    case "PartyFeature":
                        if( !IsActiveIn( scopes, target ) )
                        {
                            var key = KeyOf( target, scopes.IsRemote ) ?? name;
                            return ($"the party feature '{key}'", key);
                        }
                        break;
                    case "PartyClientFeature":
                        if( client != null && !IsActive( target, Lookup( client, name ) ) ) return ($"the client feature '{name}'", name);
                        break;
                    case "PartyFeatureOption":
                    {
                        var owners = Owners( target ).Select( o => (Type: o, Key: KeyOf( o, scopes.IsRemote )) ).ToList();
                        if( !owners.Any( o => o.Key != null && IsActiveIn( scopes, o.Type ) && IsActive( target, Lookup( scopes.Party, $"{o.Key}:{name}" ) ) ) )
                        {
                            return ($"the option '{name}' of the party feature '{string.Join( "' or '", owners.Select( o => o.Key ?? o.Type.Configurable!.Name ) )}'", name);
                        }
                        break;
                    }
                    case "PartyClientFeatureOption":
                    {
                        var owners = Owners( target ).Select( o => (Type: o, Key: o.Configurable!.Name) ).ToList();
                        if( client != null
                            && !owners.Any( o => IsActive( o.Type, Lookup( client, o.Key ) ) && IsActive( target, Lookup( client, $"{o.Key}:{name}" ) ) ) )
                        {
                            return ($"the option '{name}' of the client feature '{string.Join( "' or '", owners.Select( o => o.Key ) )}'", name);
                        }
                        break;
                    }
                }
            }
            return null;

            List<TypeAnalysis> Owners( TypeAnalysis o ) => o.OptionOwners.Select( n => _catalog.FindType( n )?.Type )
                                                                         .Where( t => t?.Configurable != null )
                                                                         .ToList()!;
        }

        // The "$LOCK", "$PER_DEPLOYMENT" and "$SECRET" of the whole document.
        void CheckSyntax()
        {
            foreach( var list in _children.Values )
            {
                foreach( var n in list )
                {
                    if( n.Name.Equals( "$LOCK", StringComparison.OrdinalIgnoreCase ) )
                    {
                        if( !IsLockable( ParentPath( n.Path ) ) )
                        {
                            Error( n.Path, "A \"$LOCK\" restricts the values of an App or of the configurable real objects: it is outside them." );
                        }
                        else if( n.Kind != "Object" || Children( n.Path ).Any( l => l.Kind != "String" || !_lockLevels.Contains( l.Value! ) ) )
                        {
                            Error( n.Path, "\"$LOCK\" must be an object whose values are \"Compile\", \"Init\" or \"Run\"." );
                        }
                        else
                        {
                            // A lock lowers a level: "Run" is the highest one.
                            foreach( var l in Children( n.Path ).Where( l => l.Value == "\"Run\"" ) )
                            {
                                Warn( l.Path, "A lock at \"Run\" restricts nothing: a lock lowers the level of a value (to \"Compile\" or \"Init\")." );
                            }
                        }
                    }
                    else if( n.Name.Equals( "$PER_DEPLOYMENT", StringComparison.OrdinalIgnoreCase ) )
                    {
                        if( n.Kind != "Array" || !IsStringArray( n.Value! ) )
                        {
                            Error( n.Path, "\"$PER_DEPLOYMENT\" must be an array of paths (strings)." );
                        }
                    }
                    else if( n.Name.Equals( "$SECRET", StringComparison.OrdinalIgnoreCase ) || n.Name.Equals( "$SECRET?", StringComparison.OrdinalIgnoreCase ) )
                    {
                        // Only the ones of the document: the inherited ones are reported in their own view.
                        bool own = !_isDeployment || n.Origin is null || n.Origin == EditorTree.DeploymentOrigin;
                        if( n.Kind != "String" || list.Count( s => !ConfigurationSecret.IsDevDefaultKey( s.Name ) ) != 1 )
                        {
                            Error( n.Path, $"\"{n.Name}\" must be the only key of its object (with its optional \"{ConfigurationSecret.DevDefaultKey}\") and a string (the key of the secret)." );
                        }
                        else if( n.Name.EndsWith( '?' ) )
                        {
                            if( own ) Error( n.Path, $"The code decides whether a secret may be missing (a nullable property): write \"{ConfigurationSecret.HandleKey}\"." );
                        }
                        else if( own && System.Text.Json.JsonSerializer.Deserialize<string>( n.Value! ) is string name && !ConfigurationSecret.IsAutoName( name ) )
                        {
                            if( ConfigurationTemplate.HasPlaceholder( name ) )
                            {
                                if( !IsInFleetApp( n.Path ) )
                                {
                                    Error( n.Path, $"The secret name '{name}' has a placeholder: only the handles of a fleet App (\"InstanceCount\", \"Instances\" or \"MaxInstanceCount\") use the placeholders of its instances." );
                                }
                            }
                            else if( !ConfigurationSecret.IsValidName( name ) )
                            {
                                Error( n.Path, $"Invalid secret name '{name}': segments separated by ':' made of letters, digits, '_' and '-' are expected, or \"{ConfigurationSecret.AutoName}\" (the automatic name)." );
                            }
                        }
                    }
                    else if( ConfigurationSecret.IsDevDefaultKey( n.Name ) )
                    {
                        if( n.Kind != "String" || !list.Any( s => ConfigurationSecret.IsHandleKey( s.Name, out _ ) ) )
                        {
                            Error( n.Path, $"\"{ConfigurationSecret.DevDefaultKey}\" is the development default of a secret handle: a string beside its \"$SECRET\" (or \"$SECRET?\")." );
                        }
                        // Only the ones that the deployment writes: the inherited ones (the central configuration, the
                        // overlays of its bases) are not its own (its build removes them).
                        else if( _isDeployment && (n.Origin is null || n.Origin == EditorTree.DeploymentOrigin) )
                        {
                            Warn( n.Path, $"A deployment never uses a development default (\"{ConfigurationSecret.DevDefaultKey}\"): its build removes it, the secret is given to its host." );
                        }
                        else if( !_isDeployment
                                 && JsonSerializer.Deserialize<string>( n.Value! ) is string devDefault
                                 && ConfigurationTemplate.HasPlaceholder( devDefault )
                                 && !IsInFleetApp( n.Path ) )
                        {
                            Error( n.Path, $"The development default '{devDefault}' has a placeholder: only the handles of a fleet App (\"InstanceCount\", \"Instances\" or \"MaxInstanceCount\") use the placeholders of its instances." );
                        }
                    }
                }
            }
        }

        // Whether a path is in a fleet App (its "InstanceCount", "Instances" or "MaxInstanceCount": the host applies its
        // instance before the secrets, a placeholder of an instance is resolved), as the builders check it (S9). The
        // "Defaults:App" is merged in every App: the builders check it in each one, it is not reported here. The remote
        // parties and the tenants of a template are instantiated after the secrets: only the fleet counts.
        bool IsInFleetApp( string path )
        {
            if( path.StartsWith( "Defaults:", StringComparison.OrdinalIgnoreCase ) ) return true;
            var p = path;
            for( int i = p.LastIndexOf( ':' ); i > 0; i = p.LastIndexOf( ':' ) )
            {
                p = p.Substring( 0, i );
                if( EditorAnnotations.IsAppPath( p, withDefaults: false ) )
                {
                    return _byPath.ContainsKey( p + ":InstanceCount" ) || _byPath.ContainsKey( p + ":Instances" ) || _byPath.ContainsKey( p + ":MaxInstanceCount" );
                }
            }
            return false;
        }

        // "SealedSection": true seals a section: a nearer level (EditorLevels, the levels of the reader) can't redefine it,
        // a value included. The farther levels still combine with it.
        void CheckSealedSections()
        {
            var sealedPaths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
            foreach( var n in _byPath.Values )
            {
                if( !n.Name.Equals( SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                var section = ParentPath( n.Path );
                if( !IsInDefaults( section ) )
                {
                    Error( n.Path, $"'{n.Path}' seals nothing: only a section of a \"Defaults\" can be sealed (a nearer level can't redefine it)." );
                }
                else if( section.Equals( "Defaults:App", StringComparison.OrdinalIgnoreCase ) )
                {
                    Error( n.Path, "\"Defaults:App\" can't be sealed: every App is a nearer level of it (seal its sections instead)." );
                }
                else if( n.Kind != "Boolean" ) Error( n.Path, $"\"{SealedSectionKey}\" must be true or false." );
                else if( n.Value == "true" ) sealedPaths.Add( section );
            }
            if( sealedPaths.Count == 0 ) return;
            foreach( var n in _byPath.Values )
            {
                if( n.Kind == "Null" || n.Name.Equals( SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                var levels = EditorLevels.Of( n.Path );
                for( int i = 1; i < levels.Count; ++i )
                {
                    if( sealedPaths.Contains( levels[i] ) )
                    {
                        Error( n.Path, $"'{n.Path}' can't be set here: '{levels[i]}' is sealed (\"{SealedSectionKey}\": true)." );
                        break;
                    }
                }
            }
        }

        // The objects where a "$LOCK" can be (AppContextConfiguration): in an App ("AppContexts:{b}:App", "AppContexts:{b}:Apps:{a}",
        // "Defaults:App"), in the section of a configurable real object ("AppContexts:{b}:{realObject}") or at the root
        // of an AppContext ("AppContexts:{b}": its patterns then start with the name of a configurable real object).
        static bool IsLockable( string objectPath )
        {
            var s = objectPath.Split( ':' );
            if( s.Length >= 2 && s[0].Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) && s[1].Equals( "App", StringComparison.OrdinalIgnoreCase ) ) return true;
            if( s.Length < 2 || !s[0].Equals( "AppContexts", StringComparison.OrdinalIgnoreCase ) ) return false;
            return s.Length == 2 || !s[2].Equals( CentralConfiguration.RootPathKey, StringComparison.OrdinalIgnoreCase );
        }

        static bool IsStringArray( string json )
        {
            try
            {
                using var d = JsonDocument.Parse( json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
                return d.RootElement.ValueKind == JsonValueKind.Array && d.RootElement.EnumerateArray().All( e => e.ValueKind == JsonValueKind.String );
            }
            catch( JsonException )
            {
                return false;
            }
        }
    }
}
