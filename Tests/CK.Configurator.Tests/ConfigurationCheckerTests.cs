using CK.Configurator.Catalog;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using System.Text.Json.Nodes;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfigurationCheckerTests
{
    static TypeAnalysis Configurable( string fullName, string kind, string name, bool optOut = false, string[]? owners = null, string[]? secrets = null, string? schema = null, string? model = null )
        => new()
        {
            FullName = fullName,
            CSharpName = fullName,
            // The kind of the slots: a client feature (and its options) is in the clients, a party feature in every party.
            Configurable = new ConfigurableType( kind, name, optOut, kind.Contains( "Client" ) ? "Client" : "Party" ),
            OptionOwners = owners ?? [],
            Secrets = secrets?.Select( s => new SecretDeclaration( s ) ).ToList() ?? [],
            ConfigurationSchema = schema != null ? (JsonObject)JsonNode.Parse( schema )! : null,
            ConfigurationModel = model
        };

    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "Sample",
                // A key of the central configuration that a contributor reads ("Domain" and "GlobalDomainPrefix" are
                // the central configuration's own keys: no package declares them).
                CentralKeys = [new CentralKey( "Environment", [] )],
                // The sections of the host (CK.AppHost declares them).
                HostSections = [new HostSection( "Logging", "https://json.schemastore.org/appsettings.json#/definitions/logging", null, null ),
                                new HostSection( "CK-Monitoring", null, null, null )],
                Types =
                [
                    // A configurable real object (its own model). Its specializations are in other packages.
                    new TypeAnalysis
                    {
                        FullName = "Sample.SqlServerConfiguration",
                        CSharpName = "SqlServerConfiguration",
                        RealObject = "SqlServer",
                        Configurable = new ConfigurableType( "ConfigurableRealObject", "SqlServer", false ),
                        ConfigurationModel = "Sample.SqlServerConfiguration",
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Db": { "type": "string" } }, "additionalProperties": false }""" )!
                    },
                    // A configurable singleton (its own model). Its specialization is in another package.
                    new TypeAnalysis
                    {
                        FullName = "Sample.GlobalizationConfiguration",
                        CSharpName = "GlobalizationConfiguration",
                        Singleton = "Globalization",
                        Configurable = new ConfigurableType( "ConfigurableSingleton", "Globalization", false ),
                        ConfigurationModel = "Sample.GlobalizationConfiguration",
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "ActiveCultures": { "type": "string" } }, "additionalProperties": false }""" )!
                    },
                    // A configurable singleton with a secret and a value per deployment (relative to its section).
                    new TypeAnalysis
                    {
                        FullName = "Sample.DemoConfiguration",
                        CSharpName = "DemoConfiguration",
                        Singleton = "Demo",
                        Configurable = new ConfigurableType( "ConfigurableSingleton", "Demo", false ),
                        ConfigurationModel = "Sample.DemoConfiguration",
                        Secrets = [new( "Singleton:AlbertPassword" )],
                        PerDeployment = ["Singleton:Address"],
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "AlbertPassword": {}, "Address": { "type": "string" } }, "additionalProperties": false }""" )!
                    },
                    // A configurable real object with a secret and a value per deployment (relative to its section).
                    new TypeAnalysis
                    {
                        FullName = "Sample.VaultConfiguration",
                        CSharpName = "VaultConfiguration",
                        RealObject = "Vault",
                        Configurable = new ConfigurableType( "ConfigurableRealObject", "Vault", false ),
                        ConfigurationModel = "Sample.VaultConfiguration",
                        Secrets = [new( "RealObject:Password" )],
                        PerDeployment = ["RealObject:Url"],
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Password": {}, "Url": { "type": "string" } }, "additionalProperties": false }""" )!
                    },
                    Configurable( "Sample.HttpEndpoint", "PartyFeature", "HttpEndpoint" ),
                    Configurable( "Sample.InProcess", "PartyFeatureOption", "InProcess", owners: ["Sample.HttpEndpoint"] ),
                    Configurable( "Sample.AuthCenter", "PartyFeature", "AuthCenter" ),
                    Configurable( "Sample.Oidc", "PartyFeatureOption", "Oidc", owners: ["Sample.AuthCenter"], secrets: ["Party:*:ClientSecret"] ),
                    Configurable( "Sample.Core", "PartyFeature", "Core", optOut: true ),
                    Configurable( "Sample.PartyClient", "PartyFeature", "PartyClient", schema: TestAppIdentity.PartyClientSchema ),
                    TestAppIdentity.Type,
                    Configurable( "Sample.NgApp", "PartyClientFeature", "NgApp" )
                ]
            }
        },
        // Two independent specializations of the real object "SqlServer" (the keys of their base and their own). They
        // both declare "Mode", with another type.
        Specialization( "Sample.Pooled", "Sample.PooledSqlServerConfiguration", "PooledSqlServerConfiguration",
                        """{ "Db": { "type": "string" }, "Pool": { "type": "integer" }, "Mode": { "type": "integer" } }""", realObject: "SqlServer" ),
        Specialization( "Sample.Replicated", "Sample.ReplicatedSqlServerConfiguration", "ReplicatedSqlServerConfiguration",
                        """{ "Db": { "type": "string" }, "Replicas": { "type": "integer" }, "Mode": { "type": "string" } }""", realObject: "SqlServer" ),
        // A specialization of the singleton "Globalization".
        Specialization( "Sample.Regional", "Sample.RegionalGlobalizationConfiguration", "RegionalGlobalizationConfiguration",
                        """{ "ActiveCultures": { "type": "string" }, "Region": { "type": "string" } }""", singleton: "Globalization" )
    ] );

    static PackageAnalysis Specialization( string packageId, string fullName, string csharpName, string properties, string? realObject = null, string? singleton = null )
        => new()
        {
            PackageId = packageId,
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = packageId,
                Types =
                [
                    new TypeAnalysis
                    {
                        FullName = fullName,
                        CSharpName = csharpName,
                        RealObject = realObject,
                        Singleton = singleton,
                        ConfigurationModel = fullName,
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( $$"""{ "type": "object", "properties": {{properties}}, "additionalProperties": false }""" )!
                    }
                ]
            }
        };

    static (EditorNodeData[] Nodes, EditorProblemData[] Problems) Check( string text )
    {
        var (nodes, problems) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog );
        return (nodes.ToArray(), problems.ToArray());
    }

    const string _app = "AppContexts:App:App";

    // A catalog with the Cris frontiers (the model CK.Cris.CrisFrontierConfiguration): a client's "Cris" and a remote's
    // "CrisChannel" (a nested model), the named frontiers of an App (its singleton "Cris": a dictionary of models), and
    // the commands of "Acme" (a public one, an internal one).
    static readonly CatalogModel _cris = CreateCrisCatalog();

    static CatalogModel CreateCrisCatalog()
    {
        const string typeNames = """{ "anyOf": [ { "type": "array", "items": { "type": "string", "x-ck-format": "typeName" } }, { "type": "string", "x-ck-format": "typeName" } ] }""";
        const string frontier = $$"""{ "type": "object", "properties": { "Types": {{typeNames}}, "ExcludedTypes": {{typeNames}} }, "additionalProperties": false }""";
        const string withFrontier = $$"""
            { "type": "object", "properties": { "Frontier": { "$ref": "#/$defs/CK.Cris.CrisFrontierConfiguration" } }, "additionalProperties": false,
              "$defs": { "CK.Cris.CrisFrontierConfiguration": {{frontier}} } }
            """;
        return CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "Sample",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Sample",
                    Types =
                    [
                        Configurable( "Sample.PartyClient", "PartyFeature", "PartyClient", schema: TestAppIdentity.PartyClientSchema ),
                        TestAppIdentity.Type,
                        Configurable( "Sample.CrisClient", "PartyClientFeature", "Cris", schema: withFrontier, model: "Sample.CrisClientConfiguration" ),
                        Configurable( "Sample.CrisChannel", "PartyFeature", "CrisChannel", schema: withFrontier ),
                        new TypeAnalysis
                        {
                            FullName = "Sample.CrisConfiguration",
                            CSharpName = "CrisConfiguration",
                            Singleton = "Cris",
                            Configurable = new ConfigurableType( "ConfigurableSingleton", "Cris", false ),
                            ConfigurationModel = "Sample.CrisConfiguration",
                            ConfigurationSchema = (JsonObject)JsonNode.Parse( $$"""
                                { "type": "object", "properties": { "Frontiers": { "type": "object", "additionalProperties": { "$ref": "#/$defs/CK.Cris.CrisFrontierConfiguration" } } }, "additionalProperties": false,
                                  "$defs": { "CK.Cris.CrisFrontierConfiguration": {{frontier}} } }
                                """ )!
                        }
                    ]
                }
            },
            new PackageAnalysis
            {
                PackageId = "Acme",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Acme",
                    Types = [new TypeAnalysis { FullName = "Acme.IOne", CSharpName = "IOne", Command = new CommandDeclaration( false, [], "Public", null ) },
                             new TypeAnalysis { FullName = "Acme.ITwo", CSharpName = "ITwo", Command = new CommandDeclaration( false, [], "Internal", null ) }]
                }
            }
        ] ).ShouldNotBeNull();
    }

    [Test]
    public void the_same_frontier_written_twice_in_an_App_is_a_named_frontier_to_be()
    {
        var problems = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( """
            {
              "AppContexts": { "App": { "App": {
                "Cris": { "Frontiers": { "Shared": { "Types": [ "*, Acme" ] } } },
                "AppIdentity": {
                  "Local": { "PartyClient": {
                    "App": { "Cris": { "Frontier": { "Types": [ "*, Acme", "Acme.IOne, Acme" ] } } },
                    "Admin": { "Cris": { "Frontier": { "Types": [ "Acme.IOne,Acme", "*, Acme" ] } } },
                    "Mini": { "Cris": { "Frontier": { "Types": [ "*, Acme" ] } } },
                    "Other": { "Cris": { "Frontier": { "Types": [ "*, Acme" ], "ExcludedTypes": [ "Acme.IOne, Acme" ] } } },
                    "Named": { "Cris": { "Frontier": { "Types": "Editor" } } },
                    "Named2": { "Cris": { "Frontier": { "Types": [ "Editor" ] } } }
                  } },
                  "Remotes": { "Worker": { "CrisChannel": { "Frontier": { "Types": "*, Acme" } } }, "Defaults": { "CrisChannel": { "Frontier": { "Types": "*, Acme" } } } }
                }
              } } }
            }
            """ ), _cris ).Problems;
        // Each one says where the same frontier is written: a frontier that is one name is already shared, a named
        // frontier is one (an entry of the dictionary of frontiers), a frontier of a "Defaults" is written once.
        var hints = problems.Where( p => p.Severity == "Info" && p.Message.Contains( "named frontier" ) ).ToArray();
        hints.Select( p => p.Path[(_app.Length + 1)..] ).Order().ShouldBe( [
            "AppIdentity:Local:PartyClient:Admin:Cris:Frontier",
            "AppIdentity:Local:PartyClient:App:Cris:Frontier",
            "AppIdentity:Local:PartyClient:Mini:Cris:Frontier",
            "AppIdentity:Remotes:Worker:CrisChannel:Frontier"] );
        hints.Single( p => p.Path.EndsWith( ":Mini:Cris:Frontier" ) ).Message
             .ShouldStartWith( "This frontier is also the one of 'AppIdentity:Remotes:Worker:CrisChannel:Frontier': make it a named frontier" );
    }

    [Test]
    public void the_named_frontiers_of_an_App_are_found_by_their_model()
    {
        var nodes = ConfiguratorEditorService.ReadNodes( """
            {
              "Defaults": { "App": { "Cris": { "Frontiers": { "Shared": { "Types": [ "*, Acme" ] } } } } },
              "AppContexts": {
                "App": { "App": {
                  "Cris": { "Frontiers": { "Workers": { "Types": [ "*, Acme" ], "ExcludedTypes": [ "Acme.ITwo, Acme" ] }, "editor": { "Types": [ "Acme.IOne, Acme" ] }, "shared": { "Types": "None" } } },
                  "AppIdentity": { "Local": { "PartyClient": { "App": { "Cris": { "Frontier": { "Types": "Workers" } } } } } }
                } },
                "Other": { "App": { "Cris": { "Frontiers": { "Elsewhere": { "Types": "None" } } } } }
              }
            }
            """ );
        // Its own ones and the ones of the central "Defaults:App" (merged under every App, key by key: a name once).
        var app = ConfigurationChecker.NamedFrontiers( nodes, _cris, null, _app );
        // "shared" of the App wins over "Shared" of "Defaults:App".
        app.Select( f => f.Name ).ShouldBe( ["editor", "shared", "Workers"] );
        ConfigurationChecker.NamedFrontiers( nodes, _cris, null, "AppContexts:Other:App" ).Select( f => f.Name ).ShouldBe( ["Elsewhere", "Shared"] );
        // FE4-a: with their entries, the one of the App when "Defaults:App" has the same name (a frontier is written whole).
        app[0].Types.ShouldBe( ["Acme.IOne, Acme"] );
        app[1].Types.ShouldBe( ["None"] );
        app[2].Types.ShouldBe( ["*, Acme"] );
        app[2].ExcludedTypes.ShouldBe( ["Acme.ITwo, Acme"] );
    }

    [Test]
    public void the_frontier_candidates_are_the_commands_of_the_set_of_the_App()
    {
        static PackageAnalysis Commands( string id, params (string Name, string Exposure)[] commands )
            => new()
            {
                PackageId = id,
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = id,
                    Types = commands.Select( c => new TypeAnalysis
                    {
                        FullName = $"{id}.{c.Name}",
                        CSharpName = c.Name,
                        Command = new CommandDeclaration( false, [], c.Exposure, null ),
                        Summary = c.Name == "IOne" ? "Does one thing." : null
                    } ).ToList()
                }
            };
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            Commands( "Acme", ("IOne", "Public"), ("ITwo", "Internal"), ("IThree", "Private") ),
            Commands( "Acme.Reports", ("IReport", "Public") ),
            Commands( "Acme.Gone", ("IGone", "Public") ),
            Commands( "Other", ("IOther", "Public") )
        ] ).ShouldNotBeNull();
        // The App references Acme, Acme.Reports and Acme.Gone (Other is not in its set), excludes Acme.Gone and ITwo.
        var set = new EditorAppSet( "AppContexts:A:App", "$A", "A.App.csproj", [], ["Acme", "Acme.Reports", "Acme.Gone"], [],
                                    ["Acme", "Acme.Reports", "Acme.Gone"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], ["*, Acme.Gone"], ["Acme.ITwo,Acme"] );
        ConfiguratorEditorService.GetFrontierCommands( set, catalog ).ShouldBe( [
            new EditorFrontierCommand( "IOne", "Acme.IOne, Acme", "Acme", "Public", "Does one thing." ),
            new EditorFrontierCommand( "IReport", "Acme.Reports.IReport, Acme.Reports", "Acme.Reports", "Public" ),
            new EditorFrontierCommand( "IThree", "Acme.IThree, Acme", "Acme", "Private" )] );
    }

    // A client and a remote with frontiers, and a named frontier.
    const string _frontiers = """
        {
          "AppContexts": { "App": { "App": {
            "Cris": { "Frontiers": { "Workers": { "Types": [ "Acme.ITwo, Acme" ] } } },
            "AppIdentity": {
              "Local": { "PartyClient": {
                "App": { "Cris": { "Frontier": { "Types": [ "Acme.IOne, Acme", "Acme.ITwo,Acme" ] } } }
              } },
              "Remotes": { "Worker": { "CrisChannel": { "Frontier": { "Types": "Acme.ITwo, Acme" } } } }
            }
          } } }
        }
        """;

    [Test]
    public void the_models_of_the_sections_are_what_the_plugins_analyze()
    {
        var nodes = ConfiguratorEditorService.ReadNodes( _frontiers );
        var models = ConfigurationChecker.SectionModels( nodes, _cris, null );
        // The frontier of a client: a section of a nested model, in the section of the client feature (its model).
        models[_app + ":AppIdentity:Local:PartyClient:App:Cris:Frontier"].ShouldBe( "CK.Cris.CrisFrontierConfiguration" );
        models[_app + ":AppIdentity:Local:PartyClient:App:Cris"].ShouldBe( "Sample.CrisClientConfiguration" );
        // A named frontier (an entry of a dictionary of models), the frontier of a remote.
        models[_app + ":Cris:Frontiers:Workers"].ShouldBe( "CK.Cris.CrisFrontierConfiguration" );
        models[_app + ":AppIdentity:Remotes:Worker:CrisChannel:Frontier"].ShouldBe( "CK.Cris.CrisFrontierConfiguration" );
        // An [Internal] command named in the frontier of a client is refused by the plugins of the profile, as the build
        // does (CK.Cris.PartyClient.CKonf): not by the checker.
        ConfigurationChecker.Check( nodes, _cris ).Problems.ShouldNotContain( p => p.Message.Contains( "[Internal]" ) );
    }

    [Test]
    public async System.Threading.Tasks.Task the_plugins_analyze_the_sections_of_their_models_and_their_problems_join_the_view_Async()
    {
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = System.IO.Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        AnalyzeRequest? sent = null;
        const string client = _app + ":AppIdentity:Local:PartyClient:App:Cris:Frontier";
        var opened = catalogs.AddOpened( ConfiguratorCommandsTests.CreateStack(), "2026.12.23", _cris,
                                         pluginModels: ["CK.Cris.CrisFrontierConfiguration"],
                                         analyze: r =>
                                         {
                                             sent = r;
                                             return new AnalyzeResult
                                             {
                                                 Reports = [new SectionReport
                                                 {
                                                     Path = client,
                                                     Entries = [new ReportEntry( client + ":Types:1", "Type", "Command (Internal).", "Refused" )],
                                                     Problems = [new ReportProblem( client + ":Types:1", "Error", "'Acme.ITwo,Acme' is [Internal].", "RemoveEntry", null ),
                                                                 new ReportProblem( client + ":Types", "Error", "Needed.", "AddEntry", "Acme.IThree, Acme" ),
                                                                 new ReportProblem( client + ":Types:0", "Warning", "Something.", null, null )],
                                                     Previews = [new ReportPreview( "Commands", "Acme.IOne", null, null, null, null )]
                                                 }]
                                             };
                                         } );
        var set = new EditorAppSet( _app, "$App", "App.App.csproj", [], ["Acme"], [], ["Acme"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], [] );
        var reports = new EditorPluginReports();
        await reports.UpdateAsync( TestHelper.Monitor, opened, _cris, "C:/Solution/ckonf.jsonc", _frontiers, [set], new EditorLocalCode() );
        // The sections of the models that have analyzers, with their owner: the nearest section of a model (the test's
        // CrisChannel has no model: the owner of its frontier is the remote).
        sent.ShouldNotBeNull();
        sent.App.ShouldBe( "$App" );
        sent.AppPath.ShouldBe( _app );
        sent.Configuration.ShouldBe( _frontiers );
        sent.Sections.Select( s => (s.Path, s.OwnerPath, s.OwnerModel) ).ShouldBe( [
            (_app + ":AppIdentity:Local:PartyClient:App:Cris:Frontier", _app + ":AppIdentity:Local:PartyClient:App:Cris", "Sample.CrisClientConfiguration"),
            (_app + ":AppIdentity:Remotes:Worker:CrisChannel:Frontier", _app + ":AppIdentity:Remotes:Worker", "Remote"),
            (_app + ":Cris:Frontiers:Workers", _app + ":Cris", "Sample.CrisConfiguration")] );
        reports.Reports.ShouldHaveSingleItem().Path.ShouldBe( client );

        // The problems join the view: an entry is not a property, its list is; "RemoveEntry" names the entry.
        var problems = new System.Collections.Generic.List<EditorProblemData>();
        reports.AddProblems( ConfiguratorEditorService.ReadNodes( _frontiers ), problems );
        problems.ShouldBe( [
            new EditorProblemData( client + ":Types", "Error", "'Acme.ITwo,Acme' is [Internal].", "Plugin", EditorProblemData.RemoveEntryFix, "Acme.ITwo,Acme" ),
            new EditorProblemData( client + ":Types", "Error", "Needed.", "Plugin", EditorPluginReports.AddEntryFix, "Acme.IThree, Acme" ),
            new EditorProblemData( client + ":Types", "Warning", "Something.", "Plugin" )] );

        // The same request is not sent again; a skipped App is an information on the App.
        sent = null;
        await reports.UpdateAsync( TestHelper.Monitor, opened, _cris, "C:/Solution/ckonf.jsonc", _frontiers, [set], new EditorLocalCode() );
        sent.ShouldBeNull();
        reports.Reports.ShouldHaveSingleItem();
    }

    // DF1, DF2: the sections of the "Defaults" are analyzed in the parties that inherit them.
    [Test]
    public async System.Threading.Tasks.Task the_inherited_sections_are_analyzed_and_their_problems_are_where_they_are_written_Async()
    {
        const string text = """
            {
              "Defaults": { "App": { "AppIdentity": { "Defaults": { "CrisChannel": { "Frontier": { "Types": [ "Acme.IOne, Acme", "Acme.ITwo, Acme" ] } } } } } },
              "AppContexts": { "App": { "App": { "AppIdentity": { "Remotes": {
                "A": {},
                "B": { "CrisChannel": {} },
                "C": { "CrisChannel": false },
                "D": { "CrisChannel": { "Frontier": { "Types": [ "Acme.IOne, Acme" ] } } }
              } } } } }
            }
            """;
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = System.IO.Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        AnalyzeRequest? sent = null;
        const string written = "Defaults:App:AppIdentity:Defaults:CrisChannel:Frontier";
        string Frontier( string remote ) => $"{_app}:AppIdentity:Remotes:{remote}:CrisChannel:Frontier";
        var opened = catalogs.AddOpened( ConfiguratorCommandsTests.CreateStack(), "2026.12.23", _cris,
                                         pluginModels: ["CK.Cris.CrisFrontierConfiguration"],
                                         analyze: r =>
                                         {
                                             sent = r;
                                             return new AnalyzeResult
                                             {
                                                 Reports = r.Sections.Select( s => new SectionReport
                                                 {
                                                     Path = s.Path,
                                                     Problems = s.Path == Frontier( "D" )
                                                                    ? [new ReportProblem( s.Path, "Error", $"'{s.Path}' is bad.", null, null )]
                                                                    : [new ReportProblem( s.Path + ":Types:1", "Error", $"'{s.Path}:Types:1' is bad.", "RemoveEntry", null )]
                                                 } ).ToList()
                                             };
                                         } );
        var set = new EditorAppSet( _app, "$App", "App.App.csproj", [], ["Acme"], [], ["Acme"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], [] ) { Result = new AppSetResult { Kept = ["Sample", "Acme"] } };
        set.ComputeTypes( _cris );
        var reports = new EditorPluginReports();
        await reports.UpdateAsync( TestHelper.Monitor, opened, _cris, "C:/Solution/ckonf.jsonc", text, [set], new EditorLocalCode() );
        // Not C: it turns the feature off. The feature of this catalog is the one of any party: the local one has it too.
        // The levels are the ones of the App: the projection merges the central "Defaults:App".
        const string local = _app + ":AppIdentity:Local:CrisChannel:Frontier";
        sent.ShouldNotBeNull();
        sent.Sections.Select( s => (s.Path, s.IsInherited) ).ShouldBe( [(local, true), (Frontier( "A" ), true), (Frontier( "B" ), true), (Frontier( "D" ), false)] );
        sent.Sections[1].Levels.ShouldBe( [_app + ":AppIdentity:Remotes:Defaults:CrisChannel:Frontier", _app + ":AppIdentity:Defaults:CrisChannel:Frontier", _app + ":Defaults:CrisChannel:Frontier"] );

        // The problem of A and B is once, on the list of the "Defaults" (its fix is there too); the one of D is its own.
        var problems = new System.Collections.Generic.List<EditorProblemData>();
        reports.AddProblems( ConfiguratorEditorService.ReadNodes( text ), problems );
        problems.ShouldBe( [
            new EditorProblemData( written + ":Types", "Error", $"'{written}:Types:1' is bad.", "Plugin", EditorProblemData.RemoveEntryFix, "Acme.ITwo, Acme" ),
            new EditorProblemData( Frontier( "D" ), "Error", $"'{Frontier( "D" )}' is bad.", "Plugin" )] );
    }

    [Test]
    public async System.Threading.Tasks.Task the_drawings_of_the_plugins_are_in_the_architecture_Async()
    {
        const string text = """
            {
              "AppContexts": { "Back": {
                "SqlServer": { "Db": "x" },
                "Apps": {
                  "$One": { "AppIdentity": { "Defaults": { "AuthCenter": true }, "Local": { "AuthCenter": true, "HttpEndpoint": {} } } },
                  "$Two": { "AppIdentity": { "Local": { "HttpEndpoint": false } } }
                }
              } }
            }
            """;
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "Drawn",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Drawn",
                    Types =
                    [
                        new TypeAnalysis
                        {
                            FullName = "Drawn.SqlServerConfiguration",
                            CSharpName = "SqlServerConfiguration",
                            RealObject = "SqlServer",
                            Configurable = new ConfigurableType( "ConfigurableRealObject", "SqlServer", false ),
                            ConfigurationModel = "Drawn.SqlServerConfiguration"
                        },
                        TestAppIdentity.Type,
                        Configurable( "Drawn.HttpEndpoint", "PartyFeature", "HttpEndpoint", model: "Drawn.HttpEndpointConfiguration" ),
                        Configurable( "Drawn.AuthCenter", "PartyFeature", "AuthCenter", model: "Drawn.AuthCenterConfiguration" )
                    ]
                }
            }
        ] );
        const string sql = "AppContexts:Back:SqlServer";
        const string one = "AppContexts:Back:Apps:$One";
        const string two = "AppContexts:Back:Apps:$Two";
        // A real object, a feature written true or as a section: not the ones that are false.
        var models = ConfigurationChecker.SectionModels( ConfiguratorEditorService.ReadNodes( text ), catalog, null );
        models.Keys.Where( k => !k.Contains( ":Defaults:" ) )
                   .Where( k => k.EndsWith( "SqlServer" ) || k.EndsWith( "AuthCenter" ) || k.EndsWith( "HttpEndpoint" ) )
                   .ShouldBe( [sql, one + ":AppIdentity:Local:AuthCenter", one + ":AppIdentity:Local:HttpEndpoint"], ignoreOrder: true );

        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = System.IO.Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        var database = new ReportDrawing( "Database", "SQL Server", "Medium", [new ReportDrawingItem( "Database", "db", null, null )] );
        var key = new ReportDrawing( "Key", "AuthCenter", "Medium", [] );
        var opened = catalogs.AddOpened( ConfiguratorCommandsTests.CreateStack(), "2026.12.23", catalog,
                                         pluginModels: models.Values.Distinct().ToList(),
                                         analyze: r => new AnalyzeResult
                                         {
                                             // As the worker does: the sections of the App and the real objects that it has.
                                             Reports = r.Sections.Where( s => s.Path == sql || s.Path.StartsWith( r.AppPath ) )
                                                                 .Select( s => new SectionReport { Path = s.Path, Drawing = s.Path == sql ? database : s.Path.EndsWith( "AuthCenter" ) ? key : null } )
                                                                 .ToList()
                                         } );
        EditorAppSet Set( string path, string name ) => new( path, name, "App.csproj", [], ["Acme"], [], ["Acme"],
                                                             new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                                             [], [], [] );
        var reports = new EditorPluginReports();
        await reports.UpdateAsync( TestHelper.Monitor, opened, catalog, "C:/Solution/ckonf.jsonc", text, [Set( one, "$One" ), Set( two, "$Two" )], new EditorLocalCode() );
        // The real object is analyzed for each App: one report, and the Apps that have it.
        reports.Reports.Count( r => r.Path == sql ).ShouldBe( 1 );
        reports.RealObjectApps[sql].ShouldBe( [one, two] );

        var central = CK.Setup.CentralConfiguration.Parse( TestHelper.Monitor, "C:/Solution/ckonf.jsonc", text ).ShouldNotBeNull();
        var nodes = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), catalog ).Nodes;
        var a = EditorPartytecture.Compute( central, nodes, EditorParties.Compute( central, null, nodes ), _ => null, reports.Reports, reports.RealObjectApps );
        var c = a.AppContexts.ShouldHaveSingleItem();
        var o = c.RealObjects.ShouldHaveSingleItem();
        o.Drawing.ShouldBeSameAs( database );
        o.AppPaths.ShouldBe( [one, two] );
        // The section of a "Defaults" is not a section of the party.
        models.ShouldContainKey( one + ":AppIdentity:Defaults:AuthCenter" );
        c.Parties[0].Badges.ShouldBe( [new PartytectureBadgeData( one + ":AppIdentity:Local:AuthCenter", key, null )] );
        c.Parties[1].Badges.ShouldBeEmpty();
    }

    [Test]
    public async System.Threading.Tasks.Task an_App_is_analyzed_by_the_worker_of_its_local_code_or_by_the_worker_of_the_catalog_Async()
    {
        var request = new AnalyzeRequest { AppSet = new AppSetRequest(), CentralFile = "C:/Solution/ckonf.jsonc", Configuration = "{}",
                                           App = "$App", AppPath = _app, LocalAssemblies = ["App.App"] };
        AnalyzeRequest? toLocal = null;
        AnalyzeRequest? toCatalog = null;
        var catalogResult = new AnalyzeResult();
        System.Func<AnalyzeRequest, System.Threading.Tasks.Task<AnalyzeResult?>> catalog = r => { toCatalog = r; return System.Threading.Tasks.Task.FromResult<AnalyzeResult?>( catalogResult ); };
        System.Func<AnalyzeRequest, System.Threading.Tasks.Task<AnalyzeResult?>> Local( AnalyzeResult? result ) => r => { toLocal = r; return System.Threading.Tasks.Task.FromResult( result ); };
        System.Func<System.Threading.Tasks.Task<PluginsResult?>> Plugins( params string[] models ) => () => System.Threading.Tasks.Task.FromResult<PluginsResult?>( new PluginsResult { Models = models } );

        // No worker of the local code: the worker of the catalog.
        var (result, fallback) = await EditorPluginReports.RouteAsync( request, null, null, Local( null ), catalog );
        result.ShouldBeSameAs( catalogResult );
        fallback.ShouldBeNull();
        toLocal.ShouldBeNull();

        // A worker of the local code with the plugins: it analyzes the App with its local assemblies.
        var localResult = new AnalyzeResult();
        (result, fallback) = await EditorPluginReports.RouteAsync( request, Plugins( "CK.Cris.CrisFrontierConfiguration" ), null, Local( localResult ), catalog );
        result.ShouldBeSameAs( localResult );
        fallback.ShouldBeNull();
        toLocal.ShouldNotBeNull().LocalAssemblies.ShouldBe( ["App.App"] );

        // An App that its configuration skips is skipped by any worker: no fallback.
        var skipped = new AnalyzeResult { Skipped = "No package builds the client 'App'." };
        (result, fallback) = await EditorPluginReports.RouteAsync( request, Plugins( "CK.Cris.CrisFrontierConfiguration" ), null, Local( skipped ), catalog );
        result.ShouldBeSameAs( skipped );
        fallback.ShouldBeNull();

        // A load error falls back to the worker of the catalog, without the local assemblies: the fallback says why.
        toCatalog = null;
        var loadError = new AnalyzeResult { Skipped = "Could not load type 'X'.", IsLoadError = true };
        (result, fallback) = await EditorPluginReports.RouteAsync( request, Plugins( "CK.Cris.CrisFrontierConfiguration" ), null, Local( loadError ), catalog );
        result.ShouldBeSameAs( catalogResult );
        fallback.ShouldBe( "Could not load type 'X'." );
        toCatalog.ShouldNotBeNull().LocalAssemblies.ShouldBeEmpty();
        toCatalog.Sections.ShouldBeSameAs( request.Sections );

        // A worker that failed, or that was built without the plugins, falls back too.
        (result, fallback) = await EditorPluginReports.RouteAsync( request, Plugins( "CK.Cris.CrisFrontierConfiguration" ), null, Local( null ), catalog );
        result.ShouldBeSameAs( catalogResult );
        fallback.ShouldBe( "the worker of its local code failed (see the logs)" );
        toLocal = null;
        (result, fallback) = await EditorPluginReports.RouteAsync( request, Plugins(), "it doesn't build with them", Local( localResult ), catalog );
        result.ShouldBeSameAs( catalogResult );
        fallback.ShouldBe( "it doesn't build with them" );
        toLocal.ShouldBeNull();
    }

    [Test]
    public async System.Threading.Tasks.Task the_worker_of_the_catalog_does_not_judge_the_entries_of_the_local_code_Async()
    {
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = System.IO.Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        const string client = _app + ":AppIdentity:Local:PartyClient:App:Cris:Frontier";
        var configuration = _frontiers.Replace( "\"Acme.IOne, Acme\", \"Acme.ITwo,Acme\"",
                                                "\"App.ILocal, App.App\", \"*, app.app\", \"Acme.IGone, Acme\"" );
        var opened = catalogs.AddOpened( ConfiguratorCommandsTests.CreateStack(), "2026.12.23", _cris,
                                         pluginModels: ["CK.Cris.CrisFrontierConfiguration"],
                                         analyze: r => new AnalyzeResult
                                         {
                                             Reports = [new SectionReport
                                             {
                                                 Path = client,
                                                 Entries = [new ReportEntry( client + ":Types:0", "Type", null, "Unknown" ),
                                                            new ReportEntry( client + ":Types:1", "Glob", "0 types", "Known" ),
                                                            new ReportEntry( client + ":Types:2", "Type", null, "Unknown" )],
                                                 Problems = [new ReportProblem( client + ":Types:0", "Error", "'App.ILocal, App.App' is not a Poco type of the App.", "RemoveEntry", null ),
                                                             new ReportProblem( client + ":Types:1", "Warning", "'*, app.app' matches nothing.", null, null ),
                                                             new ReportProblem( client + ":Types:2", "Error", "'Acme.IGone, Acme' is not a Poco type of the App.", "RemoveEntry", null )],
                                                 Previews = [new ReportPreview( "Commands", "Acme.IOne", null, null, null, null ),
                                                             new ReportPreview( "All types", "Acme.IOne", "Command", null, null, null ),
                                                             new ReportPreview( "All types", "string", "Basic (protocol)", null, null, null )]
                                             }]
                                         } );
        var set = new EditorAppSet( _app, "$App", "App.App.csproj", ["App.App"], ["Acme"], [], ["Acme"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], [] );
        var reports = new EditorPluginReports();
        // No worker of the local code runs (the solution has just been opened): the local types are unknown to the worker
        // of the catalog, this is not an error, and "RemoveEntry" would remove a valid entry.
        // The second update uses the kept result.
        for( int i = 0; i < 2; ++i )
        {
            await reports.UpdateAsync( TestHelper.Monitor, opened, _cris, "C:/Solution/ckonf.jsonc", configuration, [set], new EditorLocalCode() );
            var report = reports.Reports.ShouldHaveSingleItem();
            report.Entries.Select( e => e.Path ).ShouldBe( [client + ":Types:2"] );
            report.Previews.Count.ShouldBe( 3 );
            // The list of all the types is read on demand.
            reports.GetFrontierTypes( client.ToUpperInvariant() ).Select( p => p.Text ).ShouldBe( ["Acme.IOne", "string"] );
            reports.GetFrontierTypes( client + ":Types" ).ShouldBeEmpty();
            var problems = new System.Collections.Generic.List<EditorProblemData>();
            reports.AddProblems( ConfiguratorEditorService.ReadNodes( configuration ), problems );
            problems.ShouldBe( [
                new EditorProblemData( _app, "Info", "The entries of the local code of this App ('App.ILocal, App.App', '*, app.app') are not checked yet, and the previews don't have its types: the check by the builders loads it.", "Plugin" ),
                new EditorProblemData( client + ":Types", "Error", "'Acme.IGone, Acme' is not a Poco type of the App.", "Plugin", EditorProblemData.RemoveEntryFix, "Acme.IGone, Acme" )] );
        }
    }

    [Test]
    public async System.Threading.Tasks.Task an_App_that_the_plugins_skip_has_an_information_Async()
    {
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = System.IO.Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        var opened = catalogs.AddOpened( ConfiguratorCommandsTests.CreateStack(), "2026.12.23", _cris,
                                         pluginModels: ["CK.Cris.CrisFrontierConfiguration"],
                                         analyze: r => new AnalyzeResult { Skipped = "No package builds the client 'App'." } );
        var set = new EditorAppSet( _app, "$App", "App.App.csproj", [], ["Acme"], [], ["Acme"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], [] );
        var reports = new EditorPluginReports();
        await reports.UpdateAsync( TestHelper.Monitor, opened, _cris, "C:/Solution/ckonf.jsonc", _frontiers, [set], new EditorLocalCode() );
        var problems = new System.Collections.Generic.List<EditorProblemData>();
        reports.AddProblems( ConfiguratorEditorService.ReadNodes( _frontiers ), problems );
        problems.ShouldBe( [new EditorProblemData( _app, "Info", "The plugins of the profile don't analyze this App: No package builds the client 'App'.", "Plugin" )] );
    }

    [TestCase( "AllExchangeable", null )]
    [TestCase( "*, Acme", null )]
    [TestCase( "Acme.IOne, Acme, Version=1.0.0.0", null )]
    [TestCase( " ", "an entry is empty." )]
    [TestCase( ", Acme", "', Acme' is not a type name" )]
    [TestCase( "Acme.IOne,", "'Acme.IOne,' is not a type name" )]
    public void the_entries_of_a_list_of_type_names_are_checked( string entry, string? error )
    {
        var e = SchemaChecker.TypeNameError( entry );
        if( error == null ) e.ShouldBeNull();
        else e.ShouldNotBeNull().ShouldStartWith( error );

        // In a client's "Types" ([ConfigurationTypeNames]): a string is one entry, never split on its comma.
        var (_, problems) = Check( $$"""
            { "AppContexts": { "App": { "App": { "AppIdentity": { "Local": { "PartyClient": { "App": { "Types": {{System.Text.Json.JsonSerializer.Serialize( entry )}} } } } } } } } }
            """ );
        var p = problems.Where( p => p.Message.StartsWith( "'Types':" ) ).ToArray();
        if( error == null ) p.ShouldBeEmpty();
        else p.Single().Message.ShouldBe( $"'Types': {e}" );
    }

    [Test]
    public void a_valid_document_is_typed_by_the_catalog()
    {
        var (nodes, problems) = Check( """
            {
              "$configurator": { "World": "w", "Version": "v" },
              "Domain": "CK/Sample",
              "GlobalDomainPrefix": "CK",
              "Environment": "#Dev",
              "$PER_DEPLOYMENT": [ "Defaults:App:AppIdentity:Remotes:*:KeyManagement:AutoTrustKey" ],
              "Defaults": { "App": { "Logging": {}, "Globalization": { "ActiveCultures": "en" }, "$LOCK": { "Logging": "Init" } } },
              "AppContexts": {
                "App": {
                  "$PER_DEPLOYMENT": [ "App:Local:PublicUrl" ],
                  "SqlServer": { "Db": "x", "$LOCK": { "Db": "Compile" }, "$PER_DEPLOYMENT": [ "Db" ] },
                  "$LOCK": { "SqlServer:Db": "Compile" },
                  "App": {
                    "Globalization": { "ActiveCultures": "fr, en" },
                    "AppIdentity": {
                      "Local": {
                        "PublicUrl": "https://example.com",
                        "HttpEndpoint": { "InProcess": true },
                        "AuthCenter": { "Oidc": { "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret" } } } },
                        "Core": true,
                        "PartyClient": { "App": { "NgApp": true, "Types": [] } }
                      },
                      "Remotes": { "Center": { "Address": "tcp:x", "AuthCenter": true }, "Defaults": { "Address": "tcp:y", "Core": true } },
                      "Defaults": { "HttpEndpoint": {}, "Address": "tcp:z" }
                    },
                    "CK-Monitoring": {}
                  }
                }
              }
            }
            """ );
        problems.ShouldBeEmpty();
        string? Role( string path ) => nodes.Single( n => n.Path == path ).Role;
        Role( "AppContexts:App" ).ShouldBe( "AppContext" );
        // A configurable real object is a root key of its AppContext, a configurable singleton a root key of its App.
        Role( "AppContexts:App:SqlServer" ).ShouldBe( "RealObject" );
        nodes.Single( n => n.Path == "AppContexts:App:SqlServer" ).TypeName.ShouldBe( "SqlServer" );
        Role( _app ).ShouldBe( "App" );
        Role( _app + ":Globalization" ).ShouldBe( "Singleton" );
        nodes.Single( n => n.Path == _app + ":Globalization" ).TypeName.ShouldBe( "Globalization" );
        Role( "Defaults:App:Globalization" ).ShouldBe( "Singleton" );
        Role( _app + ":AppIdentity" ).ShouldBe( "Singleton" );
        Role( _app + ":AppIdentity:Local" ).ShouldBe( "Party" );
        Role( _app + ":AppIdentity:Local:HttpEndpoint" ).ShouldBe( "PartyFeature" );
        Role( _app + ":AppIdentity:Local:HttpEndpoint:InProcess" ).ShouldBe( "PartyFeatureOption" );
        Role( _app + ":AppIdentity:Local:PartyClient" ).ShouldBe( "PartyFeature" );
        Role( _app + ":AppIdentity:Local:PartyClient:App" ).ShouldBe( "Client" );
        Role( _app + ":AppIdentity:Local:PartyClient:App:NgApp" ).ShouldBe( "ClientFeature" );
        Role( _app + ":AppIdentity:Local:PublicUrl" ).ShouldBeNull();
        Role( _app + ":AppIdentity:Remotes:Center" ).ShouldBe( "Remote" );
        Role( _app + ":AppIdentity:Remotes:Center:AuthCenter" ).ShouldBe( "PartyFeature" );
        Role( _app + ":AppIdentity:Defaults" ).ShouldBe( "PartyDefaults" );
        Role( _app + ":AppIdentity:Defaults:HttpEndpoint" ).ShouldBe( "PartyFeature" );
        Role( _app + ":AppIdentity:Remotes:Defaults" ).ShouldBe( "PartyDefaults" );
        Role( _app + ":CK-Monitoring" ).ShouldBe( "HostSection" );
        Role( "Defaults:App:Logging" ).ShouldBe( "HostSection" );
        nodes.Single( n => n.Path == _app + ":AppIdentity:Local:AuthCenter:Oidc" ).TypeName.ShouldBe( "Oidc" );
    }

    [TestCase( """{ "Unknown": 1 }""", "Unknown", "Warning", "Unknown root key 'Unknown'" )]
    [TestCase( """{ "$configurator": { "World": "w" } }""", "$configurator", "Error", "\"$configurator\" must be" )]
    [TestCase( """{ "AppContexts": { "B": { "RootPath": "B" } } }""", "AppContexts:B", "Error", "The AppContext 'B' has no App: it has one App (\"App\": { ... }) or several (\"Apps\": { \"$Party\": { ... }, ... })." )]
    [TestCase( """{ "AppContexts": { "B": { "Apps": {} } } }""", "AppContexts:B:Apps", "Error", "\"Apps\" of the AppContext 'B' has no App: it has at least one" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Apps": { "$X": {} } } } }""", "AppContexts:B", "Error", "The AppContext 'B' defines \"App\" and \"Apps\"" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Apps2": [] } } }""", "AppContexts:B:Apps2", "Warning", "Unknown key 'Apps2' in the AppContext 'B'" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Aspects": {} } } }""", "AppContexts:B:Aspects", "Warning", "Unknown key 'Aspects' in the AppContext 'B': its keys are RootPath, App (or Apps) and its configurable real objects" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Oracle": {} } } }""", "AppContexts:B:Oracle", "Warning", "'Oracle' is not a configurable real object of the catalog" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "SqlServer": false } } }""", "AppContexts:B:SqlServer", "Error", "The real object 'SqlServer' must be true or a section" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "SqlServer": { "Nope": 1 } } } }""", "AppContexts:B:SqlServer:Nope", "Error", "Unknown key 'Nope'" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Globalization": {} } } }""", "AppContexts:B:Globalization", "Error", "'Globalization' is a configurable singleton: it is configured by an App" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "SqlServer": {} } } } }""", "AppContexts:B:App:SqlServer", "Error", "'SqlServer' is a configurable real object: it is configured by the AppContext" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "SqlServer": { "$LOCK": { "Db": "Later" } } } } }""", "AppContexts:B:SqlServer:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "$LOCK": { "SqlServer:Db": "Later" } } } }""", "AppContexts:B:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "RootPath": { "$LOCK": { "X": "Init" } } } } }""", "AppContexts:B:RootPath:$LOCK", "Error", "it is outside them" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Globalization": false } } } }""", "AppContexts:B:App:Globalization", "Error", "The singleton 'Globalization' must be true or a section" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Globalization": { "Cultures": "fr" } } } } }""", "AppContexts:B:App:Globalization:Cultures", "Error", "Unknown key 'Cultures'" )]
    [TestCase( """{ "Defaults": { "App": { "Globalization": { "ActiveCultures": 3 } } } }""", "Defaults:App:Globalization:ActiveCultures", "Error", "ActiveCultures" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Aspects": {} } } } }""", "AppContexts:B:App:Aspects", "Warning", "Unknown key 'Aspects' of the App" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "Nope": true } } } } } }""", "AppContexts:B:App:AppIdentity:Local:Nope", "Warning", "'Nope' is not a party feature of the catalog" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "HttpEndpoint": "yes" } } } } } }""", "AppContexts:B:App:AppIdentity:Local:HttpEndpoint", "Error", "'HttpEndpoint' must be true, false or a section." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Oidc": true } } } } } } }""", "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Oidc", "Warning", "'Oidc' is an option of 'AuthCenter', not of 'HttpEndpoint'." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "AuthCenter": { "Oidc": { "G": { "ClientSecret": "s3cr3t" } } } } } } } } }""", "AppContexts:B:App:AppIdentity:Local:AuthCenter:Oidc:G:ClientSecret", "Error", "'ClientSecret' is a secret" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Demo": { "AlbertPassword": "s3cr3t" } } } } }""", "AppContexts:B:App:Demo:AlbertPassword", "Error", "'AlbertPassword' is a secret" )]
    [TestCase( """{ "Defaults": { "App": { "Demo": { "AlbertPassword": "s3cr3t" } } } }""", "Defaults:App:Demo:AlbertPassword", "Error", "'AlbertPassword' is a secret" )]
    [TestCase( """{ "AppContexts": { "B": { "App": {}, "Vault": { "Password": "s3cr3t" } } } }""", "AppContexts:B:Vault:Password", "Error", "'Password' is a secret" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "PartyClient": { "App": { "Unknown": true } } } } } } } }""", "AppContexts:B:App:AppIdentity:Local:PartyClient:App:Unknown", "Warning", "'Unknown' is not a client feature of the catalog." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "$LOCK": { "Local:HttpEndpoint:Urls": "Later" } } } } }""", "AppContexts:B:App:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "$LOCK": { "X": "Run" } } } } }""", "AppContexts:B:App:$LOCK:X", "Warning", "A lock at \"Run\" restricts nothing" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "$PER_DEPLOYMENT": [ 1 ] } } } }""", "AppContexts:B:App:$PER_DEPLOYMENT", "Error", "\"$PER_DEPLOYMENT\" must be an array of paths" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Logging": { "$SECRET": "k", "Other": 1 } } } } }""", "AppContexts:B:App:Logging:$SECRET", "Error", "must be the only key of its object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Logging": { "$SECRET": "k", "$DEV_DEFAULT": "d", "Other": 1 } } } } }""", "AppContexts:B:App:Logging:$SECRET", "Error", "must be the only key of its object (with its optional \"$DEV_DEFAULT\")" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Logging": { "$DEV_DEFAULT": "d" } } } } }""", "AppContexts:B:App:Logging:$DEV_DEFAULT", "Error", "is the development default of a secret handle" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Logging": { "$SECRET": "k", "$DEV_DEFAULT": 3 } } } } }""", "AppContexts:B:App:Logging:$DEV_DEFAULT", "Error", "is the development default of a secret handle" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Nope": {} } } } }""", "AppContexts:B:App:Nope", "Warning", "Unknown key 'Nope' of the App" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "DiscoverAssembliesFromPath": true } } } }""", "AppContexts:B:App:DiscoverAssembliesFromPath", "Error", "An App has no \"DiscoverAssembliesFromPath\": its packages are the references of its App project" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Assemblies": [] } } } }""", "AppContexts:B:App:Assemblies", "Error", "An App has no \"Assemblies\"" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Defaults": { "Nope": 1 } } } } } }""", "AppContexts:B:App:AppIdentity:Defaults:Nope", "Warning", "Unknown key 'Nope' in \"Defaults\": no section below reads it" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Defaults": { "PublicUrl": "x" } } } } } }""", "AppContexts:B:App:AppIdentity:Defaults:PublicUrl", "Warning", "Unknown key 'PublicUrl' in \"Defaults\"" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Remotes": { "X": { "Nope": true } } } } } } }""", "AppContexts:B:App:AppIdentity:Remotes:X:Nope", "Warning", "'Nope' is not a party feature of the catalog" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Remotes": { "X": { "Address": 3 } } } } } } }""", "AppContexts:B:App:AppIdentity:Remotes:X:Address", "Error", "'Address' is a string" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "PartyClient": { "App": 3 } } } } } } }""", "AppContexts:B:App:AppIdentity:Local:PartyClient:App", "Error", "'App' is a section, true or false." )]
    [TestCase( """{ "Defaults": { "Party": {} } }""", "Defaults:Party", "Warning", "Unknown key 'Party' in \"Defaults\"" )]
    [TestCase( """{ "$LOCK": { "Domain": "Compile" } }""", "$LOCK", "Error", "it is outside them" )]
    public void problems( string text, string path, string severity, string message )
    {
        var (_, problems) = Check( text );
        var p = problems.ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( severity );
        p.Message.ShouldContain( message );
    }

    [TestCase( "\"s3cr3t\"", "is a secret: write a handle, { \"$SECRET\": \"(auto)\" }, not its value" )]
    [TestCase( """{ "$SECRET?": "G:ClientSecret" }""", "The code decides whether a secret may be missing (a nullable property): write \"$SECRET\"." )]
    [TestCase( """{ "$SECRET": "Bad Name" }""", "Invalid secret name 'Bad Name'" )]
    [TestCase( """{ "$SECRET": "G:ClientSecret", "$DEV_DEFAULT": "s3cr3t" }""", null )]
    [TestCase( """{ "$SECRET": "(auto)" }""", null )]
    [TestCase( """{ "$SECRET": "Back:{Name}:Secret" }""", "has a placeholder: only the handles of a fleet App" )]
    [TestCase( """{ "$SECRET": "G", "$DEV_DEFAULT": "db-{Index}" }""", "The development default 'db-{Index}' has a placeholder" )]
    public void a_secret_is_a_handle_with_a_valid_or_automatic_name( string value, string? error )
    {
        var (_, problems) = Check( $$"""{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "AuthCenter": { "Oidc": { "G": { "ClientSecret": {{value}} } } } } } } } } }""" );
        if( error == null ) problems.ShouldBeEmpty();
        else problems.ShouldHaveSingleItem().ShouldSatisfyAllConditions( p => p.Severity.ShouldBe( "Error" ), p => p.Message.ShouldContain( error ) );
    }

    [Test]
    public void the_placeholders_of_an_instance_are_for_the_handles_of_a_fleet_App()
    {
        Check( """{ "AppContexts": { "B": { "App": { "InstanceCount": 2, "AppIdentity": { "Local": { "AuthCenter": { "Oidc": { "G": { "ClientSecret": { "$SECRET": "Back:{Name}:Secret", "$DEV_DEFAULT": "s-{Index}" } } } } } } } } } }""" )
            .Problems.ShouldNotContain( p => p.Message.Contains( "placeholder" ) );
    }

    static readonly CatalogModel _requirements = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "Sample",
                Types =
                [
                    Configurable( "Sample.AuthCenter", "PartyFeature", "AuthCenter" ),
                    Configurable( "Sample.MailSender", "PartyFeature", "MailSender" ),
                    TestAppIdentity.Type,
                    Configurable( "Sample.Password", "PartyFeatureOption", "Password", owners: ["Sample.AuthCenter"] ),
                    Requiring( Configurable( "Sample.PasswordLost", "PartyFeatureOption", "PasswordLost", owners: ["Sample.AuthCenter"] ),
                               "Sample.Password", "Sample.MailSender" ),
                    Requiring( Configurable( "Sample.AutoLost", "PartyFeatureOption", "AutoLost", optOut: true, owners: ["Sample.AuthCenter"] ),
                               "Sample.PasswordLost" ),
                    Requiring( Configurable( "Sample.Audit", "PartyFeatureOption", "Audit", optOut: true, owners: ["Sample.AuthCenter"] ),
                               "Sample.AutoLost" )
                ]
            }
        }
    ] );

    static TypeAnalysis Requiring( TypeAnalysis t, params string[] targets )
        => new()
        {
            FullName = t.FullName,
            CSharpName = t.CSharpName,
            Configurable = t.Configurable,
            OptionOwners = t.OptionOwners,
            Relations = targets.Select( r => new TypeRelation( "Requires", r, IsOptional: false ) ).ToList()
        };

    // The features of the web clients: NgApp requires TypeScript and implements IWebAppBuild; Hosting requires the party
    // feature HttpEndpoint and an IWebAppBuild.
    static readonly CatalogModel _features = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "Sample",
                Types =
                [
                    TestAppIdentity.Type,
                    Configurable( "Sample.PartyClient", "PartyFeature", "PartyClient", schema: TestAppIdentity.PartyClientSchema ),
                    Configurable( "Sample.HttpEndpoint", "PartyFeature", "HttpEndpoint" ),
                    Option( "Sample.InProcess", "PartyFeatureOption", "InProcess", "Sample.HttpEndpoint" ),
                    Configurable( "Sample.TypeScript", "PartyClientFeature", "TypeScript" ),
                    Option( "Sample.Strict", "PartyClientFeatureOption", "Strict", "Sample.TypeScript" ),
                    Option( "Sample.DesktopNgApp", "PartyClientFeatureOption", "DesktopNgApp", "Sample.NgApp", "Sample.InProcess" ),
                    Option( "Sample.Checked", "PartyClientFeatureOption", "Checked", "Sample.NgApp", "Sample.Strict" ),
                    new TypeAnalysis
                    {
                        FullName = "Sample.NgApp",
                        CSharpName = "Sample.NgApp",
                        Configurable = new ConfigurableType( "PartyClientFeature", "NgApp", false, "Client" ),
                        Relations = [new TypeRelation( "Requires", "Sample.TypeScript", IsOptional: false )],
                        Abstractions = ["Sample.IWebAppBuild"]
                    },
                    Requiring( Configurable( "Sample.Hosting", "PartyClientFeature", "Hosting" ), "Sample.HttpEndpoint", "Sample.IWebAppBuild" )
                ]
            }
        }
    ] );

    static TypeAnalysis Option( string fullName, string kind, string name, string owner, params string[] requires ) => new TypeAnalysis
    {
        FullName = fullName,
        CSharpName = fullName,
        Configurable = new ConfigurableType( kind, name, false, null ),
        OptionOwners = [owner],
        Relations = [.. requires.Select( r => new TypeRelation( "Requires", r, IsOptional: false ) )]
    };

    [Test]
    public void an_option_requires_the_option_of_another_feature()
    {
        const string admin = "AppContexts:B:App:AppIdentity:Local:PartyClient:Admin";
        const string desktop = """{ "NgApp": { "DesktopNgApp": true } }""";
        // An option of the party, for an option of a client.
        CheckFeatures( desktop, """ "HttpEndpoint": { "InProcess": true }, """ ).ShouldBeEmpty();
        foreach( var local in new[] { "", """ "HttpEndpoint": true, """, """ "HttpEndpoint": false, """, """ "HttpEndpoint": { "InProcess": false }, """ } )
        {
            var p = CheckFeatures( desktop, local ).Where( x => x.Severity == "Error" ).ShouldHaveSingleItem();
            p.Path.ShouldBe( $"{admin}:NgApp:DesktopNgApp" );
            p.Message.ShouldBe( "The option 'DesktopNgApp' requires the option 'InProcess' of the party feature 'HttpEndpoint' that is disabled." );
        }
        // An option of another feature of the client.
        CheckFeatures( """{ "NgApp": { "Checked": true }, "TypeScript": { "Strict": true } }""" ).ShouldBeEmpty();
        CheckFeatures( """{ "NgApp": { "Checked": true } }""" ).ShouldHaveSingleItem()
            .Message.ShouldBe( "The option 'Checked' requires the option 'Strict' of the client feature 'TypeScript' that is disabled." );
    }

    static EditorProblemData[] CheckFeatures( string client, string local = "" )
    {
        var text = $$"""
            {
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { {{local}} "PartyClient": { "Admin": {{client}} } } } } } }
            }
            """;
        return ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _features ).Problems.ToArray();
    }

    [Test]
    public void a_feature_requires_its_requirements_in_its_scope()
    {
        const string admin = "AppContexts:B:App:AppIdentity:Local:PartyClient:Admin";
        // NgApp brings the TypeScript that it requires.
        CheckFeatures( """{ "NgApp": true }""" ).ShouldBeEmpty();
        // TypeScript turned off: the error of the build, the fix declares TypeScript next to it.
        var p = CheckFeatures( """{ "NgApp": true, "TypeScript": false }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{admin}:NgApp" );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldBe( "The client feature 'NgApp' requires the client feature 'TypeScript' that the client 'Admin' doesn't have." );
        p.Fix.ShouldBe( EditorProblemData.DeclareFix );
        p.FixArgument.ShouldBe( $"{admin}:TypeScript" );
        CheckFeatures( """{ "NgApp": true, "TypeScript": true }""" ).ShouldBeEmpty();
        // A feature turned off is not checked.
        CheckFeatures( """{ "NgApp": false }""" ).ShouldBeEmpty();

        // Hosting requires the party feature HttpEndpoint (its party has it) and an IWebAppBuild (a feature of the client
        // implements it: NgApp, the only one, is the fix).
        var problems = CheckFeatures( """{ "Hosting": true }""" );
        problems.Select( x => (x.Message, x.FixArgument) ).ShouldBe(
        [
            ("The client feature 'Hosting' requires the party feature 'HttpEndpoint' that the client 'Admin' doesn't have.", "AppContexts:B:App:AppIdentity:Local:HttpEndpoint"),
            ("The client feature 'Hosting' requires IWebAppBuild (NgApp) that the client 'Admin' doesn't have: a feature that implements it.", $"{admin}:NgApp")
        ], ignoreOrder: true );
        CheckFeatures( """{ "Hosting": true, "NgApp": true }""", local: """ "HttpEndpoint": true, """ ).ShouldBeEmpty();
    }

    // The spaces of the clients (DS5): TypeScript covers the TypeScript space, NgApp the Angular space and the TypeScript
    // space that it extends; a TypeScript package, an Angular package and a type in no space.
    static readonly CatalogModel _spaces = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "Sample",
                Types =
                [
                    TestAppIdentity.Type,
                    Configurable( "Sample.PartyClient", "PartyFeature", "PartyClient", schema: TestAppIdentity.PartyClientSchema ),
                    new TypeAnalysis
                    {
                        FullName = "Sample.TypeScript",
                        CSharpName = "Sample.TypeScript",
                        Configurable = new ConfigurableType( "PartyClientFeature", "TypeScript", false, "Client", Space: ["Sample.ITSSpaceKindAttribute"] )
                    },
                    new TypeAnalysis
                    {
                        FullName = "Sample.NgApp",
                        CSharpName = "Sample.NgApp",
                        Configurable = new ConfigurableType( "PartyClientFeature", "NgApp", false, "Client", Space: ["Sample.INgSpaceKindAttribute", "Sample.ITSSpaceKindAttribute"] )
                    },
                    new TypeAnalysis { FullName = "Sample.TsPackage", CSharpName = "Sample.TsPackage", Spaces = ["Sample.ITSSpaceKindAttribute"] },
                    new TypeAnalysis { FullName = "Sample.NgPackage", CSharpName = "Sample.NgPackage", Spaces = ["Sample.INgSpaceKindAttribute", "Sample.ITSSpaceKindAttribute"] },
                    new TypeAnalysis { FullName = "Sample.Free", CSharpName = "Sample.Free" },
                    new TypeAnalysis { FullName = "Sample.IThing", CSharpName = "Sample.IThing", Kinds = CKomposableKinds.Poco },
                    new TypeAnalysis { FullName = "Sample.Service", CSharpName = "Sample.Service", Kinds = CKomposableKinds.AutoService },
                    new TypeAnalysis { FullName = "Sample.Plain", CSharpName = "Sample.Plain", Kinds = CKomposableKinds.ResourceGroup, ResourceGroup = ResourceGroupKind.Group }
                ]
            }
        }
    ] );

    static EditorProblemData[] CheckSpaces( string client )
    {
        var text = $$"""
            {
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "PartyClient": { "Admin": {{client}} } } } } } }
            }
            """;
        return ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _spaces ).Problems.ToArray();
    }

    [Test]
    public void a_type_of_a_client_must_be_in_the_spaces_of_its_features()
    {
        const string admin = "AppContexts:B:App:AppIdentity:Local:PartyClient:Admin";
        // The least feature that covers it is the fix.
        var p = CheckSpaces( """{ "Types": ["Sample.TsPackage, Sample"] }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{admin}:Types" );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldBe( "'Sample.TsPackage, Sample' is in the space of ITSSpaceKindAttribute that the features of the client 'Admin' don't cover: declare \"TypeScript\" or remove it." );
        p.Fix.ShouldBe( EditorProblemData.DeclareFix );
        p.FixArgument.ShouldBe( $"{admin}:TypeScript" );
        CheckSpaces( """{ "Types": ["Sample.TsPackage, Sample"], "TypeScript": true }""" ).ShouldBeEmpty();
        // NgApp covers the TypeScript space too.
        CheckSpaces( """{ "Types": ["Sample.TsPackage, Sample"], "NgApp": true }""" ).ShouldBeEmpty();
        // TypeScript doesn't cover the Angular space; turned off, NgApp doesn't either.
        p = CheckSpaces( """{ "Types": ["Sample.NgPackage, Sample"], "TypeScript": true }""" ).ShouldHaveSingleItem();
        p.Message.ShouldBe( "'Sample.NgPackage, Sample' is in the space of INgSpaceKindAttribute that the features of the client 'Admin' don't cover: declare \"NgApp\" or remove it." );
        p.FixArgument.ShouldBe( $"{admin}:NgApp" );
        CheckSpaces( """{ "Types": ["Sample.NgPackage, Sample"], "NgApp": false } """ ).ShouldHaveSingleItem().FixArgument.ShouldBe( $"{admin}:NgApp" );
        CheckSpaces( """{ "Types": ["Sample.NgPackage, Sample"], "NgApp": true }""" ).ShouldBeEmpty();
        // A "*, Assembly" brings the types of the spaces: it is not checked here.
        CheckSpaces( """{ "Types": ["*, Sample"] }""" ).ShouldBeEmpty();
    }

    [Test]
    public void a_client_names_the_types_of_its_spaces_only()
    {
        const string admin = "AppContexts:B:App:AppIdentity:Local:PartyClient:Admin";
        // A client feature is a root by its key: naming it is redundant.
        var p = CheckSpaces( """{ "Types": ["Sample.NgApp, Sample"], "NgApp": true }""" ).ShouldHaveSingleItem();
        p.Severity.ShouldBe( "Warning" );
        p.Message.ShouldBe( "'Sample.NgApp, Sample' is the client feature \"NgApp\": its key declares it in the client 'Admin': remove it." );
        p.Fix.ShouldBe( EditorProblemData.RemoveEntryFix );
        p.FixArgument.ShouldBe( "Sample.NgApp, Sample" );
        CheckSpaces( """{ "Types": ["Sample.NgApp, Sample"] }""" ).ShouldHaveSingleItem()
            .Message.ShouldBe( "'Sample.NgApp, Sample' is the client feature \"NgApp\": declare \"NgApp\" in the client 'Admin' and remove it." );
        // A Poco type is not a type of a client: it travels by its frontier, or a package of the client registers it.
        p = CheckSpaces( """{ "Types": ["Sample.IThing, Sample"] }""" ).ShouldHaveSingleItem();
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldBe( "'Sample.IThing, Sample' is a Poco type: it is not a type of the client 'Admin' (its \"Types\" are packages), it travels by its frontier (add it to its frontier) or a package of the client registers it: remove it." );
        p.Fix.ShouldBe( EditorProblemData.RemoveEntryFix );
        p.FixArgument.ShouldBe( "Sample.IThing, Sample" );
        // A service, a package in no space, any other type: a client uses the services of its App.
        var problems = CheckSpaces( """{ "Types": ["Sample.Service, Sample", "Sample.Plain, Sample", "Sample.Free, Sample"] }""" );
        problems.Select( p => p.Message ).ShouldBe(
        [
            "'Sample.Service, Sample' is in no space of a client feature (a service): a client uses the services of its App, its types are the types of the spaces of its features: remove it.",
            "'Sample.Plain, Sample' is in no space of a client feature (a package): a client uses the services of its App, its types are the types of the spaces of its features: remove it.",
            "'Sample.Free, Sample' is in no space of a client feature (a type): a client uses the services of its App, its types are the types of the spaces of its features: remove it."
        ] );
        problems.ShouldAllBe( p => p.Severity == "Error" && p.Path == $"{admin}:Types" && p.Fix == EditorProblemData.RemoveEntryFix );

        // The ExcludedTypes: a package is fine; a service is its App's; a Poco travels by the frontier.
        CheckSpaces( """{ "ExcludedTypes": ["Sample.Plain, Sample"] }""" ).ShouldBeEmpty();
        problems = CheckSpaces( """{ "ExcludedTypes": ["Sample.Service, Sample", "Sample.IThing, Sample"] }""" );
        problems.Select( p => p.Message ).ShouldBe(
        [
            "'Sample.Service, Sample' is not a type of the client 'Admin' (a service): a client uses the services of its App: remove it.",
            "'Sample.IThing, Sample' is a Poco type: it travels by the frontier of the client 'Admin', exclude it from its frontier."
        ] );
        problems.ShouldAllBe( p => p.Severity == "Error" && p.Path == $"{admin}:ExcludedTypes" && p.Fix == EditorProblemData.RemoveEntryFix );
    }

    [Test]
    public void the_types_that_a_client_can_name_are_the_types_in_a_space_of_the_set()
    {
        static EditorAppSet Set( params string[] excludedTypes )
            => new( "AppContexts:B:App", "$B", "B.App.csproj", [], ["Sample"], [], ["Sample"],
                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                    [], [], excludedTypes );
        // A type in no space is not offered; the least feature first (TypeScript covers the TypeScript package, NgApp too);
        // the assembly is offered (its types in the spaces of the client's features), with the features of its types.
        ConfiguratorEditorService.GetClientTypes( Set(), _spaces ).Select( t => $"{t.TypeName}: {string.Join( ", ", t.Features )}" ).ShouldBe(
        [
            "*, Sample: TypeScript, NgApp",
            "Sample.TsPackage, Sample: TypeScript, NgApp",
            "Sample.NgPackage, Sample: NgApp"
        ] );
        // An excluded type leaves.
        ConfiguratorEditorService.GetClientTypes( Set( "Sample.TsPackage,Sample" ), _spaces ).Select( t => $"{t.TypeName}: {string.Join( ", ", t.Features )}" )
            .ShouldBe( ["*, Sample: NgApp", "Sample.NgPackage, Sample: NgApp"] );
    }

    // The party features of the parties: Audit requires Mail; Probe requires Http, a feature of the local parties only;
    // Center is asymmetric (its Local side requires Mail, its Remote side is "CenterRemote"); Sender has the option Notify
    // that requires Mail.
    static readonly CatalogModel _parties = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "Sample",
                Types =
                [
                    TestAppIdentity.Type,
                    Configurable( "Sample.Mail", "PartyFeature", "Mail" ),
                    Requiring( Configurable( "Sample.Audit", "PartyFeature", "Audit" ), "Sample.Mail" ),
                    new TypeAnalysis { FullName = "Sample.Http", CSharpName = "Sample.Http", Configurable = new ConfigurableType( "PartyFeature", "Http", false, "Local" ) },
                    Requiring( Configurable( "Sample.Probe", "PartyFeature", "Probe" ), "Sample.Http" ),
                    new TypeAnalysis
                    {
                        FullName = "Sample.Center",
                        CSharpName = "Sample.Center",
                        Configurable = new ConfigurableType( "PartyFeature", "Center", false, "Local" ),
                        Relations = [new TypeRelation( "Requires", "Sample.Mail", IsOptional: false )]
                    },
                    new TypeAnalysis { FullName = "Sample.CenterRemote", CSharpName = "Sample.CenterRemote", Configurable = new ConfigurableType( "PartyFeature", "CenterRemote", false, "Remote" ) },
                    Configurable( "Sample.Sender", "PartyFeature", "Sender" ),
                    Requiring( Configurable( "Sample.Notify", "PartyFeatureOption", "Notify", owners: ["Sample.Sender"] ), "Sample.Mail" )
                ]
            }
        }
    ] );

    const string _identity = "AppContexts:B:App:AppIdentity";

    static EditorProblemData[] CheckParties( string appIdentity )
    {
        var text = $$"""{ "AppContexts": { "B": { "App": { "AppIdentity": {{appIdentity}} } } } }""";
        return ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _parties ).Problems.Where( p => p.Severity != "Info" ).ToArray();
    }

    [Test]
    public void a_remote_is_a_scope_of_its_own()
    {
        // The Mail of the local party is not the remote's.
        var p = CheckParties( """{ "Local": { "Mail": true }, "Remotes": { "Other": { "Audit": true } } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{_identity}:Remotes:Other:Audit" );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldBe( "The party feature 'Audit' requires the party feature 'Mail' that the remote 'Other' doesn't have." );
        p.Fix.ShouldBe( EditorProblemData.DeclareFix );
        p.FixArgument.ShouldBe( $"{_identity}:Remotes:Other:Mail" );
        CheckParties( """{ "Remotes": { "Other": { "Audit": true, "Mail": true } } }""" ).ShouldBeEmpty();
        // The "Defaults" of the remotes.
        CheckParties( """{ "Remotes": { "Defaults": { "Mail": true }, "Other": { "Audit": true } } }""" ).ShouldBeEmpty();
        CheckParties( """{ "Defaults": { "Mail": true }, "Remotes": { "Other": { "Audit": true } } }""" ).ShouldBeEmpty();

        // A feature of the local parties only is never on a remote, a "Defaults" doesn't give it: no fix.
        p = CheckParties( """{ "Defaults": { "Http": true }, "Remotes": { "Other": { "Probe": true } } }""" ).ShouldHaveSingleItem();
        p.Message.ShouldBe( "The party feature 'Probe' requires the party feature 'Http' that the remote 'Other' doesn't have." );
        p.Fix.ShouldBeNull();
        CheckParties( """{ "Local": { "Probe": true, "Http": true } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_two_sides_of_an_asymmetric_feature_read_their_key_in_each_party()
    {
        // On a remote, "CenterRemote" is the key of the two sides: the requirement of the Local side applies.
        var p = CheckParties( """{ "Remotes": { "Other": { "CenterRemote": true } } }""" ).ShouldHaveSingleItem();
        p.Message.ShouldBe( "The party feature 'CenterRemote' requires the party feature 'Mail' that the remote 'Other' doesn't have." );
        p.FixArgument.ShouldBe( $"{_identity}:Remotes:Other:Mail" );
        CheckParties( """{ "Remotes": { "Other": { "CenterRemote": true, "Mail": true } } }""" ).ShouldBeEmpty();
        // On the local party, "Center"; "CenterRemote" is a key of the remotes only.
        CheckParties( """{ "Local": { "Center": true } }""" ).ShouldHaveSingleItem().Path.ShouldBe( $"{_identity}:Local:Center" );
        CheckParties( """{ "Defaults": { "CenterRemote": true } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_options_of_a_feature_of_a_remote_require_the_features_of_the_remote()
    {
        var p = CheckParties( """{ "Local": { "Mail": true }, "Remotes": { "Other": { "Sender": { "Notify": true } } } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{_identity}:Remotes:Other:Sender:Notify" );
        p.Message.ShouldBe( "The option 'Notify' requires the party feature 'Mail' that is disabled." );
        CheckParties( """{ "Remotes": { "Other": { "Mail": true, "Sender": { "Notify": true } } } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_parties_of_a_tenant_are_scopes_too()
    {
        var problems = CheckParties( """{ "Tenants": { "T1": { "Local": { "Audit": true }, "Remotes": { "R": { "Audit": true } } } } }""" );
        problems.Select( x => (x.Path, x.Message) ).ShouldBe(
        [
            ($"{_identity}:Tenants:T1:Local:Audit", "The party feature 'Audit' requires the party feature 'Mail' that the tenant 'T1' doesn't have."),
            ($"{_identity}:Tenants:T1:Remotes:R:Audit", "The party feature 'Audit' requires the party feature 'Mail' that the remote 'R' of the tenant 'T1' doesn't have.")
        ], ignoreOrder: true );
        CheckParties( """{ "Tenants": { "Defaults": { "Mail": true }, "T1": { "Local": { "Audit": true }, "Remotes": { "R": { "Audit": true } } } } }""" ).ShouldBeEmpty();
    }

    static EditorProblemData[] CheckRequirements( string local, string defaults = "{}" )
    {
        var text = $$"""
            {
              "Defaults": { "App": { "AppIdentity": { "Defaults": {{defaults}} } } },
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": {{local}} } } } }
            }
            """;
        return ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _requirements ).Problems.ToArray();
    }

    [Test]
    public void an_explicit_option_that_requires_a_disabled_type_is_an_error()
    {
        var problems = CheckRequirements( """{ "AuthCenter": { "PasswordLost": true } }""" );
        problems.Select( p => (p.Path, p.Severity, p.Message) ).ShouldBe(
        [
            ("AppContexts:B:App:AppIdentity:Local:AuthCenter:PasswordLost", "Error", "The option 'PasswordLost' requires the option 'Password' that is disabled.")
        ] );
        // Password is there: MailSender is missing.
        CheckRequirements( """{ "AuthCenter": { "Password": true, "PasswordLost": {} } }""" ).ShouldHaveSingleItem()
            .Message.ShouldBe( "The option 'PasswordLost' requires the party feature 'MailSender' that is disabled." );
        // MailSender declared in the central "Defaults:App:AppIdentity:Defaults": met.
        CheckRequirements( """{ "AuthCenter": { "Password": true, "PasswordLost": true } }""", defaults: """{ "MailSender": {} }""" ).ShouldBeEmpty();
        // ...unless the party disables it.
        CheckRequirements( """{ "MailSender": false, "AuthCenter": { "Password": true, "PasswordLost": true } }""", defaults: """{ "MailSender": {} }""" )
            .ShouldHaveSingleItem().Severity.ShouldBe( "Error" );
        // A disabled owner: its options are not checked (false on an opt-in feature turns it off: nothing to say).
        CheckRequirements( """{ "AuthCenter": false }""" ).ShouldBeEmpty();
    }

    [Test]
    public void an_option_enabled_by_default_is_disabled_with_its_requirements_and_the_disabling_cascades()
    {
        var problems = CheckRequirements( """{ "AuthCenter": true }""" );
        problems.Select( p => (p.Path, p.Severity, p.Message) ).ShouldBe(
        [
            ("AppContexts:B:App:AppIdentity:Local:AuthCenter", "Info", "The option 'AutoLost' (enabled by default) is disabled: it requires the option 'PasswordLost' that is disabled."),
            ("AppContexts:B:App:AppIdentity:Local:AuthCenter", "Info", "The option 'Audit' (enabled by default) is disabled: it requires the option 'AutoLost' that is disabled.")
        ], ignoreOrder: true );
        // The options declared in the "Defaults" of the party count.
        CheckRequirements( """{ "AuthCenter": true }""", defaults: """{ "MailSender": true, "AuthCenter": { "Password": true, "PasswordLost": true } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_items_of_a_level_say_the_options_disabled_with_their_requirement()
    {
        // The rule of the checker: the items of the options of AuthCenter (in the local party) say why an option enabled
        // by default is off, and name the requirement that is off.
        const string level = "AppContexts:B:App:AppIdentity:Local:AuthCenter";
        static (string, string, string, bool, string?)[] Items( string local, string defaults = "{}" )
        {
            var text = $$"""
                {
                  "Defaults": { "App": { "AppIdentity": { "Defaults": {{defaults}} } } },
                  "AppContexts": { "B": { "App": { "AppIdentity": { "Local": {{local}} } } } }
                }
                """;
            return EditorLevelItems.Compute( ConfiguratorEditorService.ReadNodes( text ), _requirements, null, level, "PartyFeatureOption", "Sample.AuthCenter" ).Select( Of ).ToArray();
        }
        // The record has a list (Requires): its relevant fields are compared.
        static (string, string, string, bool, string?) Of( EditorLevelItem i ) => (i.TypeName, i.State, i.Source, i.InheritedOn, i.DisabledBy);
        Items( """{ "AuthCenter": true }""" ).ShouldBe(
        [
            ("Sample.Audit", "Off", "Requirement", false, "AutoLost"),
            ("Sample.AutoLost", "Off", "Requirement", false, "PasswordLost"),
            ("Sample.Password", "Off", "Type", false, null),
            ("Sample.PasswordLost", "Off", "Type", false, null)
        ] );
        // PasswordLost unplugged here: AutoLost and Audit follow.
        var items = Items( """{ "AuthCenter": { "Password": true, "PasswordLost": false } }""" );
        items[1].ShouldBe( ("Sample.AutoLost", "Off", "Requirement", false, "PasswordLost") );
        items[3].ShouldBe( ("Sample.PasswordLost", "Off", "Here", false, null) );
        // Everything met: on by default.
        items = Items( """{ "AuthCenter": true }""", defaults: """{ "MailSender": true, "AuthCenter": { "Password": true, "PasswordLost": true } }""" );
        items[0].ShouldBe( ("Sample.Audit", "On", "Type", true, null) );
        items[1].ShouldBe( ("Sample.AutoLost", "On", "Type", true, null) );
        // An option declared on stays on (the checker reports its missing requirement): PasswordLost requires MailSender.
        items = Items( """{ "AuthCenter": { "Password": true, "PasswordLost": true } }""" );
        items[3].ShouldBe( ("Sample.PasswordLost", "On", "Here", false, null) );
        items[1].ShouldBe( ("Sample.AutoLost", "On", "Type", true, null) );
        // A requirement that is a party feature is named by its key in the party.
        var notify = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "Sample",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Sample",
                    Types = [Configurable( "Sample.Sender", "PartyFeature", "Sender" ),
                             Configurable( "Sample.MailSender", "PartyFeature", "MailSender" ),
                             TestAppIdentity.Type,
                             Requiring( Configurable( "Sample.Notify", "PartyFeatureOption", "Notify", optOut: true, owners: ["Sample.Sender"] ), "Sample.MailSender" )]
                }
            }
        ] ).ShouldNotBeNull();
        EditorLevelItems.Compute( ConfiguratorEditorService.ReadNodes( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "Sender": true } } } } } }""" ),
                                  notify, null, "AppContexts:B:App:AppIdentity:Local:Sender", "PartyFeatureOption", "Sample.Sender" )
                        .Select( Of ).ShouldHaveSingleItem().ShouldBe( ("Sample.Notify", "Off", "Requirement", false, "MailSender") );
        // A "Defaults" is not a party: its options say what it gives.
        EditorLevelItems.Compute( ConfiguratorEditorService.ReadNodes( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Defaults": { "AuthCenter": true } } } } } }""" ),
                                  _requirements, null, "AppContexts:B:App:AppIdentity:Defaults:AuthCenter", "PartyFeatureOption", "Sample.AuthCenter" )
                        .Select( Of ).First().ShouldBe( ("Sample.Audit", "On", "Type", true, null) );
    }

    // KeyManagement and Transport are opt-out (Transport requires KeyManagement), Audit is opt-in; Retry is an opt-out
    // option of Transport that requires Audit.
    static readonly CatalogModel _implicit = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "CK.Chain",
            Version = "1.0.0",
            Assembly = new AssemblyAnalysis
            {
                Name = "CK.Chain",
                Role = AssemblyRole.Model,
                Types = [Configurable( "Sample.KeyManagement", "PartyFeature", "KeyManagement", optOut: true ),
                         Requiring( Configurable( "Sample.Transport", "PartyFeature", "Transport", optOut: true ), "Sample.KeyManagement" ),
                         Configurable( "Sample.Audit", "PartyFeature", "Audit" ),
                         Requiring( Configurable( "Sample.Retry", "PartyFeatureOption", "Retry", optOut: true, owners: ["Sample.Transport"] ), "Sample.Audit" ),
                         TestAppIdentity.Type]
            }
        }
    ] ).ShouldNotBeNull();

    // The set of the App "B": the whole package, but the excluded types.
    static EditorAppSet ImplicitSet( params string[] excluded )
    {
        var set = new EditorAppSet( "AppContexts:B:App", "$B", "B.App.csproj", ["B.App"], ["CK.Chain"], [], ["CK.Chain"],
                                    new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>(),
                                    [], [], excluded.Select( e => $"{e}, CK.Chain" ).ToArray() );
        set.Result = new AppSetResult
        {
            Models = ["CK.Chain"],
            Kept = ["CK.Chain"],
            ExcludedModelTypes = excluded.Select( e => new ExcludedModelType { Type = e, ExcludedBy = $"{e}, CK.Chain" } ).ToList()
        };
        set.ComputeTypes( _implicit );
        return set;
    }

    static EditorProblemData[] CheckImplicit( string identity, EditorAppSet set )
    {
        var nodes = ConfiguratorEditorService.ReadNodes( $$"""{ "AppContexts": { "B": { "App": { "AppIdentity": {{identity}} } } } }""" );
        return ConfigurationChecker.Check( nodes, _implicit, implicitFeatures: EditorAppSets.ImplicitFeatures( nodes, [set], _implicit ) ).Problems.ToArray();
    }

    [Test]
    public void a_feature_active_without_being_written_is_checked_as_a_declared_one()
    {
        const string identity = "AppContexts:B:App:AppIdentity";
        // In the local party: Transport, active without being written, requires KeyManagement that it turns off.
        var p = CheckImplicit( """{ "Local": { "KeyManagement": false } }""", ImplicitSet() ).Where( p => p.Severity == "Error" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{identity}:Local:Transport" );
        p.Message.ShouldBe( "The party feature 'Transport' (active without being written) requires the party feature 'KeyManagement' that the party doesn't have." );
        p.Fix.ShouldBe( EditorProblemData.DeclareFix );
        p.FixArgument.ShouldBe( $"{identity}:Local:KeyManagement" );
        // On a remote too (each party is a scope).
        p = CheckImplicit( """{ "Remotes": { "Front": { "KeyManagement": false } } }""", ImplicitSet() ).Where( p => p.Severity == "Error" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( $"{identity}:Remotes:Front:Transport" );
        p.Message.ShouldBe( "The party feature 'Transport' (active without being written) requires the party feature 'KeyManagement' that the remote 'Front' doesn't have." );
        p.FixArgument.ShouldBe( $"{identity}:Remotes:Front:KeyManagement" );
        // A feature that the App doesn't have is not active, even opt-out: its set excludes KeyManagement.
        CheckImplicit( """{ "Local": {} }""", ImplicitSet( "Sample.KeyManagement" ) ).Where( p => p.Severity == "Error" ).ShouldHaveSingleItem()
            .Path.ShouldBe( $"{identity}:Local:Transport" );
        // Its options: Retry (enabled by default) is disabled with Audit, in the local party and in the remote.
        CheckImplicit( """{ "Local": {}, "Remotes": { "Front": {} } }""", ImplicitSet() ).Select( p => (p.Path, p.Severity, p.Message) ).ShouldBe(
        [
            ($"{identity}:Local:Transport", "Info", "The option 'Retry' (enabled by default) is disabled: it requires the party feature 'Audit' that is disabled."),
            ($"{identity}:Remotes:Front:Transport", "Info", "The option 'Retry' (enabled by default) is disabled: it requires the party feature 'Audit' that is disabled.")
        ], ignoreOrder: true );
        // Audit declared in the "Defaults": met.
        CheckImplicit( """{ "Defaults": { "Audit": true }, "Local": {}, "Remotes": { "Front": {} } }""", ImplicitSet() ).ShouldBeEmpty();
    }

    [Test]
    public void the_view_has_the_features_active_without_being_written_and_their_options_say_their_state()
    {
        const string identity = "AppContexts:B:App:AppIdentity";
        var set = ImplicitSet();
        var nodes = ConfiguratorEditorService.ReadNodes( """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Remotes": { "Front": { "KeyManagement": false } } } } } } }""" );
        var view = EditorAppSets.AddImplicitParties( nodes, [set], _implicit );
        // A remote has its features active without being written (Transport), as the local party.
        view.Where( n => n.Kind == EditorAppSets.ImplicitKind && n.Role == "PartyFeature" ).Select( n => n.Path ).ShouldBe(
            [$"{identity}:Local:KeyManagement", $"{identity}:Local:Transport", $"{identity}:Remotes:Front:Transport"], ignoreOrder: true );
        // The options of Transport, active without being written: Retry is disabled with Audit.
        foreach( var party in new[] { $"{identity}:Local", $"{identity}:Remotes:Front" } )
        {
            var retry = EditorLevelItems.Compute( view, _implicit, set, $"{party}:Transport", "PartyFeatureOption", "Sample.Transport" ).ShouldHaveSingleItem();
            (retry.TypeName, retry.State, retry.Source, retry.DisabledBy).ShouldBe( ("Sample.Retry", "Off", "Requirement", "Audit") );
        }
    }

    [Test]
    public void false_turns_a_type_off_with_nothing_to_say()
    {
        // An opt-out option turned off (AutoLost and Audit are opt-out).
        CheckRequirements( """{ "AuthCenter": { "AutoLost": false, "Audit": false } }""" ).ShouldBeEmpty();
        // An opt-in feature or option: it is what the switch of the form writes ("Destroy this..." removes it).
        CheckRequirements( """{ "MailSender": false, "AuthCenter": { "AutoLost": false, "Audit": false, "Password": false } }""" ).ShouldBeEmpty();
        // It turns off a declaration of the "Defaults" above.
        CheckRequirements( """{ "MailSender": false }""", defaults: """{ "MailSender": true }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_required_keys_of_a_real_object_or_a_singleton_without_a_section_are_checked()
    {
        // Its defaults are its configuration: true, or not written at all (an implicit property, the set holds its type).
        static TypeAnalysis Required( string fullName, string kind, string name, bool realObject )
            => new()
            {
                FullName = fullName,
                CSharpName = fullName,
                RealObject = realObject ? name : null,
                Singleton = realObject ? null : name,
                Configurable = new ConfigurableType( kind, name, false ),
                ConfigurationModel = fullName,
                ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Key": { "type": "string" } }, "required": [ "Key" ], "additionalProperties": false }""" )!
            };
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "Req",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Req",
                    Types = [Required( "Req.Db", "ConfigurableRealObject", "Db", realObject: true ),
                             Required( "Req.Settings", "ConfigurableSingleton", "Settings", realObject: false )]
                }
            }
        ] ).ShouldNotBeNull();
        // The implicit properties in document order (as EditorAppSets.AddImplicit inserts them): at the end of their parent.
        EditorProblemData[] Run( string text, params EditorNodeData[] implicitNodes )
        {
            var nodes = ConfiguratorEditorService.ReadNodes( text ).ToList();
            foreach( var i in implicitNodes )
            {
                var parent = i.Path[..i.Path.LastIndexOf( ':' )];
                int at = nodes.FindIndex( n => n.Path == parent ) + 1;
                while( at < nodes.Count && nodes[at].Path.StartsWith( parent + ":" ) ) ++at;
                nodes.Insert( at, i );
            }
            return ConfigurationChecker.Check( nodes, catalog ).Problems.ToArray();
        }
        var db = new EditorNodeData( "AppContexts:B:Db", "Db", 2, EditorAppSets.ImplicitKind, null, null );
        var settings = new EditorNodeData( "AppContexts:B:App:Settings", "Settings", 3, EditorAppSets.ImplicitKind, null, null );
        foreach( var problems in new[] { Run( """{ "AppContexts": { "B": { "Db": true, "App": { "Settings": true } } } }""" ),
                                         Run( """{ "AppContexts": { "B": { "App": {} } } }""", db, settings ) } )
        {
            problems.Select( p => $"{p.Severity} {p.Path}: {p.Message}" ).ShouldBe(
            [
                "Error AppContexts:B:Db: 'Key' is required in 'Db'.",
                "Error AppContexts:B:App:Settings: 'Key' is required in 'Settings'."
            ], ignoreOrder: true );
        }
        // Written, or given by the "Defaults" of the Apps.
        Run( """{ "AppContexts": { "B": { "Db": { "Key": "x" }, "App": { "Settings": { "Key": "y" } } } } }""" ).ShouldBeEmpty();
        Run( """{ "Defaults": { "App": { "Settings": { "Key": "y" } } }, "AppContexts": { "B": { "Db": { "Key": "x" }, "App": {} } } }""", settings ).ShouldBeEmpty();
    }

    [Test]
    public void a_missing_required_secret_is_an_error_whose_fix_writes_its_handle()
    {
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
        [
            new PackageAnalysis
            {
                PackageId = "Req",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "Req",
                    Types = [new TypeAnalysis
                    {
                        FullName = "Req.Store",
                        CSharpName = "Req.Store",
                        RealObject = "Store",
                        Configurable = new ConfigurableType( "ConfigurableRealObject", "Store", false ),
                        ConfigurationModel = "Req.Store",
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """
                            {
                              "type": "object",
                              "properties": { "Conn": { "type": ["string", "object"], "x-ck-secret": true }, "Name": { "type": "string" } },
                              "required": [ "Conn", "Name" ],
                              "additionalProperties": false
                            }
                            """ )!
                    }]
                }
            }
        ] ).ShouldNotBeNull();
        EditorProblemData[] Run( string store ) => ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( $$"""{ "AppContexts": { "B": { "Store": {{store}}, "App": {} } } }""" ).ToList(), catalog ).Problems.ToArray();
        foreach( var store in new[] { "true", """{ "Name": "n" }""" } )
        {
            var secret = Run( store ).Single( p => p.Message.StartsWith( "'Conn'" ) );
            secret.Path.ShouldBe( "AppContexts:B:Store" );
            secret.Severity.ShouldBe( "Error" );
            secret.Message.ShouldBe( """'Conn' is required in 'Store': a secret, its handle names it ({ "$SECRET": "(auto)" }).""" );
            secret.Fix.ShouldBe( EditorProblemData.ConfigureSecretFix );
            secret.FixArgument.ShouldBe( "AppContexts:B:Store:Conn" );
        }
        // Another required key has no fix.
        var name = Run( "true" ).Single( p => p.Message.StartsWith( "'Name'" ) );
        name.Fix.ShouldBeNull();
        // The handle written by the fix.
        Run( """{ "Name": "n", "Conn": { "$SECRET": "(auto)" } }""" ).ShouldBeEmpty();
    }

    static EditorProblemData[] CheckSqlServer( string section )
        => Check( $$"""{ "AppContexts": { "B": { "App": {}, "SqlServer": {{section}} } } }""" ).Problems;

    const string _sqlServer = "AppContexts:B:SqlServer";

    [Test]
    public void the_keys_of_the_type_that_declares_a_real_object_are_checked_strictly()
    {
        CheckSqlServer( """{ "Db": "x" }""" ).ShouldBeEmpty();
        CheckSqlServer( """{ "Db": 3 }""" ).ShouldHaveSingleItem().Severity.ShouldBe( "Error" );
        var unknown = CheckSqlServer( """{ "Db": "x", "Nope": 1 }""" ).ShouldHaveSingleItem();
        unknown.Path.ShouldBe( _sqlServer + ":Nope" );
        unknown.Severity.ShouldBe( "Error" );
        unknown.Message.ShouldBe( "Unknown key 'Nope' in 'SqlServer': its keys are 'Db'." );
    }

    [Test]
    public void a_key_of_a_specialization_of_a_real_object_is_a_warning_that_names_it_and_its_package()
    {
        var pool = CheckSqlServer( """{ "Db": "x", "Pool": 3 }""" ).ShouldHaveSingleItem();
        pool.Path.ShouldBe( _sqlServer + ":Pool" );
        pool.Severity.ShouldBe( "Warning" );
        pool.Message.ShouldBe( "'Pool' is a key of 'PooledSqlServerConfiguration' (package 'Sample.Pooled'), a specialization of the real object 'SqlServer': valid only if the AppContext holds 'PooledSqlServerConfiguration'." );
        // Two independent specializations: each key with its own warning (only the type set of the AppContext can say).
        CheckSqlServer( """{ "Pool": 3, "Replicas": 2 }""" ).Select( p => (p.Path, p.Severity, p.Message) ).ShouldBe(
        [
            (_sqlServer + ":Pool", "Warning", "'Pool' is a key of 'PooledSqlServerConfiguration' (package 'Sample.Pooled'), a specialization of the real object 'SqlServer': valid only if the AppContext holds 'PooledSqlServerConfiguration'."),
            (_sqlServer + ":Replicas", "Warning", "'Replicas' is a key of 'ReplicatedSqlServerConfiguration' (package 'Sample.Replicated'), a specialization of the real object 'SqlServer': valid only if the AppContext holds 'ReplicatedSqlServerConfiguration'.")
        ], ignoreOrder: true );
        // The value of a key of a specialization is checked against the schema of the specialization.
        CheckSqlServer( """{ "Pool": "many" }""" ).Select( p => (p.Path, p.Severity) ).ShouldBe(
        [
            (_sqlServer + ":Pool", "Warning"),
            (_sqlServer + ":Pool", "Error")
        ], ignoreOrder: true );
    }

    [Test]
    public void the_value_of_a_key_of_several_specializations_is_checked_against_each_of_them()
    {
        // "Mode" is an integer for a specialization, a string for the other one: the configurator can't know which one
        // the AppContext holds, a value that one of them accepts is only the warning of a key of specializations.
        const string warning = "'Mode' is a key of 'PooledSqlServerConfiguration' (package 'Sample.Pooled'), 'ReplicatedSqlServerConfiguration' (package 'Sample.Replicated'), specializations of the real object 'SqlServer': valid only if the AppContext holds one of them.";
        CheckSqlServer( """{ "Mode": 3 }""" ).ShouldHaveSingleItem().Message.ShouldBe( warning );
        CheckSqlServer( """{ "Mode": "fast" }""" ).ShouldHaveSingleItem().Message.ShouldBe( warning );
        // A value that none accepts is an error.
        var problems = CheckSqlServer( """{ "Mode": true }""" );
        problems.Select( p => (p.Path, p.Severity) ).ShouldBe(
        [
            (_sqlServer + ":Mode", "Warning"),
            (_sqlServer + ":Mode", "Error")
        ], ignoreOrder: true );
        problems.Single( p => p.Severity == "Error" ).Message.ShouldContain( "No specialization that declares 'Mode' accepts this value" );
    }

    [Test]
    public void a_key_of_a_specialization_of_a_singleton_is_a_warning_that_names_it_and_its_package()
    {
        const string globalization = "AppContexts:B:App:Globalization";
        var region = Check( """{ "AppContexts": { "B": { "App": { "Globalization": { "ActiveCultures": "fr", "Region": "EU" } } } } }""" ).Problems.ShouldHaveSingleItem();
        region.Path.ShouldBe( globalization + ":Region" );
        region.Severity.ShouldBe( "Warning" );
        region.Message.ShouldBe( "'Region' is a key of 'RegionalGlobalizationConfiguration' (package 'Sample.Regional'), a specialization of the singleton 'Globalization': valid only if the App holds 'RegionalGlobalizationConfiguration'." );
        // Its value is checked against the schema of the specialization.
        Check( """{ "AppContexts": { "B": { "App": { "Globalization": { "Region": 3 } } } } }""" ).Problems.Select( p => (p.Path, p.Severity) ).ShouldBe(
        [
            (globalization + ":Region", "Warning"),
            (globalization + ":Region", "Error")
        ], ignoreOrder: true );
    }

    [Test]
    public void a_deployment_that_inherits_a_value_per_deployment_of_a_singleton_or_a_real_object_is_reported()
    {
        // The central configuration and the overlay of the deployment: it writes the Address of the "Demo" singleton,
        // not the Url of the "Vault" real object nor the Address of the remote "R" (the model of the "AppIdentity"
        // singleton).
        const string central = """
            {
              "AppContexts": {
                "B": {
                  "Vault": { "Url": "http://central" },
                  "App": {
                    "Demo": { "Address": "central" },
                    "AppIdentity": { "Remotes": { "R": { "Address": "tcp:central" } } }
                  }
                }
              }
            }
            """;
        const string overlay = """{ "AppContexts": { "B": { "App": { "Demo": { "Address": "production" } } } } }""";
        const string merged = """
            {
              "AppContexts": {
                "B": {
                  "Vault": { "Url": "http://central" },
                  "App": {
                    "Demo": { "Address": "production" },
                    "AppIdentity": { "Remotes": { "R": { "Address": "tcp:central" } } }
                  }
                }
              }
            }
            """;
        var nodes = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( merged ), _catalog, isDeployment: true ).Nodes;
        var problems = new System.Collections.Generic.List<EditorProblemData>();
        DeploymentChecker.Check( central, [], new DeploymentChecker.Layer( "#Production", overlay ), EditorTree.Parse( overlay ), nodes, _catalog, problems );
        var inherited = problems.Where( p => p.Message.Contains( "inherits" ) ).Select( p => p.Path ).ToList();
        inherited.ShouldBe( ["AppContexts:B:Vault:Url", "AppContexts:B:App:AppIdentity:Remotes:R:Address"], ignoreOrder: true );
    }

    [Test]
    public void in_the_view_of_a_deployment_only_a_development_default_that_it_writes_is_a_warning()
    {
        // The view of a deployment: the central configuration and the overlays of its bases (their origin), then its own.
        var nodes = ConfiguratorEditorService.ReadNodes( """
            {
              "AppContexts": { "B": {
                "SqlServer": { "DefaultDatabaseConnectionString": { "$SECRET": "B:Database", "$DEV_DEFAULT": "Integrated Security=True" } },
                "App": { "Demo": { "Password": { "$SECRET": "Demo:Password", "$DEV_DEFAULT": "pass" } } }
              } }
            }
            """ ).Select( n => n with { Origin = n.Path.Contains( "Demo" ) ? EditorTree.DeploymentOrigin : EditorTree.CentralOrigin } ).ToList();
        ConfigurationChecker.Check( nodes, _catalog, isDeployment: true ).Problems
            .Where( p => p.Message.Contains( "never uses a development default" ) ).Select( p => p.Path )
            .ShouldBe( ["AppContexts:B:App:Demo:Password:$DEV_DEFAULT"] );
    }

    [Test]
    public void the_root_key_BASE_is_accepted_in_the_view_of_a_deployment()
    {
        var nodes = ConfiguratorEditorService.ReadNodes( """{ "$BASE": "#Production" }""" );
        ConfigurationChecker.Check( nodes, _catalog ).Problems.ShouldHaveSingleItem().Message.ShouldContain( "Unknown root key '$BASE'" );
        ConfigurationChecker.Check( nodes, _catalog, isDeployment: true ).Problems.ShouldBeEmpty();
    }
}
