using CK.Core;
using NUnit.Framework;
using Shouldly;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class EditorPartiesTests
{
    const string _central = """
        {
          "Domain": "Sample",
          "AppContexts": {
            "Front": { "App": { "AppIdentity": { "FullName": "Sample/$Front/#Dev", "PartyName": "Front" } } },
            "Shops": {
              "Apps": {
                "Customers.$Acme": {},
                "$Trolley": { "InstanceCount": 2, "AppIdentity": { "FullName": "Sample/$Trolley-{Index}/#Dev" } }
              }
            }
          }
        }
        """;

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name, string text )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "Parties", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), text );
        return folder;
    }

    [Test]
    public async Task the_party_of_an_App_is_derived_from_its_name_the_Domain_and_the_environment_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "derived", _central ) );

        s.Parties.ShouldBe( [new EditorPartyData( "AppContexts:Front:App", "$Front", "Sample", "#Dev", "Sample/$Front/#Dev", true, false, "Front" ),
                             new EditorPartyData( "AppContexts:Shops:Apps:Customers.$Acme", "$Acme", "Sample/Customers", "#Dev", "Sample/Customers/$Acme/#Dev", true, false, "Acme" ),
                             // A fleet writes its FullName: the pattern of its party name (the key of a remote that is it).
                             new EditorPartyData( "AppContexts:Shops:Apps:$Trolley", "$Trolley", "Sample", "#Dev", "Sample/$Trolley-{Index}/#Dev", false, true, "Trolley-{Index}" )] );

        // Written, the same FullName is useless; a PartyName is refused by the run time once the FullName is known.
        var fullName = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:FullName" );
        fullName.Severity.ShouldBe( "Warning" );
        fullName.Message.ShouldContain( "it is useless" );
        fullName.Fix.ShouldBe( EditorProblemData.RemoveFix );
        var partyName = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:PartyName" );
        partyName.Severity.ShouldBe( "Error" );
        partyName.Message.ShouldContain( "can't be written: the full name of the App is \"Sample/$Front/#Dev\"" );
        s.Problems.ShouldNotContain( p => p.Path.StartsWith( "AppContexts:Shops:" ) );

        // A different FullName is an error; the fix removes the key.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:FullName", "\"Sample/$Back/#Dev\"" );
        var wrong = s.Problems.Single( p => p.Path == "AppContexts:Front:App:AppIdentity:FullName" );
        wrong.Severity.ShouldBe( "Error" );
        wrong.Message.ShouldContain( "must be \"Sample/$Front/#Dev\"" );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Dev" );
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:FullName" );
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:App:AppIdentity:PartyName" );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":AppIdentity:" ) );

        // The "Environment" of the central configuration.
        s = await editor.AddPropertyAsync( TestHelper.Monitor, null, "", "Environment", "\"#Local\"" );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Local" );

        // In a deployment, its path gives the environment, and the domain when it has one.
        s = await editor.CreateDeploymentAsync( TestHelper.Monitor, "#Production", null );
        s.Parties[0].FullName.ShouldBe( "Sample/$Front/#Production" );
        s = await editor.CreateDeploymentAsync( TestHelper.Monitor, "Paris/Shop/#Staging", null );
        s.Parties.Select( p => p.FullName ).ShouldBe( ["Paris/Shop/$Front/#Staging", "Paris/Shop/Customers/$Acme/#Staging", "Sample/$Trolley-{Index}/#Dev"] );
    }

    [Test]
    public async Task without_a_domain_nothing_is_derived_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "no-domain", """
            {
              "AppContexts": {
                "Front": { "App": { "AppIdentity": { "FullName": "Elsewhere/$Front/#Dev" } } },
                "Back": { "App": {} }
              }
            }
            """ ) );
        // The written FullName gives the domain.
        s.Parties.ShouldBe( [new EditorPartyData( "AppContexts:Front:App", "$Front", null, "#Dev", "Elsewhere/$Front/#Dev", false, false, "Front" ),
                             new EditorPartyData( "AppContexts:Back:App", "$Back", null, "#Dev", null, false, false, "Back" )] );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":AppIdentity:" ) );
    }

    [Test]
    public async Task a_remote_is_an_App_of_the_solution_unless_it_writes_another_domain_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "remotes", """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Shops": { "Apps": { "Customers.$Acme": { "AppIdentity": { "Remotes": { "Front": {}, "Paris": { "DomainName": "Sample/Paris" } } } } } },
                "Worker": { "App": { "InstanceCount": 2, "AppIdentity": { "Remotes": { "Front": true } } } },
                "Front": {
                  "App": {
                    "AppIdentity": {
                      "Remotes": {
                        "Defaults": {},
                        "Acme": {},
                        "Workers": { "PartyName": "$Worker-{Name}", "DomainName": "Sample" },
                        "Elsewhere": { "PartyName": "$Acme", "DomainName": "External" },
                        "Off": false
                      },
                      "Tenants": { "Paris": { "Remotes": { "Acme": true, "Front": { "DomainName": "Partners" } } } }
                    }
                  }
                }
              }
            }
            """ ) );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        var acme = s.Parties.Single( p => p.Party == "$Acme" );
        acme.RemotePaths.ShouldBe( ["AppContexts:Front:App:AppIdentity:Remotes:Acme", "AppContexts:Front:App:AppIdentity:Tenants:Paris:Remotes:Acme"] );
        var worker = s.Parties.Single( p => p.Party == "$Worker" );
        worker.RemoteKey.ShouldBe( "Worker-{Name}" );
        worker.RemotePaths.ShouldBe( ["AppContexts:Front:App:AppIdentity:Remotes:Workers"] );
        // Another domain: another party ("Partners" is not the App itself).
        s.Parties.Single( p => p.Party == "$Front" ).RemotePaths.ShouldBe( ["AppContexts:Shops:Apps:Customers.$Acme:AppIdentity:Remotes:Front", "AppContexts:Worker:App:AppIdentity:Remotes:Front"] );
    }

    [TestCase( """ "Front": { "App": { "AppIdentity": { "Remotes": { "Front": {} } } } } """, "AppContexts:Front:App:AppIdentity:Remotes:Front", "is the App itself ($Front)" )]
    [TestCase( """ "Front": { "App": { "AppIdentity": { "Tenants": { "Paris": { "Remotes": { "Front": true } } } } } } """, "AppContexts:Front:App:AppIdentity:Tenants:Paris:Remotes:Front", "is the App itself ($Front)" )]
    [TestCase( """ "Front": { "App": { "AppIdentity": { "Remotes": { "Worker-{Name}": { "InstanceCount": 3 } } } } } """, "AppContexts:Front:App:AppIdentity:Remotes:Worker-{Name}:InstanceCount", "its \"InstanceCount\" is the one of the App (its fleet), it can't be written" )]
    [TestCase( """ "Front": { "App": {} } """, "Defaults:App:AppIdentity:Remotes:Auth3", "\"Defaults:App\" gives it to every App, $Auth3 included",
               """ "Defaults": { "App": { "AppIdentity": { "Remotes": { "Auth3": {}, "Mailer": { "DomainName": "External" } } } } }, """ )]
    public async Task invalid_remotes_that_are_Apps_are_errors_Async( string front, string path, string expected, string root = "" )
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "invalid-remotes", $$"""
            {
              {{root}}
              "Domain": "Sample",
              "AppContexts": { {{front}}, "Auth3": { "App": {} }, "Worker": { "App": { "InstanceCount": 2 } } }
            }
            """ ) );
        var p = s.Problems.Where( p => p.Path.Contains( ":Remotes:" ) && !p.Message.Contains( "both sides" ) ).ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldContain( expected );
    }

    [Test]
    public async Task adding_a_remote_that_is_an_App_adds_its_reverse_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "add-remote", """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Auth3": { "App": { "AppIdentity": true } },
                "Worker": { "App": { "InstanceCount": 2 } },
                "Front": { "App": {} }
              }
            }
            """ ) );
        // The reverse is added in the same edit (one undo); a section that is true becomes an object.
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Auth3" );
        s.Parties.Single( p => p.Party == "$Auth3" ).RemotePaths.ShouldBe( ["AppContexts:Front:App:AppIdentity:Remotes:Auth3"] );
        s.Parties.Single( p => p.Party == "$Front" ).RemotePaths.ShouldBe( ["AppContexts:Auth3:App:AppIdentity:Remotes:Front"] );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Parties.ShouldAllBe( p => p.RemotePaths.Count == 0 );

        // A fleet is named by its pattern; the reverse exists already: only the remote is added.
        s = await editor.AddPropertyAsync( TestHelper.Monitor, null, "AppContexts:Worker:App", "AppIdentity", """{ "Remotes": { "Auth3": { "Address": "tcp:1" } } }""" );
        s.Problems.Single( p => p.Message.Contains( "both sides" ) ).FixArgument.ShouldBe( "Worker-{Name}" );
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Auth3:App", "Worker-{Name}" );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        s.Nodes.Single( n => n.Path == "AppContexts:Worker:App:AppIdentity:Remotes:Auth3:Address" ).Value.ShouldBe( "\"tcp:1\"" );
        s.Parties.Single( p => p.Party == "$Worker" ).RemotePaths.ShouldBe( ["AppContexts:Auth3:App:AppIdentity:Remotes:Worker-{Name}"] );
        s.Parties.Single( p => p.Party == "$Worker" ).RemotePaths.ShouldHaveSingleItem();
        s.Parties.Single( p => p.Party == "$Auth3" ).RemotePaths.ShouldHaveSingleItem();

        // Another party: no reverse. The App itself and an existing remote are refused.
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Mailer" );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        await Should.ThrowAsync<CKException>( () => editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Front" ) );
        await Should.ThrowAsync<CKException>( () => editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Mailer" ) );
    }

    const string _connected = """
        {
          "Domain": "Sample",
          "AppContexts": {
            "Auth3": { "App": { "AppIdentity": { "Remotes": {{auth3}} } } },
            "Front": { "App": { "AppIdentity": { {{front}} } } }
          }
        }
        """;

    static string Connected( string front, string auth3 ) => _connected.Replace( "{{front}}", front ).Replace( "{{auth3}}", auth3 );

    const string _frontRemote = "AppContexts:Front:App:AppIdentity:Remotes:Auth3";
    const string _auth3Remotes = "AppContexts:Auth3:App:AppIdentity:Remotes";

    [TestCase( """ "Remotes": { "Auth3": {} } """, "{}", _frontRemote, "Front", "{}" )]
    // A remote that is off is not a side: the fix enables it.
    [TestCase( """ "Remotes": { "Auth3": {} } """, """{ "Front": false }""", _frontRemote, "Front", "{}" )]
    // The party of a tenant domain is its key, in its domain.
    [TestCase( """ "Tenants": { "Paris": { "Remotes": { "Auth3": true } } } """, "{}",
               "AppContexts:Front:App:AppIdentity:Tenants:Paris:Remotes:Auth3", "Paris", """{ "DomainName": "Sample/Paris" }""" )]
    [TestCase( """ "Tenants": { "{Name}": { "DomainName": "Sample/Shops/{Name}", "Instances": [ "A", "B" ], "Remotes": { "Auth3": {} } } } """, "{}",
               "AppContexts:Front:App:AppIdentity:Tenants:{Name}:Remotes:Auth3", "{Name}", """{ "DomainName": "Sample/Shops/{Name}", "Instances": [ "A", "B" ] }""" )]
    public async Task a_missing_side_of_a_connection_is_an_error_with_its_fix_Async( string front, string auth3, string path, string key, string added )
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "one-sided", Connected( front, auth3 ) ) );
        var p = s.Problems.Where( p => p.Path.Contains( ":Remotes:" ) ).ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldStartWith( $"This remote is the App $Auth3 that doesn't have the remote \"{key}\"" );
        p.Fix.ShouldBe( EditorProblemData.AddReverseRemoteFix );
        p.FixArgument.ShouldBe( key );
        s.Connections.ShouldHaveSingleItem().ReversePaths.ShouldBeEmpty();

        s = await editor.AddReverseRemoteAsync( TestHelper.Monitor, null, path );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        System.Text.Json.JsonElement.DeepEquals( System.Text.Json.JsonDocument.Parse( s.Nodes.Single( n => n.Path == $"{_auth3Remotes}:{key}" ).Value ?? ReadObject( s, $"{_auth3Remotes}:{key}" ) ).RootElement,
                                                 System.Text.Json.JsonDocument.Parse( added ).RootElement ).ShouldBeTrue();
        s.Connections.Single( c => c.Path == path ).ReversePaths.ShouldBe( [$"{_auth3Remotes}:{key}"] );
        await Should.ThrowAsync<CKException>( () => editor.AddReverseRemoteAsync( TestHelper.Monitor, null, path ) );

        // The two sides are removed in one edit, one undo restores them.
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, path );
        s.Nodes.ShouldNotContain( n => n.Path == path || n.Path == $"{_auth3Remotes}:{key}" );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Nodes.Count( n => n.Path == path || n.Path == $"{_auth3Remotes}:{key}" ).ShouldBe( 2 );

        // The JSON of an object node (its properties are nodes).
        static string ReadObject( EditorSnapshot s, string path )
            => $"{{ {string.Join( ", ", s.Nodes.Where( n => n.Path.StartsWith( path + ":" ) ).Select( n => $"\"{n.Name}\": {n.Value}" ) )} }}";
    }

    [Test]
    public async Task a_missing_side_whose_key_is_another_party_has_no_fix_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "taken", Connected( """ "Remotes": { "Auth3": {} } """, """{ "Front": { "DomainName": "External" } }""" ) ) );
        var p = s.Problems.Where( p => p.Path.Contains( ":Remotes:" ) ).ShouldHaveSingleItem();
        p.Path.ShouldBe( _frontRemote );
        p.Fix.ShouldBeNull();
        // Removing it doesn't touch the other party.
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, _frontRemote );
        s.Nodes.ShouldContain( n => n.Path == $"{_auth3Remotes}:Front" );
    }

    [Test]
    public async Task the_remotes_of_an_Opened_tenant_template_and_of_other_parties_have_no_reverse_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "no-reverse", Connected( """
            "Remotes": { "Mailer": {}, "Auth3": { "DomainName": "External" } },
            "Tenants": { "{Name}": { "DomainName": "Sample/Shops/{Name}", "MaxInstanceCount": 3, "Remotes": { "Auth3": {} } } }
            """, "{}" ) ) );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        s.Connections.ShouldHaveSingleItem().Path.ShouldBe( "AppContexts:Front:App:AppIdentity:Tenants:{Name}:Remotes:Auth3" );
    }

    [Test]
    public async Task the_sides_of_a_connection_in_a_deployment_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "deployment-sides", Connected( """ "Remotes": { "Auth3": {} } """, """{ "Front": {} }""" ) ) );
        s = await editor.CreateDeploymentAsync( TestHelper.Monitor, "#Production", null );
        // One side removed by the overlay: the error is the deployment's, its fix writes in the overlay.
        s = await editor.SetValueAsync( TestHelper.Monitor, "#Production", $"{_auth3Remotes}:Front", "false" );
        s.Problems.Single( p => p.Path == _frontRemote ).Fix.ShouldBe( EditorProblemData.AddReverseRemoteFix );
        s.Documents.Single( d => d.Name == null ).Errors.ShouldBe( 0 );
        s = await editor.AddReverseRemoteAsync( TestHelper.Monitor, "#Production", _frontRemote );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        // The two inherited sides are removed here: the central configuration keeps them.
        s = await editor.RemovePropertyAsync( TestHelper.Monitor, "#Production", _frontRemote );
        s.Connections.ShouldBeEmpty();
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        s = await editor.GetStateAsync( TestHelper.Monitor );
        s.Connections.Count.ShouldBe( 2 );
    }
}
