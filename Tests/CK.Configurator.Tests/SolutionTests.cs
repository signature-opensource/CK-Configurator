using CK.Configurator.Catalog;
using CK.Core;
using CK.Packaging.Abstractions;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator.Tests;

[TestFixture]
public class SolutionTests
{
    const string _version = "2026.11.22-0.uc.0.ci.0";

    static PackageAnalysis Package( string id, AssemblyRole role, string[]? requires = null, params string[] dependencies )
        => new()
        {
            PackageId = id,
            Version = "1.0.0",
            Dependencies = dependencies.Select( d => new PackageDependency( d, "[1.0.0, )" ) ).ToList(),
            Assemblies = [new AssemblyAnalysis { Name = id, Role = role, RequiredEngines = (requires ?? []).Select( r => new RequiredEngine( r, null ) ).ToList() }]
        };

    // A catalog whose models require engines:
    // - CK.AppIdentity requires CK.AppIdentity.Engine (that depends on CK.Engine, brought by CK.AppBuilder).
    // - CK.Sample.Model (that depends on CK.AppIdentity) requires CK.Sample.Engine (that depends on CK.AppIdentity.Engine).
    // - CK.Other.Model requires CK.Other.Runtime, an engine that requires CK.Other.Engine (no dependency between them).
    // - CK.Db.Model requires CK.Db.Runtime, an engine that requires CK.Db.Engine (that depends on it) and depends on
    //   CK.Setupable.Runtime, an engine that requires CK.Setupable.Engine (the chain of CK.SqlServer.Setup.Model).
    // Its profile has CK.AppBuilder and CK.AppHost (they are not packages of the catalog) and one feed (an empty folder).
    static CatalogModel CreateCatalog( string feed )
    {
        PackageAnalysis[] packages =
        [
            Package( "CK.AppIdentity", AssemblyRole.Model, ["CK.AppIdentity.Engine"] ),
            Package( "CK.Sample.Model", AssemblyRole.Model, ["CK.Sample.Engine"], "CK.AppIdentity" ),
            Package( "CK.Other.Model", AssemblyRole.Model, ["CK.Other.Runtime"] ),
            Package( "CK.Engine", AssemblyRole.Engine ),
            Package( "CK.AppIdentity.Engine", AssemblyRole.Engine, null, "CK.Engine" ),
            Package( "CK.Sample.Engine", AssemblyRole.Engine, null, "CK.AppIdentity.Engine" ),
            Package( "CK.Other.Runtime", AssemblyRole.Engine, ["CK.Other.Engine"] ),
            Package( "CK.Other.Engine", AssemblyRole.Engine ),
            Package( "CK.AppHost", AssemblyRole.Basic ),
            Package( "CK.Db.Model", AssemblyRole.Model, ["CK.Db.Runtime"] ),
            Package( "CK.Db.Runtime", AssemblyRole.Engine, ["CK.Db.Engine"], "CK.Setupable.Runtime" ),
            Package( "CK.Setupable.Runtime", AssemblyRole.Engine, ["CK.Setupable.Engine"] ),
            Package( "CK.Db.Engine", AssemblyRole.Engine, null, "CK.Db.Runtime" ),
            Package( "CK.Setupable.Engine", AssemblyRole.Engine, null, "CK.Setupable.Runtime" )
        ];
        var produced = packages.Select( p => $"\"{p.PackageId}@1.0.0\"" ).Append( "\"CK.AppBuilder@9.0.0\"" );
        var profile = PublishedProfile.Parse( Encoding.UTF8.GetBytes( $$"""
            {
              "StackUrl": "https://github.com/signature-opensource/CK-Stack",
              "World": "CK",
              "Version": "{{_version}}",
              "IsDeprecated": false,
              "Repositories": [
                { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE", "Packages": [ {{string.Join( ", ", produced )}} ] }
              ],
              "Feeds": [ { "Name": "Local", "Url": {{JsonSerializer.Serialize( feed.Replace( '\\', '/' ) )}} } ]
            }
            """ ) ).ShouldNotBeNull();
        return CatalogModel.Create( TestHelper.Monitor, new CatalogSource( profile ), packages );
    }

    [Test]
    public void the_engines_of_a_Builder_are_the_RequiredEngine_closure_of_its_Apps()
    {
        var catalog = CreateCatalog( TestHelper.TestProjectFolder );
        SolutionFiles.RequiredEngines( catalog, ["CK.Sample.Model", "CK.Other.Model"] )
                     .Order( StringComparer.Ordinal )
                     .ShouldBe( ["CK.AppIdentity.Engine", "CK.Other.Engine", "CK.Other.Runtime", "CK.Sample.Engine"] );
        // CK.Sample.Engine brings CK.AppIdentity.Engine: it is not written.
        SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage], ["CK.Sample.Model", "CK.Other.Model"] )
                     .ShouldBe( ["CK.Other.Engine", "CK.Other.Runtime", "CK.Sample.Engine"] );
        SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage], ["CK.AppIdentity"] ).ShouldBe( ["CK.AppIdentity.Engine"] );
        // What the Builder references (and what it brings) is not missing.
        SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage, "CK.Sample.Engine", "CK.Other.Engine"], ["CK.Sample.Model", "CK.Other.Model"] )
                     .ShouldBe( ["CK.Other.Runtime"] );
        SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage, "CK.Other.Engine"], [] ).ShouldBeEmpty();
    }

    [Test]
    public void the_engines_required_by_what_an_engine_brings_are_required()
    {
        var catalog = CreateCatalog( TestHelper.TestProjectFolder );
        SolutionFiles.RequiredEngines( catalog, ["CK.Db.Model"] )
                     .Order( StringComparer.Ordinal ).ToList()
                     .ShouldBe( ["CK.Db.Engine", "CK.Db.Runtime", "CK.Setupable.Engine"],
                                "CK.Db.Runtime brings CK.Setupable.Runtime: what it requires is required." );
        // CK.Db.Engine brings CK.Db.Runtime, not CK.Setupable.Engine.
        SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage], ["CK.Db.Model"] ).ShouldBe( ["CK.Db.Engine", "CK.Setupable.Engine"] );
        var (added, removed) = SolutionFiles.EngineChanges( catalog, [SolutionFiles.AppBuilderPackage, "CK.Db.Engine", "CK.Setupable.Engine"], ["CK.Db.Model"] );
        added.ShouldBeEmpty();
        removed.ShouldBeEmpty( "The synchronization never removes a required engine." );
    }

    [Test]
    public void the_engines_of_a_Builder_follow_the_packages_of_its_Apps()
    {
        var catalog = CreateCatalog( TestHelper.TestProjectFolder );
        SolutionFiles.IsEngine( catalog, "CK.Engine" ).ShouldBeTrue();
        SolutionFiles.IsEngine( catalog, "CK.AppIdentity" ).ShouldBeFalse();
        SolutionFiles.IsEngine( catalog, SolutionFiles.AppBuilderPackage ).ShouldBeFalse();
        // CK.Sample.Engine brings CK.AppIdentity.Engine: the latter goes.
        var (added, removed) = SolutionFiles.EngineChanges( catalog, [SolutionFiles.AppBuilderPackage, "CK.AppIdentity.Engine", "CK.Sample.Engine"], ["CK.Sample.Model"] );
        added.ShouldBeEmpty();
        removed.ShouldBe( ["CK.AppIdentity.Engine"] );
        SolutionFiles.BroughtEngines( catalog, [SolutionFiles.AppBuilderPackage, "CK.AppIdentity.Engine", "CK.Sample.Engine"], removed ).ShouldBe( ["CK.AppIdentity.Engine"] );
        // The engines that no App requires go, the missing one comes.
        (added, removed) = SolutionFiles.EngineChanges( catalog, [SolutionFiles.AppBuilderPackage, "CK.Sample.Engine", "CK.Other.Engine"], ["CK.AppIdentity"] );
        added.ShouldBe( ["CK.AppIdentity.Engine"] );
        removed.ShouldBe( ["CK.Other.Engine", "CK.Sample.Engine"] );
        SolutionFiles.BroughtEngines( catalog, [SolutionFiles.AppBuilderPackage, "CK.Sample.Engine", "CK.Other.Engine"], removed ).ShouldBeEmpty();
        // What is not an engine of the catalog is never removed.
        (added, removed) = SolutionFiles.EngineChanges( catalog, [SolutionFiles.AppBuilderPackage, "CK.AppHost", "Not.In.Catalog"], [] );
        added.ShouldBeEmpty();
        removed.ShouldBeEmpty();
    }

    [Test]
    public void the_slnx_is_edited_as_text()
    {
        var text = SolutionFiles.Slnx().Replace( "\r\n", "\n" );
        text = SolutionFiles.AddSlnxProjects( text, "/Front/", ["Front\\Front.Builder\\Front.Builder.csproj", "Front/Front.App/Front.App.csproj"] );
        text = SolutionFiles.AddSlnxProjects( text, null, ["Tools/Tool.csproj"] );
        text = SolutionFiles.AddSlnxProjects( text, "/Front/", ["Front/Front.Host/Front.Host.csproj", "Front/Front.App/Front.App.csproj"] );
        text.ShouldBe( """
            <Solution>
              <Folder Name="/Solution Items/">
                <File Path=".gitignore" />
                <File Path="ckonf.json" />
                <File Path="Directory.Build.props" />
                <File Path="global.json" />
                <File Path="nuget.config" />
              </Folder>
              <Folder Name="/Front/">
                <Project Path="Front/Front.Builder/Front.Builder.csproj" />
                <Project Path="Front/Front.App/Front.App.csproj" />
                <Project Path="Front/Front.Host/Front.Host.csproj" />
              </Folder>
              <Project Path="Tools/Tool.csproj" />
            </Solution>

            """.Replace( "\r\n", "\n" ) );
        SolutionFiles.FindSlnxFolder( text, "Front\\Front.Builder\\Front.Builder.csproj" ).ShouldBe( "/Front/" );
        SolutionFiles.FindSlnxFolder( text, "Tools/Tool.csproj" ).ShouldBeNull();
        // A folder that becomes empty is removed.
        var removed = SolutionFiles.RemoveSlnxProjects( text, ["Front/Front.App/Front.App.csproj", "Front/Front.Host/Front.Host.csproj"] );
        removed.ShouldNotContain( "Front.App" );
        removed.ShouldContain( "<Folder Name=\"/Front/\">" );
        removed = SolutionFiles.RemoveSlnxProjects( removed, ["Front\\Front.Builder\\Front.Builder.csproj", "Tools/Tool.csproj"] );
        removed.ShouldBe( SolutionFiles.Slnx().Replace( "\r\n", "\n" ) );
    }

    [Test]
    public void the_ProjectReferences_of_a_project_are_edited_as_text()
    {
        var text = SolutionFiles.BuilderProject( "9.0.0", [("CK.Sample.Engine", "1.0.0")], ["..\\Front.App\\Front.App.csproj"] );
        ProjectFileEditor.GetPackageReferences( text ).ShouldBe( ["CK.AppBuilder", "CK.Sample.Engine"] );
        text = ProjectFileEditor.AddProjectReference( text, "..\\Jobs.App\\Jobs.App.csproj" );
        ProjectFileEditor.AddProjectReference( text, "../Jobs.App/Jobs.App.csproj" ).ShouldBe( text );
        ProjectFileEditor.GetProjectReferences( text ).ShouldBe( ["..\\Front.App\\Front.App.csproj", "..\\Jobs.App\\Jobs.App.csproj"] );
        text = ProjectFileEditor.RemoveProjectReference( text, "../Front.App/Front.App.csproj" ).ShouldNotBeNull();
        text = ProjectFileEditor.RemoveProjectReference( text, "..\\Jobs.App\\Jobs.App.csproj" ).ShouldNotBeNull();
        ProjectFileEditor.GetProjectReferences( text ).ShouldBeEmpty();
        text.ShouldNotContain( "The App projects" + Environment.NewLine + "  <ItemGroup>" + Environment.NewLine + "  </ItemGroup>" );
        ProjectFileEditor.RemoveProjectReference( text, "..\\Jobs.App\\Jobs.App.csproj" ).ShouldBeNull();
        // A project without ProjectReference gets an ItemGroup.
        ProjectFileEditor.AddProjectReference( text, "..\\A\\A.csproj" ).ShouldContain( "<ProjectReference Include=\"..\\A\\A.csproj\" />" );
    }

    [Test]
    public async Task a_solution_is_created_then_its_AppContexts_and_Apps_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "Solution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        var stack = ConfiguratorCommandsTests.CreateStack();
        // The commits of the configurator (the tests may run without a git identity).
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, _version, CreateCatalog( feed ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            // The solution: its files, git init and a first commit.
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version );
            Log( s );
            s.Folder.ShouldBe( folder );
            s.Problems.ShouldNotContain( p => p.Severity == "Error" || p.Severity == "Warning" );
            foreach( var f in new[] { "Shop.slnx", "ckonf.json", "nuget.config", "global.json", "Directory.Build.props", ".gitignore" } )
            {
                File.Exists( Path.Combine( folder, f ) ).ShouldBeTrue( f );
            }
            File.ReadAllText( Path.Combine( folder, "nuget.config" ) ).ShouldContain( $"value=\"{feed.Replace( '\\', '/' )}\"" );
            var central = ReadJson( folder );
            central.GetProperty( "Domain" ).GetString().ShouldBe( "Acme/Shop" );
            central.GetProperty( "GlobalDomainPrefix" ).GetString().ShouldBe( "Acme/Shop" );
            central.GetProperty( "AppContexts" ).EnumerateObject().ShouldBeEmpty();
            GitLog( folder ).ShouldContain( "Created by the configurator." );
            await Should.ThrowAsync<CKException>( () => editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version ) );

            // An AppContext and its first App: its Builder has CK.AppBuilder and the engine of CK.AppIdentity. The names
            // of the projects are the party (the domain is the global prefix), in the folder of the AppContext.
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            Log( s );
            var builder = Path.Combine( folder, "Front", "Front.Builder", "Front.Builder.csproj" );
            var builderText = File.ReadAllText( builder );
            builderText.ShouldContain( "<PackageReference Include=\"CK.AppBuilder\" Version=\"9.0.0\" />" );
            builderText.ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"1.0.0\" />" );
            builderText.ShouldContain( "<ProjectReference Include=\"..\\Front.App\\Front.App.csproj\" />" );
            File.ReadAllText( Path.Combine( folder, "Front", "Front.App", "Front.App.csproj" ) ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity\" Version=\"1.0.0\" />" );
            var host = File.ReadAllText( Path.Combine( folder, "Front", "Front.Host", "Front.Host.csproj" ) );
            host.ShouldContain( "<PackageReference Include=\"CK.AppHost\" Version=\"1.0.0\" />" );
            host.ShouldContain( "<ProjectReference Include=\"..\\Front.Builder\\Front.Builder.csproj\" ReferenceOutputAssembly=\"false\" Private=\"false\" />" );
            File.ReadAllText( Path.Combine( folder, "Front", "Front.Host", "Properties", "launchSettings.json" ) ).ShouldContain( "\"DOTNET_ENVIRONMENT\": \"Development\"" );
            var appContext = ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Front" );
            appContext.GetProperty( "RootPath" ).GetString().ShouldBe( "Front" );
            appContext.GetProperty( "App" ).EnumerateObject().ShouldBeEmpty();
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Front/Front.Host/Front.Host.csproj" ).ShouldBe( "/Front/" );
            s.Nodes.ShouldContain( n => n.Path == "AppContexts:Front:App" );
            // The Builder of the AppContext ("{RootPath}/{Name}.Builder"): its folder, in the state.
            var front = s.AppContexts.ShouldHaveSingleItem();
            front.Path.ShouldBe( "AppContexts:Front" );
            front.BuilderFolder.ShouldBe( Path.Combine( folder, "Front", "Front.Builder" ) );
            front.BuilderExists.ShouldBeTrue();

            // L10': the engines of the Builder follow the packages of the Apps, in the same edit as the App project.
            s = await editor.AddAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Other.Model" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            builderText = File.ReadAllText( builder );
            builderText.ShouldContain( "<PackageReference Include=\"CK.Other.Runtime\" Version=\"1.0.0\" />" );
            builderText.ShouldContain( "<PackageReference Include=\"CK.Other.Engine\" Version=\"1.0.0\" />" );
            s = await editor.RemoveAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Other.Model" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            builderText = File.ReadAllText( builder );
            builderText.ShouldNotContain( "CK.Other." );
            builderText.ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"1.0.0\" />" );

            // The structure is written at once: no unsaved edit.
            s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Front:App:CompileOption", "\"None\"", createPath: true );
            await Should.ThrowAsync<CKException>( () => editor.AddAppAsync( TestHelper.Monitor, "Front", "Jobs", ["CK.Sample.Model"] ) );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );

            // A second App: the single "App" becomes the first of the "Apps" (keyed by its name), the Builder references the
            // new App project and gets the engine that it lacks (CK.Sample.Engine: it has CK.AppIdentity.Engine).
            s = await editor.AddAppAsync( TestHelper.Monitor, "Front", "$Jobs", ["CK.Sample.Model"] );
            Log( s );
            var apps = ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Front" );
            apps.TryGetProperty( "App", out _ ).ShouldBeFalse();
            var items = apps.GetProperty( "Apps" ).EnumerateObject().ToList();
            items.Select( i => i.Name ).ShouldBe( ["$Front", "$Jobs"] );
            items[0].Value.TryGetProperty( "Name", out _ ).ShouldBeFalse();
            items[0].Value.GetProperty( "CompileOption" ).GetString().ShouldBe( "None" );
            items[1].Value.EnumerateObject().ShouldBeEmpty();
            builderText = File.ReadAllText( builder );
            builderText.ShouldContain( "<ProjectReference Include=\"..\\Jobs.App\\Jobs.App.csproj\" />" );
            builderText.ShouldContain( "<PackageReference Include=\"CK.Sample.Engine\" Version=\"1.0.0\" />" );
            // CK.Sample.Engine brings CK.AppIdentity.Engine: the smallest set.
            builderText.ShouldNotContain( "CK.AppIdentity.Engine" );
            // An engine that another engine brings is redundant: an information, not a warning.
            File.WriteAllText( builder, ProjectFileEditor.AddPackageReference( builderText, "CK.AppIdentity.Engine", "1.0.0" ) );
            s = await editor.GetStateAsync();
            s.Problems.ShouldContain( p => p.Path == "AppContexts:Front" && p.Severity == "Info"
                                           && p.Fix == EditorProblemData.SyncEnginesFix
                                           && p.Message.Contains( "brought by another engine: 'CK.AppIdentity.Engine'" )
                                           && !p.Message.Contains( "not required" ) );
            File.WriteAllText( builder, builderText );
            // An App of "Apps" is a row of the editor (its panel): its "Types" is written in its entry.
            s = await editor.GetStateAsync();
            s.Nodes.ShouldContain( n => n.Path == "AppContexts:Front:Apps:$Jobs" && n.Role == "App" );
            s.Apps.Select( a => a.AppPath ).ShouldBe( ["AppContexts:Front:Apps:$Front", "AppContexts:Front:Apps:$Jobs"], ignoreOrder: true );
            s = await editor.AddAppTypeAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Jobs", "Some.Type, Some.Assembly" );
            s.Nodes.Single( n => n.Path == "AppContexts:Front:Apps:$Jobs:Types" ).Value.ShouldBe( """[ "Some.Type, Some.Assembly" ]""" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.Exists( Path.Combine( folder, "Front", "Jobs.Host", "Jobs.Host.csproj" ) ).ShouldBeTrue();
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Front/Jobs.App/Jobs.App.csproj" ).ShouldBe( "/Front/" );
            await Should.ThrowAsync<CKException>( () => editor.AddAppAsync( TestHelper.Monitor, "Front", "Jobs", ["CK.AppIdentity"] ) );

            // Removing an App: a commit point first (the repository is dirty), then its projects leave.
            s = await editor.RemoveAppAsync( TestHelper.Monitor, "$Jobs" );
            Log( s );
            GitLog( folder ).ShouldContain( "Before removing the App '$Jobs' (the configurator)." );
            Directory.Exists( Path.Combine( folder, "Front", "Jobs.App" ) ).ShouldBeFalse();
            Directory.Exists( Path.Combine( folder, "Front", "Jobs.Host" ) ).ShouldBeFalse();
            File.ReadAllText( builder ).ShouldNotContain( "Jobs.App" );
            // The engine that only $Jobs required leaves; CK.AppIdentity.Engine comes back.
            File.ReadAllText( builder ).ShouldNotContain( "CK.Sample.Engine" );
            File.ReadAllText( builder ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"1.0.0\" />" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.SyncEnginesFix );

            // A Builder edited by hand: a warning on the AppContext, and its fix.
            File.WriteAllText( builder, ProjectFileEditor.AddPackageReference( File.ReadAllText( builder ), "CK.Other.Engine", "1.0.0" ) );
            s = await editor.GetStateAsync();
            Log( s );
            s.Problems.ShouldContain( p => p.Path == "AppContexts:Front" && p.Severity == "Warning"
                                           && p.Fix == EditorProblemData.SyncEnginesFix && p.FixArgument == "Front"
                                           && p.Message.Contains( "not required: 'CK.Other.Engine'" ) );
            s = await editor.SyncBuilderEnginesAsync( TestHelper.Monitor, null, "Front" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.SyncEnginesFix );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.ReadAllText( builder ).ShouldNotContain( "CK.Other.Engine" );
            File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ).ShouldNotContain( "Jobs" );
            ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Front" ).GetProperty( "Apps" ).EnumerateObject().Select( a => a.Name ).ShouldBe( ["$Front"] );
            // The single App of an AppContext is removed with it.
            await Should.ThrowAsync<CKException>( () => editor.RemoveAppAsync( TestHelper.Monitor, "$Front" ) );

            // Removing the AppContext: its folder, its entries in the .slnx and in the central configuration.
            s = await editor.RemoveAppContextAsync( TestHelper.Monitor, "Front" );
            Log( s );
            Directory.Exists( Path.Combine( folder, "Front" ) ).ShouldBeFalse();
            File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ).Replace( "\r\n", "\n" ).ShouldBe( SolutionFiles.Slnx().Replace( "\r\n", "\n" ) );
            ReadJson( folder ).GetProperty( "AppContexts" ).EnumerateObject().ShouldBeEmpty();
        }
        finally
        {
            await editor.CloseAsync();
        }
    }

    static void Log( EditorSnapshot s )
    {
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message}" );
    }

    static JsonElement ReadJson( string folder )
    {
        using var d = JsonDocument.Parse( File.ReadAllText( Path.Combine( folder, "ckonf.json" ) ),
                                          new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true } );
        return d.RootElement.Clone();
    }

    static string GitLog( string folder )
    {
        var info = new System.Diagnostics.ProcessStartInfo( "git", "log --format=%s" ) { WorkingDirectory = folder, RedirectStandardOutput = true, UseShellExecute = false };
        using var p = System.Diagnostics.Process.Start( info )!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output;
    }

    // The files of a git repository are read-only: they are made writable before the deletion. A file that was just
    // written may be held for a moment (an antivirus).
    static void DeleteRepository( string folder )
    {
        for( int attempt = 1; ; ++attempt )
        {
            try
            {
                foreach( var f in Directory.EnumerateFiles( folder, "*", SearchOption.AllDirectories ) ) File.SetAttributes( f, FileAttributes.Normal );
                Directory.Delete( folder, recursive: true );
                return;
            }
            catch( Exception ex ) when( attempt < 5 && ex is IOException or UnauthorizedAccessException )
            {
                TestHelper.Monitor.Warn( $"Retrying the deletion of '{folder}'.", ex );
                System.Threading.Thread.Sleep( 500 * attempt );
            }
        }
    }

    // A git identity for the commits of the test (restored after).
    static IDisposable GitIdentity()
    {
        string[] names = ["GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_COMMITTER_NAME", "GIT_COMMITTER_EMAIL"];
        var saved = names.Select( n => (n, Environment.GetEnvironmentVariable( n )) ).ToList();
        foreach( var n in names ) Environment.SetEnvironmentVariable( n, n.EndsWith( "EMAIL" ) ? "configurator-tests@example.com" : "Configurator Tests" );
        return Util.CreateDisposableAction( () => { foreach( var (n, v) in saved ) Environment.SetEnvironmentVariable( n, v ); } );
    }
}
