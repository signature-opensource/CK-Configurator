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
    static TypeAnalysis Configurable( string fullName, string kind, string name, string activation = "Optional", string[]? owners = null, string[]? secrets = null )
        => new()
        {
            FullName = fullName,
            CSharpName = fullName,
            Configurable = new ConfigurableType( kind, name, activation ),
            OptionOwners = owners ?? [],
            Secrets = secrets ?? []
        };

    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assemblies =
            [
                new AssemblyAnalysis
                {
                    Name = "Sample",
                    CentralKeys = [new CentralKey( "Domain", [] )],
                    // The sections of the host (CK.AppHost declares them).
                    HostSections = [new HostSection( "Logging", "https://json.schemastore.org/appsettings.json#/definitions/logging", null, null ),
                                    new HostSection( "CK-Monitoring", null, null, null )],
                    Types =
                    [
                        Configurable( "Sample.SqlServerAspect", "AppContextAspect", "SqlServer" ),
                        // A configurable real object (its own model) and a specialization (the keys of its base and its own).
                        new TypeAnalysis
                        {
                            FullName = "Sample.SqlServerConfiguration",
                            CSharpName = "SqlServerConfiguration",
                            RealObject = "SqlServer",
                            Configurable = new ConfigurableType( "ConfigurableRealObject", "SqlServer", "Required" ),
                            ConfigurationModel = "Sample.SqlServerConfiguration",
                            ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Db": { "type": "string" } }, "additionalProperties": false }""" )!
                        },
                        new TypeAnalysis
                        {
                            FullName = "Sample.PooledSqlServerConfiguration",
                            CSharpName = "PooledSqlServerConfiguration",
                            RealObject = "SqlServer",
                            ConfigurationModel = "Sample.PooledSqlServerConfiguration",
                            ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Db": { "type": "string" }, "Pool": { "type": "integer" } }, "additionalProperties": false }""" )!
                        },
                        // A singleton that is its own model.
                        new TypeAnalysis
                        {
                            FullName = "Sample.GlobalizationConfiguration",
                            CSharpName = "GlobalizationConfiguration",
                            Section = "Globalization",
                            ConfigurationModel = "Sample.GlobalizationConfiguration",
                            ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "ActiveCultures": { "type": "string" } }, "additionalProperties": false }""" )!
                        },
                        Configurable( "Sample.HttpEndpoint", "PartyFeature", "HttpEndpoint" ),
                        Configurable( "Sample.InProcess", "PartyFeatureOption", "InProcess", owners: ["Sample.HttpEndpoint"] ),
                        Configurable( "Sample.AuthCenter", "PartyFeature", "AuthCenter" ),
                        Configurable( "Sample.Oidc", "PartyFeatureOption", "Oidc", owners: ["Sample.AuthCenter"], secrets: ["Party:*:ClientSecret"] ),
                        Configurable( "Sample.Core", "PartyFeature", "Core", activation: "Required" ),
                        Configurable( "Sample.PartyClient", "PartyFeature", "PartyClient" ),
                        Configurable( "Sample.NgApp", "PartyClientFeature", "NgApp" )
                    ]
                }
            ]
        }
    ] );

    static (EditorNodeData[] Nodes, EditorProblemData[] Problems) Check( string text )
    {
        var (nodes, problems) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog );
        return (nodes.ToArray(), problems.ToArray());
    }

    const string _app = "AppContexts:App:App";

    [Test]
    public void a_valid_document_is_typed_by_the_catalog()
    {
        var (nodes, problems) = Check( """
            {
              "$configurator": { "World": "w", "Version": "v" },
              "Domain": "CK",
              "$PER_DEPLOYMENT": [ "Links:[*]:Link:KeyManagement:AutoTrustKey" ],
              "Defaults": { "App": { "Logging": {}, "$LOCK": { "Logging": "Init" } } },
              "AppContexts": {
                "App": {
                  "$PER_DEPLOYMENT": [ "App:Local:PublicUrl" ],
                  "Aspects": { "SqlServer": { "Db": "x", "$LOCK": { "Db": "Compile" }, "$PER_DEPLOYMENT": [ "Db" ] } },
                  "RealObjects": { "SqlServer": { "Db": "x", "Pool": 3, "$LOCK": { "Db": "Compile" }, "$PER_DEPLOYMENT": [ "Db" ] } },
                  "App": {
                    "Singletons": { "Globalization": { "ActiveCultures": "fr, en" } },
                    "Local": {
                      "PublicUrl": "https://example.com",
                      "HttpEndpoint": { "InProcess": true },
                      "AuthCenter": { "Oidc": { "Google": { "ClientSecret": { "$SECRET": "Google:ClientSecret" } } } },
                      "Core": true,
                      "PartyClient": { "App": { "NgApp": true, "Types": [] } }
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
        Role( "AppContexts:App:Aspects:SqlServer" ).ShouldBe( "AppContextAspect" );
        Role( "AppContexts:App:RealObjects" ).ShouldBeNull();
        Role( "AppContexts:App:RealObjects:SqlServer" ).ShouldBe( "RealObject" );
        nodes.Single( n => n.Path == "AppContexts:App:RealObjects:SqlServer" ).TypeName.ShouldBe( "SqlServer" );
        Role( _app ).ShouldBe( "App" );
        Role( _app + ":Singletons" ).ShouldBeNull();
        Role( _app + ":Singletons:Globalization" ).ShouldBe( "Singleton" );
        nodes.Single( n => n.Path == _app + ":Singletons:Globalization" ).TypeName.ShouldBe( "Globalization" );
        Role( _app + ":Local" ).ShouldBe( "Party" );
        Role( _app + ":Local:HttpEndpoint" ).ShouldBe( "PartyFeature" );
        Role( _app + ":Local:HttpEndpoint:InProcess" ).ShouldBe( "PartyFeatureOption" );
        Role( _app + ":Local:PartyClient:App" ).ShouldBe( "Client" );
        Role( _app + ":Local:PartyClient:App:NgApp" ).ShouldBe( "ClientFeature" );
        Role( _app + ":Local:PublicUrl" ).ShouldBeNull();
        Role( _app + ":CK-Monitoring" ).ShouldBe( "HostSection" );
        Role( "Defaults:App:Logging" ).ShouldBe( "HostSection" );
        nodes.Single( n => n.Path == _app + ":Local:AuthCenter:Oidc" ).TypeName.ShouldBe( "Oidc" );
    }

    [TestCase( """{ "Unknown": 1 }""", "Unknown", "Warning", "Unknown root key 'Unknown'" )]
    [TestCase( """{ "$configurator": { "World": "w" } }""", "$configurator", "Error", "\"$configurator\" must be" )]
    [TestCase( """{ "AppContexts": { "B": { "Apps2": [] } } }""", "AppContexts:B:Apps2", "Error", "Unknown key 'Apps2' in the AppContext 'B'" )]
    [TestCase( """{ "AppContexts": { "B": { "Aspects": { "Oracle": {} } } } }""", "AppContexts:B:Aspects:Oracle", "Warning", "'Oracle' is not an AppContext aspect of the catalog." )]
    [TestCase( """{ "AppContexts": { "B": { "RealObjects": { "Oracle": {} } } } }""", "AppContexts:B:RealObjects:Oracle", "Warning", "'Oracle' is not a configurable real object of the catalog." )]
    [TestCase( """{ "AppContexts": { "B": { "RealObjects": { "SqlServer": false } } } }""", "AppContexts:B:RealObjects:SqlServer", "Error", "The real object 'SqlServer' must be true or a section" )]
    [TestCase( """{ "AppContexts": { "B": { "RealObjects": { "SqlServer": { "Nope": 1 } } } } }""", "AppContexts:B:RealObjects:SqlServer:Nope", "Error", "Unknown key 'Nope'" )]
    [TestCase( """{ "AppContexts": { "B": { "RealObjects": true } } }""", "AppContexts:B:RealObjects", "Error", "\"RealObjects\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "RealObjects": {} } } } }""", "AppContexts:B:App:RealObjects", "Error", "The configurable real objects are configured by the AppContext" )]
    [TestCase( """{ "AppContexts": { "B": { "RealObjects": { "SqlServer": { "$LOCK": { "Db": "Later" } } } } } }""", "AppContexts:B:RealObjects:SqlServer:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Singletons": { "SqlServer": {} } } } } }""", "AppContexts:B:App:Singletons:SqlServer", "Warning", "'SqlServer' is not a singleton of the catalog." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Globalization": {} } } } }""", "AppContexts:B:App:Globalization", "Warning", "'Globalization' is a singleton: its section belongs under \"Singletons\" (\"Singletons:Globalization\")" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Singletons": { "Globalization": false } } } } }""", "AppContexts:B:App:Singletons:Globalization", "Error", "The singleton 'Globalization' must be true or a section" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Singletons": { "Globalization": { "Cultures": "fr" } } } } } }""", "AppContexts:B:App:Singletons:Globalization:Cultures", "Error", "Unknown key 'Cultures'" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Singletons": true } } } }""", "AppContexts:B:App:Singletons", "Error", "\"Singletons\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Aspects": {} } } } }""", "AppContexts:B:App:Aspects", "Warning", "Unknown key 'Aspects' of the App" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "Nope": true } } } } }""", "AppContexts:B:App:Local:Nope", "Warning", "'Nope' is not a party feature of the catalog" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "Core": false } } } } }""", "AppContexts:B:App:Local:Core", "Error", "'Core' is required: it can't be disabled." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "HttpEndpoint": "yes" } } } } }""", "AppContexts:B:App:Local:HttpEndpoint", "Error", "'HttpEndpoint' must be true, false or a section." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "HttpEndpoint": { "Oidc": true } } } } } }""", "AppContexts:B:App:Local:HttpEndpoint:Oidc", "Warning", "'Oidc' is an option of 'AuthCenter', not of 'HttpEndpoint'." )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "AuthCenter": { "Oidc": { "G": { "ClientSecret": "s3cr3t" } } } } } } } }""", "AppContexts:B:App:Local:AuthCenter:Oidc:G:ClientSecret", "Warning", "'ClientSecret' is a secret" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Local": { "PartyClient": { "App": { "Unknown": true } } } } } } }""", "AppContexts:B:App:Local:PartyClient:App:Unknown", "Warning", "'Unknown' is not a client feature of the catalog." )]
    [TestCase( """{ "AppContexts": { "B": { "Aspects": { "SqlServer": { "$LOCK": { "Db": "Later" } } } } } }""", "AppContexts:B:Aspects:SqlServer:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "$LOCK": { "Local:HttpEndpoint:Urls": "Later" } } } } }""", "AppContexts:B:App:$LOCK", "Error", "\"$LOCK\" must be an object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "$PER_DEPLOYMENT": [ 1 ] } } } }""", "AppContexts:B:App:$PER_DEPLOYMENT", "Error", "\"$PER_DEPLOYMENT\" must be an array of paths" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Logging": { "$SECRET": "k", "Other": 1 } } } } }""", "AppContexts:B:App:Logging:$SECRET", "Error", "must be the only key of its object" )]
    [TestCase( """{ "AppContexts": { "B": { "App": { "Nope": {} } } } }""", "AppContexts:B:App:Nope", "Warning", "Unknown key 'Nope' of the App" )]
    [TestCase( """{ "Defaults": { "Party": {} } }""", "Defaults:Party", "Warning", "Unknown key 'Party' in \"Defaults\"" )]
    [TestCase( """{ "$LOCK": { "Domain": "Compile" } }""", "$LOCK", "Error", "it is outside them" )]
    [TestCase( """{ "AppContexts": { "B": { "Aspects": { "$LOCK": { "X": "Compile" } } } } }""", "AppContexts:B:Aspects:$LOCK", "Error", "it is outside them" )]
    public void problems( string text, string path, string severity, string message )
    {
        var (_, problems) = Check( text );
        var p = problems.ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( severity );
        p.Message.ShouldContain( message );
    }

    static readonly CatalogModel _requirements = CatalogModel.Create( TestHelper.Monitor, null!,
    [
        new PackageAnalysis
        {
            PackageId = "Sample",
            Version = "1.0.0",
            Assemblies =
            [
                new AssemblyAnalysis
                {
                    Name = "Sample",
                    Types =
                    [
                        Configurable( "Sample.AuthCenter", "PartyFeature", "AuthCenter" ),
                        Configurable( "Sample.MailSender", "PartyFeature", "MailSender" ),
                        Configurable( "Sample.Password", "PartyFeatureOption", "Password", owners: ["Sample.AuthCenter"] ),
                        Requiring( Configurable( "Sample.PasswordLost", "PartyFeatureOption", "PasswordLost", owners: ["Sample.AuthCenter"] ),
                                   "Sample.Password", "Sample.MailSender" ),
                        Requiring( Configurable( "Sample.AutoLost", "PartyFeatureOption", "AutoLost", activation: "ByDefault", owners: ["Sample.AuthCenter"] ),
                                   "Sample.PasswordLost" ),
                        Requiring( Configurable( "Sample.Audit", "PartyFeatureOption", "Audit", activation: "ByDefault", owners: ["Sample.AuthCenter"] ),
                                   "Sample.AutoLost" ),
                        Configurable( "Sample.SqlServer", "AppContextAspect", "SqlServer" ),
                        Requiring( Configurable( "Sample.Pool", "AppContextAspectOption", "Pool", owners: ["Sample.SqlServer"] ),
                                   "Sample.Replication" ),
                        Configurable( "Sample.Replication", "AppContextAspect", "Replication", activation: "ByDefault" )
                    ]
                }
            ]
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

    static EditorProblemData[] CheckRequirements( string local, string defaults = "{}", string aspects = "{}" )
    {
        var text = $$"""
            {
              "Defaults": { "App": { "Defaults": {{defaults}} } },
              "AppContexts": { "B": { "Aspects": {{aspects}}, "App": { "Local": {{local}} } } }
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
            ("AppContexts:B:App:Local:AuthCenter:PasswordLost", "Error", "The option 'PasswordLost' requires the option 'Password' that is disabled.")
        ] );
        // Password is there: MailSender is missing.
        CheckRequirements( """{ "AuthCenter": { "Password": true, "PasswordLost": {} } }""" ).ShouldHaveSingleItem()
            .Message.ShouldBe( "The option 'PasswordLost' requires the party feature 'MailSender' that is disabled." );
        // MailSender declared in the central "Defaults:App:Defaults": met.
        CheckRequirements( """{ "AuthCenter": { "Password": true, "PasswordLost": true } }""", defaults: """{ "MailSender": {} }""" ).ShouldBeEmpty();
        // ...unless the party disables it.
        CheckRequirements( """{ "MailSender": false, "AuthCenter": { "Password": true, "PasswordLost": true } }""", defaults: """{ "MailSender": {} }""" )
            .ShouldHaveSingleItem().Severity.ShouldBe( "Error" );
        // A disabled owner: nothing is checked.
        CheckRequirements( """{ "AuthCenter": false }""" ).ShouldBeEmpty();
    }

    [Test]
    public void an_option_enabled_by_default_is_disabled_with_its_requirements_and_the_disabling_cascades()
    {
        var problems = CheckRequirements( """{ "AuthCenter": true }""" );
        problems.Select( p => (p.Path, p.Severity, p.Message) ).ShouldBe(
        [
            ("AppContexts:B:App:Local:AuthCenter", "Info", "The option 'AutoLost' (enabled by default) is disabled: it requires the option 'PasswordLost' that is disabled."),
            ("AppContexts:B:App:Local:AuthCenter", "Info", "The option 'Audit' (enabled by default) is disabled: it requires the option 'AutoLost' that is disabled.")
        ], ignoreOrder: true );
        // The options declared in the "Defaults" of the party count.
        CheckRequirements( """{ "AuthCenter": true }""", defaults: """{ "MailSender": true, "AuthCenter": { "Password": true, "PasswordLost": true } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_options_of_the_aspects_are_typed_and_checked()
    {
        var text = """{ "AppContexts": { "B": { "Aspects": { "SqlServer": { "Pool": true }, "Replication": false }, "App": {} } } }""";
        var (nodes, problems) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _requirements );
        nodes.Single( n => n.Path == "AppContexts:B:Aspects:SqlServer:Pool" ).Role.ShouldBe( "AppContextAspectOption" );
        problems.ShouldHaveSingleItem().Message.ShouldBe( "The option 'Pool' requires the AppContext aspect 'Replication' that is disabled." );
        // Replication is ByDefault: not declared, it is active.
        CheckRequirements( "{}", aspects: """{ "SqlServer": { "Pool": true } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_root_key_BASE_is_accepted_in_the_view_of_a_deployment()
    {
        var nodes = ConfiguratorEditorService.ReadNodes( """{ "$BASE": "#Production" }""" );
        ConfigurationChecker.Check( nodes, _catalog ).Problems.ShouldHaveSingleItem().Message.ShouldContain( "Unknown root key '$BASE'" );
        ConfigurationChecker.Check( nodes, _catalog, isDeployment: true ).Problems.ShouldBeEmpty();
    }
}
