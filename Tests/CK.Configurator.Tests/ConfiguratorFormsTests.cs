using CK.Configurator.Catalog;
using CK.Core;
using CK.Testing;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfiguratorFormsTests
{
    // As CK.ConfigurationReader's ConfigurationModelSchema writes it.
    const string _schema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "properties": {
            "Url": { "type": "string", "format": "uri", "description": "The url." },
            "Timeout": { "type": "string", "x-ck-format": "timespan", "default": "00:05:00" },
            "Mode": { "type": "string", "enum": [ "Off", "Lax", "Strict" ] },
            "Retries": { "type": "integer", "x-ck-level": "Run" },
            "Enabled": { "type": "boolean" },
            "Ports": { "type": "array", "items": { "type": "integer" } },
            "Cultures": { "anyOf": [ { "type": "array", "items": { "type": "string" } }, { "type": "string" } ] },
            "Limits": { "$ref": "#/$defs/Limits" },
            "Schemes": { "type": "object", "additionalProperties": { "$ref": "#/$defs/Scheme" } },
            "Lifetimes": { "type": "object", "additionalProperties": { "type": "string", "x-ck-format": "timespan" } },
            "Kestrel": { "$ref": "https://json.schemastore.org/appsettings.json#/definitions/kestrel" },
            "Password": { "type": "string", "x-ck-secret": true }
          },
          "required": [ "Url" ],
          "additionalProperties": false,
          "$defs": {
            "Limits": { "type": "object", "properties": { "Max": { "type": "integer" } }, "additionalProperties": false },
            "Scheme": { "type": "object", "properties": { "ClientId": { "type": "string" } }, "required": [ "ClientId" ], "additionalProperties": false }
          }
        }
        """;

    static readonly CatalogModel _catalog = CatalogModel.Create( TestHelper.Monitor, null!,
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
                    new TypeAnalysis
                    {
                        FullName = "Sample.Endpoint",
                        CSharpName = "Endpoint",
                        Configurable = new ConfigurableType( "PartyFeature", "Endpoint", false, "Party" ),
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( _schema )!
                    },
                    // A feature whose model has a Compile key, one without any model, and one with a key read on the
                    // party's own section only.
                    new TypeAnalysis
                    {
                        FullName = "Sample.Build",
                        CSharpName = "Build",
                        Configurable = new ConfigurableType( "PartyFeature", "Build", false, "Party" ),
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Port": { "type": "integer", "x-ck-level": "Compile" } }, "additionalProperties": false }""" )!
                    },
                    new TypeAnalysis
                    {
                        FullName = "Sample.Bare",
                        CSharpName = "Bare",
                        Configurable = new ConfigurableType( "PartyFeature", "Bare", false, "Party" )
                    },
                    new TypeAnalysis
                    {
                        FullName = "Sample.Keys",
                        CSharpName = "Keys",
                        Configurable = new ConfigurableType( "PartyFeature", "Keys", false, "Party" ),
                        ConfigurationSchema = (JsonObject)JsonNode.Parse( """{ "type": "object", "properties": { "Anchors": { "type": "string", "x-ck-noDefaults": true }, "Days": { "type": "integer" }, "Computed": { "type": "string", "readOnly": true, "x-ck-buildOutput": true } }, "additionalProperties": false }""" )!
                    },
                    new TypeAnalysis
                    {
                        FullName = "Sample.Opt",
                        CSharpName = "Opt",
                        Configurable = new ConfigurableType( "PartyFeatureOption", "Opt", false, "Party" ),
                        OptionOwners = ["Sample.Endpoint"]
                    },
                    // A configurable singleton.
                    new TypeAnalysis
                    {
                        FullName = "Sample.Runner",
                        CSharpName = "Runner",
                        Singleton = "Runner",
                        Configurable = new ConfigurableType( "ConfigurableSingleton", "Runner", false )
                    },
                    TestAppIdentity.Type
                ],
                // A section of the host.
                HostSections = [new HostSection( "Logging", null, null, null )]
            }
        }
    ] );

    const string _local = "AppContexts:B:App:AppIdentity:Local";

    static EditorProblemData[] Check( string local, string defaults = "{}" )
    {
        var text = $$"""
            {
              "Defaults": { "App": { "AppIdentity": { "Defaults": {{defaults}} } } },
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": {{local}} } } } }
            }
            """;
        return ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog ).Problems.ToArray();
    }

    // DefaultsMode.Nearest: a required key of a written section can't come from the "Defaults".
    [Test]
    public void a_required_key_of_a_section_taken_whole_is_not_looked_up_in_the_Defaults()
    {
        foreach( var (onModel, onProperty) in new[] { (false, false), (true, false), (false, true) } )
        {
            var schema = (JsonObject)JsonNode.Parse( """
                {
                  "type": ["object", "boolean"],
                  "properties": { "Set": { "$ref": "#/$defs/Set" } },
                  "additionalProperties": false,
                  "$defs": {
                    "Set": { "type": ["object", "boolean"], "properties": { "Types": { "type": "string" }, "In": { "$ref": "#/$defs/In" } }, "required": [ "Types" ], "additionalProperties": false },
                    "In": { "type": ["object", "boolean"], "properties": { "Key": { "type": "string" } }, "required": [ "Key" ], "additionalProperties": false }
                  }
                }
                """ )!;
            if( onModel ) schema["$defs"]!["Set"]!["x-ck-nearestDefaults"] = true;
            if( onProperty ) schema["properties"]!["Set"]!["x-ck-nearestDefaults"] = true;
            var catalog = CatalogModel.Create( TestHelper.Monitor, null!, [new PackageAnalysis
            {
                PackageId = "W",
                Version = "1.0.0",
                Assembly = new AssemblyAnalysis
                {
                    Name = "W",
                    Types = [new TypeAnalysis
                    {
                        FullName = "W.Settings",
                        CSharpName = "W.Settings",
                        Singleton = "Settings",
                        Configurable = new ConfigurableType( "ConfigurableSingleton", "Settings", false ),
                        ConfigurationModel = "W.Settings",
                        ConfigurationSchema = schema
                    }]
                }
            }] ).ShouldNotBeNull();
            string[] Run( string set ) => ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( $$"""
                {
                  "Defaults": { "App": { "Settings": { "Set": { "Types": "D", "In": { "Key": "D" } } } } },
                  "AppContexts": { "B": { "App": { "Settings": { {{set}} } } } }
                }
                """ ), catalog ).Problems.Select( p => p.Message ).ToArray();
            Run( "" ).ShouldBeEmpty();
            Run( "\"Set\": { \"Types\": \"L\" }" ).ShouldBeEmpty();
            string[] expected = onModel || onProperty ? ["'Key' is required in 'Settings'.", "'Types' is required in 'Settings'."] : [];
            Run( "\"Set\": { \"In\": {} }" ).ShouldBe( expected );
        }
    }

    [Test]
    public void a_valid_section_has_no_problem()
    {
        Check( """
            { "Endpoint": {
                "Url": "https://example.com", "Timeout": "1.00:00:00", "Mode": "lax", "Retries": 3, "Enabled": true, "Ports": [ 80, 443 ],
                "Cultures": "fr,en", "Limits": { "Max": 10 }, "Schemes": { "Google": { "ClientId": "x" } },
                "Kestrel": { "Anything": { "Goes": 1 } }, "Password": { "$SECRET": "Endpoint:Password" }, "Opt": true } }
            """ ).ShouldBeEmpty();
        // The required "Url" from the "Defaults" of the party: key by key.
        Check( """{ "Endpoint": { "Mode": "Off" } }""", defaults: """{ "Endpoint": { "Url": "https://default" } }""" ).ShouldBeEmpty();
        // A "Defaults" section is partial: its required keys are checked where it is used.
        Check( "{}", defaults: """{ "Endpoint": { "Mode": "Off" } }""" ).ShouldBeEmpty();
    }

    [TestCase( """{ "Endpoint": { "Url": "x", "Nope": 1 } }""", _local + ":Endpoint:Nope", "Unknown key 'Nope' in 'Endpoint'" )]
    [TestCase( """{ "Endpoint": { "Mode": "Off" } }""", _local + ":Endpoint", "'Url' is required in 'Endpoint'." )]
    [TestCase( """{ "Endpoint": true }""", _local + ":Endpoint", "'Url' is required in 'Endpoint'." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Timeout": "5 minutes" } }""", _local + ":Endpoint:Timeout", "is a time span" )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Mode": "Loose" } }""", _local + ":Endpoint:Mode", "is one of 'Off', 'Lax', 'Strict'." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Retries": 1.5 } }""", _local + ":Endpoint:Retries", "is an integer." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Enabled": "yes" } }""", _local + ":Endpoint:Enabled", "is true or false." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Ports": [ "80" ] } }""", _local + ":Endpoint:Ports", "is a list of integer." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Cultures": 12 } }""", _local + ":Endpoint:Cultures", "is a list of strings" )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Limits": { "Max": 1, "Min": 0 } } }""", _local + ":Endpoint:Limits:Min", "Unknown key 'Min'" )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Limits": 3 } }""", _local + ":Endpoint:Limits", "is a section, true or false." )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Schemes": { "G": true, "H": false } } }""", _local + ":Endpoint:Schemes:G", "'ClientId' is required" )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Schemes": { "G": {} } } }""", _local + ":Endpoint:Schemes:G", "'ClientId' is required" )]
    [TestCase( """{ "Endpoint": { "Url": "x", "Lifetimes": { "A": "00:10:00", "B": "soon" } } }""", _local + ":Endpoint:Lifetimes:B", "is a time span" )]
    public void the_schema_problems( string local, string path, string message )
    {
        var p = Check( local ).ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldContain( message );
    }

    [Test]
    public void a_value_that_the_build_writes_is_an_error_with_its_fix()
    {
        foreach( var isDefaults in new[] { false, true } )
        {
            const string written = """{ "Keys": { "Computed": "x" }, "Endpoint": { "Url": "x" } }""";
            const string valid = """{ "Endpoint": { "Url": "x" } }""";
            var p = Check( isDefaults ? valid : written, defaults: isDefaults ? written : "{}" ).Where( p => p.Severity == "Error" ).ShouldHaveSingleItem();
            p.Path.ShouldEndWith( ":Keys:Computed" );
            p.Message.ShouldBe( "'Computed' is written by the build, never by the configuration: remove it." );
            p.Fix.ShouldBe( EditorProblemData.RemoveFix );
        }
        // It is not one of the keys that can be written.
        Check( """{ "Keys": { "Nope": 1 }, "Endpoint": { "Url": "x" } }""" ).Select( p => p.Message ).ShouldContain( m => m.Contains( "its keys are 'Anchors', 'Days'." ) );
    }

    [TestCase( "24:00:00", "24.00:00:00" )]
    [TestCase( "99:10:00", "99.10:00:00" )]
    [TestCase( "7", "7.00:00:00" )]
    [TestCase( "-7", "-7.00:00:00" )]
    [TestCase( "23:59:59", null )]
    [TestCase( "0", null )]
    [TestCase( "1:30", null )]
    [TestCase( "1:2:3:4", null )]
    [TestCase( "7.00:00:00", null )]
    [TestCase( "00:00:00.5", null )]
    public void an_ambiguous_time_span_is_a_warning( string text, string? expected )
    {
        foreach( var (section, path) in new[] { ($$"""{ "Timeout": "{{text}}" }""", ":Endpoint:Timeout"), ($$"""{ "Lifetimes": { "A": "{{text}}" } }""", ":Endpoint:Lifetimes:A") } )
        {
            // Once, where it is written.
            var problems = Check( """{ "Endpoint": { "Url": "x" } }""", defaults: $$"""{ "Endpoint": {{section}} }""" );
            if( expected == null )
            {
                problems.ShouldBeEmpty();
                continue;
            }
            var p = problems.ShouldHaveSingleItem();
            p.Path.ShouldBe( "Defaults:App:AppIdentity:Defaults" + path );
            p.Severity.ShouldBe( "Warning" );
            p.Message.ShouldContain( "read as days" );
            p.Fix.ShouldBe( EditorPluginReports.SetValueFix );
            p.FixArgument.ShouldBe( $"\"{expected}\"" );
        }
    }

    [Test]
    public void a_model_section_may_be_true_or_false()
    {
        // A nested model and an entry: true is the model with its defaults, false the default or no entry.
        Check( """{ "Endpoint": { "Url": "x", "Limits": true } }""" ).ShouldBeEmpty();
        Check( """{ "Endpoint": { "Url": "x", "Limits": false, "Schemes": { "G": false } } }""" ).ShouldBeEmpty();
    }

    [Test]
    public void the_absent_keys_take_their_value_from_the_Defaults_key_by_key()
    {
        var text = """
            {
              "Defaults": { "App": { "AppIdentity": { "Defaults": { "Endpoint": { "Mode": "Strict", "Limits": { "Max": 5 } } } } } },
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "Endpoint": { "Url": "x" } }, "Defaults": { "Endpoint": { "Retries": 2 } } } } } }
            }
            """;
        var (typed, _) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog );
        var values = EditorDefaults.Compute( typed, _catalog ).Where( v => v.Path.StartsWith( _local ) ).ToList();
        values.ShouldContain( new EditorDefaultedValueData( _local + ":Endpoint:Retries", "2", "AppContexts:B:App:AppIdentity:Defaults:Endpoint:Retries" ) );
        values.ShouldContain( new EditorDefaultedValueData( _local + ":Endpoint:Mode", "\"Strict\"", "Defaults:App:AppIdentity:Defaults:Endpoint:Mode" ) );
        // The keys of a nested model are followed.
        values.ShouldContain( new EditorDefaultedValueData( _local + ":Endpoint:Limits:Max", "5", "Defaults:App:AppIdentity:Defaults:Endpoint:Limits:Max" ) );
        values.ShouldNotContain( v => v.Path == _local + ":Endpoint:Url" );
    }

    [Test]
    public async Task a_key_of_a_model_is_written_with_its_path_Async()
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "EditorForms" );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), """
            {
              "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "Endpoint": true } } } } }
            }
            """ );
        var editor = new ConfiguratorEditorService( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );
        await editor.OpenAsync( TestHelper.Monitor, folder );
        // Without CreatePath: an existing property only.
        await Should.ThrowAsync<CKException>( () => editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Endpoint:Url", "\"x\"" ) );
        // "true" becomes the section of the key.
        var s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Endpoint:Url", "\"https://x\"", createPath: true );
        s.Nodes.Single( n => n.Path == _local + ":Endpoint:Url" ).Value.ShouldBe( "\"https://x\"" );
        // The missing objects of a path.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Endpoint:Limits:Max", "10", createPath: true );
        s.Nodes.Single( n => n.Path == _local + ":Endpoint:Limits:Max" ).Value.ShouldBe( "10" );
        // An existing value.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Endpoint:Limits:Max", "20", createPath: true );
        s.Nodes.Single( n => n.Path == _local + ":Endpoint:Limits:Max" ).Value.ShouldBe( "20" );
        // A value is not a section.
        (await Should.ThrowAsync<CKException>( () => editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Endpoint:Url:Sub", "1", createPath: true ) ))
            .Message.ShouldContain( "is not a section" );
    }

    [Test]
    public void the_root_keys_of_an_App_are_known()
    {
        var text = """
            {
              "Defaults": { "App": { "Logging": { "LogLevel": { "Default": "Warning" } } } },
              "AppContexts": { "B": { "App": { "Name": "$B", "InstanceCount": 2, "Logging": {}, "Runner": { "Count": 3 }, "AppIdentity": {}, "Nope": 1 } } }
            }
            """;
        var (nodes, problems) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog );
        var p = problems.ShouldHaveSingleItem();
        p.Path.ShouldBe( "AppContexts:B:App:Nope" );
        p.Message.ShouldContain( "Unknown key 'Nope' of the App" );
        nodes.Single( n => n.Path == "AppContexts:B:App:Logging" ).Role.ShouldBe( "HostSection" );
        nodes.Single( n => n.Path == "AppContexts:B:App:Runner" ).Role.ShouldBe( "Singleton" );
        nodes.Single( n => n.Path == "Defaults:App:Logging" ).Role.ShouldBe( "HostSection" );
    }

    [Test]
    public void the_Compile_keys_are_checked_against_the_schema_of_the_model()
    {
        Check( """{ "Build": { "Port": 4200 } }""" ).ShouldBeEmpty();
        var p = Check( """{ "Build": { "Port": "x" } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( _local + ":Build:Port" );
        p.Message.ShouldContain( "is an integer." );
        Check( """{ "Build": { "Nope": 1 } }""" ).ShouldContain( e => e.Path == _local + ":Build:Nope" && e.Message.Contains( "Unknown key 'Nope'" ) );
    }

    [Test]
    public void a_feature_without_model_has_no_configuration()
    {
        Check( """{ "Bare": true }""" ).ShouldBeEmpty();
        var p = Check( """{ "Bare": { "Size": 3 } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( _local + ":Bare:Size" );
        p.Message.ShouldContain( "'Bare' has no configuration model, its keys are its options" );
    }

    [Test]
    public void a_NoDefaults_key_can_not_be_set_in_a_Defaults()
    {
        Check( """{ "Keys": { "Anchors": "a", "Days": 3 } }""" ).ShouldBeEmpty();
        Check( "{}", defaults: """{ "Keys": { "Days": 3 } }""" ).ShouldBeEmpty();
        var p = Check( "{}", defaults: """{ "Keys": { "Anchors": "a" } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldEndWith( "Defaults:Keys:Anchors" );
        p.Message.ShouldContain( "can't be set in a \"Defaults\"" );
    }

    [Test]
    public void a_sealed_section_can_not_be_redefined_by_a_nearer_level()
    {
        // Not redefined: no problem ("SealedSection" is reserved in every object, a dictionary included).
        Check( "{}", defaults: """{ "Keys": { "Days": 3, "SealedSection": true } }""" ).ShouldBeEmpty();
        Check( "{}", defaults: """{ "Endpoint": { "Lifetimes": { "A": "00:01:00", "SealedSection": true } } }""" ).ShouldBeEmpty();
        // The party redefines it, a value included.
        // The section is reported (as the reader does), not each of its keys.
        var p = Check( """{ "Keys": { "Days": 4 } }""", defaults: """{ "Keys": { "Days": 3, "SealedSection": true } }""" ).ShouldHaveSingleItem();
        p.Path.ShouldBe( _local + ":Keys" );
        p.Message.ShouldBe( $"'{_local}:Keys' can't be set here: 'Defaults:App:AppIdentity:Defaults:Keys' is sealed (\"SealedSection\": true)." );
        Check( """{ "Keys": false }""", defaults: """{ "Keys": { "Days": 3, "SealedSection": true } }""" ).ShouldHaveSingleItem().Path.ShouldBe( _local + ":Keys" );
        // Not a boolean.
        Check( "{}", defaults: """{ "Keys": { "SealedSection": "yes" } }""" ).ShouldHaveSingleItem().Message.ShouldBe( "\"SealedSection\" must be true or false." );
    }

    [Test]
    public void a_SealedSection_outside_a_Defaults_seals_nothing_and_is_an_error()
    {
        // The own section of a party (nothing is nearer), whatever its value: the rule of CK.ConfigurationReader.
        foreach( var value in new[] { "true", "false" } )
        {
            var p = Check( $$"""{ "Endpoint": { "Url": "https://example.com", "Lifetimes": { "A": "00:01:00", "SealedSection": {{value}} } } }""" ).ShouldHaveSingleItem();
            p.Path.ShouldBe( _local + ":Endpoint:Lifetimes:SealedSection" );
            p.Message.ShouldBe( $"'{_local}:Endpoint:Lifetimes:SealedSection' seals nothing: only a section of a \"Defaults\" can be sealed (a nearer level can't redefine it)." );
        }
        static EditorProblemData[] Central( string text ) => ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), _catalog ).Problems.ToArray();
        // A "Defaults" itself is a bag, not a section.
        Central( """{ "Defaults": { "SealedSection": true } }""" ).ShouldHaveSingleItem().Message
            .ShouldBe( "'Defaults:SealedSection' seals nothing: only a section of a \"Defaults\" can be sealed (a nearer level can't redefine it)." );
        // "Defaults:App" is a section of a "Defaults", but every App redefines it (CK.Engine.Configuration's projection).
        var app = Central( """{ "Defaults": { "App": { "SealedSection": true } } }""" ).ShouldHaveSingleItem();
        app.Path.ShouldBe( "Defaults:App:SealedSection" );
        app.Message.ShouldBe( "\"Defaults:App\" can't be sealed: every App is a nearer level of it (seal its sections instead)." );
    }
}
