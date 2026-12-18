using CK.Configurator.Catalog;
using CK.Core;
using CK.Testing;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Shouldly;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfiguratorLocksAndSecretsTests
{
    const string _central = """
        {
          "Domain": "CK",
          "Defaults": { "App": { "$LOCK": { "Local:Demo": "Init" } } },
          "AppContexts": {
            "App": {
              "App": {
                "Local": {
                  "HttpEndpoint": { "Urls": "http://localhost:5000", "Limit": 10 },
                  "Oidc": { "ClientSecret": "s3cr3t" },
                  "Demo": { "Password": "pass" }
                },
                "Defaults": { "$LOCK": { "Store": "Compile" }, "Store": "x" }
              }
            }
          }
        }
        """;

    const string _app = "AppContexts:App:App";
    const string _local = _app + ":Local";

    static ConfiguratorEditorService CreateEditor() => new( new ConfiguratorCatalogService( new ConfiguratorConfiguration() ) );

    static string CreateSolution( string name, string? production = null )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "EditorLocks", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), _central );
        if( production != null )
        {
            Directory.CreateDirectory( Path.Combine( folder, "Deployment", "#Production" ) );
            File.WriteAllText( Path.Combine( folder, "Deployment", "#Production", "ckonf.jsonc" ), production );
        }
        return folder;
    }

    [Test]
    public async Task the_locks_of_the_LOCK_entries_and_their_fallbacks_Async()
    {
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, CreateSolution( "locks-view" ) );
        // "Defaults:App" applies to every App; the "Defaults" of an App to its local party too.
        // The object whose "$LOCK" holds the entry: where it is unlocked (or removed, for a pattern).
        s.Nodes.Single( n => n.Path == _local + ":Demo:Password" ).ShouldSatisfyAllConditions( n => n.LockLevel.ShouldBe( "Init" ),
                                                                                             n => n.CanUnlock.ShouldBeFalse(),
                                                                                             n => n.LockContainer.ShouldBe( "Defaults:App" ) );
        s.Nodes.Single( n => n.Path == _app + ":Defaults:Store" ).ShouldSatisfyAllConditions( n => n.LockLevel.ShouldBe( "Compile" ),
                                                                                            n => n.CanUnlock.ShouldBeTrue(),
                                                                                            n => n.LockContainer.ShouldBe( _app + ":Defaults" ) );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).LockLevel.ShouldBeNull();
        // The entries of a "$LOCK" are not locked values.
        s.Nodes.Where( n => n.Path.Contains( "$LOCK" ) ).ShouldAllBe( n => n.LockLevel == null );
        // "Local:Demo" names no property of "Defaults:App": an absent property, below "Defaults:App", that can be unlocked.
        var absent = s.Nodes.Single( n => n.Path == "Defaults:App:Local:Demo" );
        absent.ShouldSatisfyAllConditions( n => n.Kind.ShouldBe( "Absent" ),
                                           n => n.Name.ShouldBe( "Local:Demo" ),
                                           n => n.Depth.ShouldBe( 2 ),
                                           n => n.LockLevel.ShouldBe( "Init" ),
                                           n => n.CanUnlock.ShouldBeTrue(),
                                           n => n.LockContainer.ShouldBe( "Defaults:App" ) );
        // After the properties of "Defaults:App".
        var index = s.Nodes.ToList().FindIndex( n => n.Path == "Defaults:App:Local:Demo" );
        s.Nodes[index - 1].Path.ShouldStartWith( "Defaults:App" );
        s.Nodes[index + 1].Path.ShouldBe( "AppContexts" );
        // Unlocked: it disappears.
        s = await editor.UnlockPropertyAsync( TestHelper.Monitor, null, "Defaults:App:Local:Demo" );
        s.Nodes.ShouldNotContain( n => n.Kind == "Absent" );
        s.Nodes.ShouldNotContain( n => n.Path == "Defaults:App:$LOCK" );
    }

    [Test]
    public async Task lock_and_unlock_a_property_Async()
    {
        var folder = CreateSolution( "lock", production: """{ "AppContexts": { "App": { "App": { "Local": { "HttpEndpoint": { "Urls": "https://*:443" } } } } } }""" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );

        // In the "$LOCK" of the App (created), the path relative to it as the pattern.
        var s = await editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Init" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint" ).ShouldSatisfyAllConditions( n => n.LockLevel.ShouldBe( "Init" ), n => n.CanUnlock.ShouldBeTrue() );
        // A pattern covers what is below it.
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).ShouldSatisfyAllConditions( n => n.LockLevel.ShouldBe( "Init" ), n => n.CanUnlock.ShouldBeFalse() );
        // Another entry of the same "$LOCK"; the lowest level wins.
        s = await editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint:Urls", "Compile" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).ShouldSatisfyAllConditions( n => n.LockLevel.ShouldBe( "Compile" ), n => n.CanUnlock.ShouldBeTrue() );
        // A lock lowers a level: "Run" restricts nothing, a value is "Init" by default (without a catalog too), and the
        // level that it is already locked at, or a level above the one of a lock that it can't change, is nothing new.
        (await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Run" ) ))
            .Message.ShouldContain( "\"Run\" restricts nothing" );
        (await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint:Limit", "Init" ) ))
            .Message.ShouldContain( "a lock lowers" );
        await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint:Urls", "Compile" ) );
        await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Init" ) );
        s = await editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Compile" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Limit" ).LockLevel.ShouldBe( "Compile" );

        // The view of a deployment shows the locks; they are edited in the central configuration.
        var p = await editor.GetStateAsync( TestHelper.Monitor, "#Production" );
        p.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).LockLevel.ShouldBe( "Compile" );
        await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, "#Production", _local + ":HttpEndpoint", "Init" ) );
        // Outside an App or a configurable real object.
        (await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, "Domain", "Compile" ) )).Message.ShouldContain( "can't be locked" );
        await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint", "Later" ) );
        // Only a literal pattern at the path of the property is unlocked.
        (await Should.ThrowAsync<CKException>( () => editor.UnlockPropertyAsync( TestHelper.Monitor, null, _local + ":Demo:Password" ) )).Message.ShouldContain( "\"$LOCK\" of 'Defaults:App'" );

        s = await editor.UnlockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint:Urls" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).LockLevel.ShouldBe( "Compile" );
        s = await editor.UnlockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint" );
        s.Nodes.Single( n => n.Path == _local + ":HttpEndpoint:Urls" ).LockLevel.ShouldBeNull();
        // The "$LOCK" that became empty is removed: back to the file as it was.
        await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ShouldBe( _central );
    }

    [Test]
    public async Task a_value_of_a_configurable_real_object_is_locked_in_its_section_Async()
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "EditorLocks", "real-object" );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "ckonf.jsonc" ), """
            {
              "AppContexts": {
                "App": {
                  "SqlServer": { "DefaultDatabaseConnectionString": "Server=.;Database=Db" },
                  "App": {}
                }
              }
            }
            """ );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        const string section = "AppContexts:App:SqlServer";
        var s = await editor.LockPropertyAsync( TestHelper.Monitor, null, section + ":DefaultDatabaseConnectionString", "Compile" );
        s.Nodes.Single( n => n.Path == section + ":$LOCK:DefaultDatabaseConnectionString" ).Value.ShouldBe( "\"Compile\"" );
        // The section itself is in no App and in no real object: its values are locked, not the section.
        (await Should.ThrowAsync<CKException>( () => editor.LockPropertyAsync( TestHelper.Monitor, null, section, "Compile" ) ))
            .Message.ShouldContain( "can't be locked" );
    }

    [Test]
    public async Task an_entry_of_a_LOCK_that_names_no_property_is_removed_by_its_holder_Async()
    {
        var folder = CreateSolution( "lock-entry" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        // "Store" is in the "Defaults" of the App: "Local:Nothing" names no property (it burns an absence).
        await editor.LockPropertyAsync( TestHelper.Monitor, null, _local + ":HttpEndpoint:Limit", "Compile" );
        var s = await editor.RemoveLockEntryAsync( TestHelper.Monitor, null, _app, "Local:HttpEndpoint:Limit" );
        s.Nodes.ShouldNotContain( n => n.Path == _app + ":$LOCK" );
        s = await editor.RemoveLockEntryAsync( TestHelper.Monitor, null, "Defaults:App", "Local:Demo" );
        s.Nodes.Single( n => n.Path == _local + ":Demo:Password" ).LockLevel.ShouldBeNull();
        (await Should.ThrowAsync<CKException>( () => editor.RemoveLockEntryAsync( TestHelper.Monitor, null, _app, "Nope" ) )).Message.ShouldContain( "has no \"$LOCK\" entry 'Nope'" );
        await Should.ThrowAsync<CKException>( () => editor.RemoveLockEntryAsync( TestHelper.Monitor, "#Production", _app, "Nope" ) );
        await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ShouldNotContain( "Local:Demo" );
    }

    [Test]
    public async Task the_development_secrets_are_set_by_their_name_Async()
    {
        var folder = CreateSolution( "secret" );
        var secretsFile = Path.Combine( folder, "#Dev", "Secrets.json" );
        var editor = CreateEditor();
        var s = await editor.OpenAsync( TestHelper.Monitor, folder );
        s.Nodes.Single( n => n.Path == _local + ":Oidc:ClientSecret" ).SecretName.ShouldBeNull();
        s.Files.ShouldBeEmpty();
        s.DevSecrets.ShouldBeEmpty();

        // The automatic name: the environment, the domain and the path (without "AppContexts").
        const string auto = "Dev:CK:App:App:Local:Oidc:ClientSecret";
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Oidc:ClientSecret", """{ "$SECRET": "(auto)" }""" );
        s.Nodes.Single( n => n.Path == _local + ":Oidc:ClientSecret" ).ShouldSatisfyAllConditions( n => n.SecretName.ShouldBe( auto ),
                                                                                                 n => n.SecretIsAuto.ShouldBeTrue(),
                                                                                                 n => n.SecretStatus.ShouldBe( "Missing" ) );
        (await Should.ThrowAsync<CKException>( () => editor.SetDevSecretAsync( TestHelper.Monitor, "Bad Name", "x" ) )).Message.ShouldContain( "Invalid secret name" );
        s = await editor.SetDevSecretAsync( TestHelper.Monitor, auto, "s3cr3t" );
        s.IsDirty.ShouldBeTrue();
        // The development secrets are a file of the state once a command changed them (S12a).
        var file = s.Files.ShouldHaveSingleItem();
        file.Name.ShouldBe( "#Dev/Secrets.json" );
        Path.GetFullPath( file.FilePath ).ShouldBe( Path.GetFullPath( secretsFile ) );
        file.IsDirty.ShouldBeTrue();
        s.DevSecrets.ShouldBe( [auto] );
        s.Nodes.Single( n => n.Path == _local + ":Oidc:ClientSecret" ).SecretStatus.ShouldBe( "Set" );
        (await editor.GetDevSecretAsync( auto )).ShouldBe( "s3cr3t" );
        (await editor.GetDevSecretAsync( "Nope" )).ShouldBeNull();

        // A chosen name; a development default is used when the secret is missing.
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Demo:Password", """{ "$SECRET": "Demo:Password", "$DEV_DEFAULT": "pass" }""" );
        s.Nodes.Single( n => n.Path == _local + ":Demo:Password" ).ShouldSatisfyAllConditions( n => n.SecretName.ShouldBe( "Demo:Password" ),
                                                                                             n => n.SecretIsAuto.ShouldBeFalse(),
                                                                                             n => n.SecretDevDefault.ShouldBe( "pass" ),
                                                                                             n => n.SecretCodeDevDefault.ShouldBeNull(),
                                                                                             n => n.SecretStatus.ShouldBe( "Default" ) );

        s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
        s.IsDirty.ShouldBeFalse();
        s.Files.ShouldHaveSingleItem().IsDirty.ShouldBeFalse();
        File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ShouldNotContain( "s3cr3t" );
        CK.Core.ConfigurationSecret.TryReadFile( secretsFile, out var values, out var error ).ShouldBeTrue( error );
        values[auto].ShouldBe( "s3cr3t" );

        // Undo and redo the secrets as the documents.
        s = await editor.RemoveDevSecretAsync( TestHelper.Monitor, auto );
        s.DevSecrets.ShouldBeEmpty();
        s.Nodes.Single( n => n.Path == _local + ":Oidc:ClientSecret" ).SecretStatus.ShouldBe( "Missing" );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s.DevSecrets.ShouldBe( [auto] );
        s.IsDirty.ShouldBeFalse();
        s = await editor.RedoAsync( TestHelper.Monitor );
        s.DevSecrets.ShouldBeEmpty();

        // A secret that the file doesn't have is "Missing" (an optional handle, an error of the checker, is "MissingOptional").
        File.WriteAllText( secretsFile, "{}" );
        s = await editor.ReloadAsync( TestHelper.Monitor, null );
        s = await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Demo:Password", """{ "$SECRET?": "Demo:Password" }""" );
        s.Nodes.Single( n => n.Path == _local + ":Demo:Password" ).SecretStatus.ShouldBe( "MissingOptional" );
    }

    [Test]
    public async Task an_entry_is_renamed_where_it_is_written_Async()
    {
        var folder = CreateSolution( "rename-entry", production: """{ "AppContexts": { "App": { "App": { "Local": { "Extra": { "A": 1 } } } } } }""" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        var s = await editor.RenamePropertyAsync( TestHelper.Monitor, null, _local + ":Demo", "Demo2" );
        s.Nodes.ShouldContain( n => n.Path == _local + ":Demo2:Password" );
        s.Nodes.ShouldNotContain( n => n.Path == _local + ":Demo" );
        (await Should.ThrowAsync<CKException>( () => editor.RenamePropertyAsync( TestHelper.Monitor, null, _local + ":Demo2", "Oidc" ) )).Message.ShouldContain( "already exists" );
        (await Should.ThrowAsync<CKException>( () => editor.RenamePropertyAsync( TestHelper.Monitor, null, _local + ":Demo2", "Defaults" ) )).Message.ShouldContain( "Invalid name" );
        (await Should.ThrowAsync<CKException>( () => editor.RenamePropertyAsync( TestHelper.Monitor, null, _local + ":Demo2", "a:b" ) )).Message.ShouldContain( "Invalid name" );
        // A deployment renames what its overlay writes, never an inherited property.
        (await Should.ThrowAsync<CKException>( () => editor.RenamePropertyAsync( TestHelper.Monitor, "#Production", _local + ":Oidc", "X" ) )).Message.ShouldContain( "is not written by the deployment" );
        s = await editor.RenamePropertyAsync( TestHelper.Monitor, "#Production", _local + ":Extra", "Other" );
        s.Nodes.ShouldContain( n => n.Path == _local + ":Other:A" && n.Origin == "Deployment" );
        s = await editor.UndoAsync( TestHelper.Monitor );
        s = await editor.GetStateAsync( TestHelper.Monitor, "#Production" );
        s.Nodes.ShouldContain( n => n.Path == _local + ":Extra:A" );
    }

    [Test]
    public async Task the_automatic_name_of_a_deployment_is_its_environment_Async()
    {
        var folder = CreateSolution( "secret-deployment", production: "{}" );
        var editor = CreateEditor();
        await editor.OpenAsync( TestHelper.Monitor, folder );
        await editor.SetValueAsync( TestHelper.Monitor, null, _local + ":Oidc:ClientSecret", """{ "$SECRET": "(auto)", "$DEV_DEFAULT": "s3cr3t" }""" );
        var s = await editor.GetStateAsync( TestHelper.Monitor, "#Production" );
        s.DevSecrets.ShouldBeEmpty( "The central view only." );
        s.Nodes.Single( n => n.Path == _local + ":Oidc:ClientSecret" ).ShouldSatisfyAllConditions( n => n.SecretName.ShouldBe( "Production:CK:App:App:Local:Oidc:ClientSecret" ),
                                                                                                 n => n.SecretStatus.ShouldBeNull(),
                                                                                                 n => n.SecretDevDefault.ShouldBeNull( "A deployment never uses a development default." ) );
    }

    [Test]
    public void the_code_decides_whether_a_secret_is_optional_and_gives_its_development_default()
    {
        static CatalogModel Catalog( SecretDeclaration secret ) => CatalogModel.Create( TestHelper.Monitor, null!,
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
                            FullName = "Sample.Oidc",
                            CSharpName = "Oidc",
                            Configurable = new ConfigurableType( "PartyFeature", "Oidc", false, "Party" ),
                            Secrets = [secret]
                        },
                        TestAppIdentity.Type
                    ]
                }
            }
        ] );
        static EditorNodeData Annotate( CatalogModel catalog, string handle )
        {
            var text = $$"""{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "Oidc": { "G": { "ClientSecret": {{handle}} } } } } } } } }""";
            var (typed, _) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), catalog );
            var scope = new EditorAnnotations.SecretScope( "Dev", "Sample/Auth3", p => p == "AppContexts:B:App" ? "$B" : null );
            var nodes = EditorAnnotations.Annotate( typed, catalog, new HashSet<string>(), out _, scope );
            return nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:Oidc:G:ClientSecret" );
        }
        var withDefault = Catalog( new SecretDeclaration( "Party:*:ClientSecret", DevDefault: "Server=.;Database={Domain}_{AppContext}_{App}_{Entry}" ) );
        Annotate( withDefault, """{ "$SECRET": "(auto)" }""" ).ShouldSatisfyAllConditions(
            n => n.SecretName.ShouldBe( "Dev:Sample:Auth3:B:App:AppIdentity:Local:Oidc:G:ClientSecret" ),
            n => n.SecretIsAuto.ShouldBeTrue(),
            n => n.SecretDevDefault.ShouldBe( "Server=.;Database=Sample_Auth3_B_B_G" ),
            n => n.SecretCodeDevDefault.ShouldBe( "Server=.;Database=Sample_Auth3_B_B_G" ),
            n => n.SecretStatus.ShouldBe( "Default" ) );
        // A written development default overrides the one of the code, which is still given (the form shows it above).
        Annotate( withDefault, """{ "$SECRET": "G", "$DEV_DEFAULT": "written" }""" ).ShouldSatisfyAllConditions(
            n => n.SecretDevDefault.ShouldBe( "written" ),
            n => n.SecretCodeDevDefault.ShouldBe( "Server=.;Database=Sample_Auth3_B_B_G" ) );
        // A nullable property: the code lets it be missing.
        Annotate( Catalog( new SecretDeclaration( "Party:*:ClientSecret", IsOptional: true ) ), """{ "$SECRET": "G" }""" ).SecretStatus.ShouldBe( "MissingOptional" );
    }

    [Test]
    public void the_locks_of_the_packages_and_the_capabilities_come_from_the_catalog()
    {
        var catalog = CatalogModel.Create( TestHelper.Monitor, null!,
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
                            FullName = "Sample.HttpEndpoint",
                            CSharpName = "HttpEndpoint",
                            Configurable = new ConfigurableType( "PartyFeature", "HttpEndpoint", false, "Local" ),
                            Locks = [new ConfigurationLock( "Party:Kestrel", "Compile", null )],
                            PropertyLevels = [new PropertyLevel( "Urls", "Init" )]
                        },
                        TestAppIdentity.Type
                    ]
                }
            }
        ] );
        var text = """{ "AppContexts": { "B": { "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "x", "Kestrel": { "A": 1 } } } } } } } }""";
        var (typed, _) = ConfigurationChecker.Check( ConfiguratorEditorService.ReadNodes( text ), catalog );
        var nodes = EditorAnnotations.Annotate( typed, catalog, null, out _ );
        var kestrel = nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Kestrel:A" );
        kestrel.LockLevel.ShouldBe( "Compile" );
        kestrel.LockSource.ShouldBe( "[ConfigurationLock( \"Party:Kestrel\" )] of 'HttpEndpoint'" );
        kestrel.CanUnlock.ShouldBeFalse();
        kestrel.LockContainer.ShouldBeNull( "A lock of the code is in no \"$LOCK\"." );
        nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Urls" ).ShouldSatisfyAllConditions( n => n.MaxLevel.ShouldBe( "Init" ),
                                                                                                          n => n.LockLevel.ShouldBeNull() );
        nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Kestrel" ).MaxLevel.ShouldBeNull();
        // A value of a configurable type without a declared level is "Init" (the default); a section may hold "Run" values.
        kestrel.MaxLevel.ShouldBe( "Init" );
        // The levels of a lock (L1, L2): below the level of the value, never "Run", nothing below its lock.
        EditorAnnotations.LockLevels( nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Urls" ) ).ShouldBe( ["Compile"] );
        EditorAnnotations.LockLevels( nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint" ) ).ShouldBe( ["Compile", "Init"] );
        EditorAnnotations.LockLevels( kestrel ).ShouldBeEmpty();
        EditorAnnotations.LockLevels( nodes.Single( n => n.Path == "AppContexts:B:App:AppIdentity:Local:HttpEndpoint:Kestrel" ) ).ShouldBeEmpty();
    }
}
