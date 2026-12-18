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
                "Shops": { "Apps": { "Customers.$Acme": {} } },
                "Worker": { "App": { "InstanceCount": 2 } },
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
        s.Parties.Single( p => p.Party == "$Front" ).RemotePaths.ShouldBeEmpty();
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
        var p = s.Problems.Where( p => p.Path.Contains( ":Remotes:" ) ).ShouldHaveSingleItem();
        p.Path.ShouldBe( path );
        p.Severity.ShouldBe( "Error" );
        p.Message.ShouldContain( expected );
    }

    [Test]
    public async Task adding_a_remote_that_is_an_App_can_add_its_reverse_Async()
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
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Auth3", reverse: true );
        s.Parties.Single( p => p.Party == "$Auth3" ).RemotePaths.ShouldBe( ["AppContexts:Front:App:AppIdentity:Remotes:Auth3"] );
        s.Parties.Single( p => p.Party == "$Front" ).RemotePaths.ShouldBe( ["AppContexts:Auth3:App:AppIdentity:Remotes:Front"] );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.Parties.ShouldAllBe( p => p.RemotePaths.Count == 0 );

        // A fleet is named by its pattern; the reverse exists already: only the remote is added.
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Auth3:App", "Worker-{Name}", reverse: false );
        s.Parties.Single( p => p.Party == "$Worker" ).RemotePaths.ShouldBe( ["AppContexts:Auth3:App:AppIdentity:Remotes:Worker-{Name}"] );
        s.Parties.Single( p => p.Party == "$Auth3" ).RemotePaths.ShouldBeEmpty();
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Worker:App", "Auth3", reverse: true );
        s.Parties.Single( p => p.Party == "$Worker" ).RemotePaths.ShouldHaveSingleItem();
        s.Parties.Single( p => p.Party == "$Auth3" ).RemotePaths.ShouldHaveSingleItem();

        // Another party: no reverse. The App itself and an existing remote are refused.
        s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Mailer", reverse: true );
        s.Problems.ShouldNotContain( p => p.Path.Contains( ":Remotes:" ) );
        await Should.ThrowAsync<CKException>( () => editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Front", reverse: true ) );
        await Should.ThrowAsync<CKException>( () => editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:App", "Mailer", reverse: true ) );
    }
}
