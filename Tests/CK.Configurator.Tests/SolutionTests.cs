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
            Assembly = new AssemblyAnalysis { Name = id, Role = role, RequiredEngines = (requires ?? []).Select( r => new RequiredEngine( r, null ) ).ToList() }
        };

    // A catalog whose models require engines:
    // - CK.AppIdentity requires CK.AppIdentity.Engine (that depends on CK.Engine, brought by CK.AppBuilder).
    // - CK.Sample.Model (that depends on CK.AppIdentity) requires CK.Sample.Engine (that depends on CK.AppIdentity.Engine).
    // - CK.Other.Model requires CK.Other.Runtime, an engine that requires CK.Other.Engine (no dependency between them).
    // - CK.Db.Model requires CK.Db.Runtime, an engine that requires CK.Db.Engine (that depends on it) and depends on
    //   CK.Setupable.Runtime, an engine that requires CK.Setupable.Engine (the chain of CK.SqlServer.Setup.Model).
    // Its profile has CK.AppBuilder and CK.AppHost (they are not packages of the catalog) and one feed (an empty folder).
    // Another profile can produce other versions (the packages at packageVersion, CK.AppBuilder at appBuilderVersion)
    // and miss packages.
    static CatalogModel CreateCatalog( string feed,
                                       string version = _version,
                                       string packageVersion = "1.0.0",
                                       string appBuilderVersion = "9.0.0",
                                       params string[] without )
    {
        var profile = PublishedProfile.Parse( Encoding.UTF8.GetBytes( ProfileText( feed, version, packageVersion, appBuilderVersion, without ) ) ).ShouldNotBeNull();
        return CatalogModel.Create( TestHelper.Monitor, new CatalogSource( profile ), CatalogPackages() );
    }

    // The catalog of a profile with tombstones (see ProfileText): the tombstone is analyzed, it has no assembly.
    static CatalogModel CreateCatalogWithTombstones( string feed )
    {
        var profile = PublishedProfile.Parse( Encoding.UTF8.GetBytes( ProfileText( feed, _version, "1.0.0", "9.0.0", [], tombstones: true ) ) );
        var tombstone = new PackageAnalysis { PackageId = "CK.Retired.Model", Version = "1.0.0", Description = "Deprecated: CK.Sample.Model replaces it." };
        return CatalogModel.Create( TestHelper.Monitor, new CatalogSource( profile ), [.. CatalogPackages(), tombstone] );
    }

    // The catalog of a downstream World (Shop) aligned on CK: Shop produces CK.Sample.Model and CK.Sample.Engine (2.0.0), its
    // upstream CK profile produces the other packages (1.0.0) and CK.AppBuilder (9.0.0).
    static CatalogModel CreateDownstreamCatalog( string feed )
    {
        var ck = PublishedProfile.Parse( Encoding.UTF8.GetBytes( ProfileText( feed, "2026.12.18", "1.0.0", "9.0.0", ["CK.Sample.Model", "CK.Sample.Engine"] ) ) );
        var shop = PublishedProfile.Parse( Encoding.UTF8.GetBytes( $$"""
            {
              "StackUrl": "https://github.com/acme/Shop-Stack",
              "World": "Shop",
              "Version": "{{_version}}",
              "IsDeprecated": false,
              "Repositories": [
                { "Url": "https://github.com/acme/Shop-Sample", "Id": "19avtIQaSUE", "Packages": [ "CK.Sample.Model@2.0.0", "CK.Sample.Engine@2.0.0" ] }
              ],
              "Feeds": [ { "Name": "Local", "Url": {{JsonSerializer.Serialize( feed.Replace( '\\', '/' ) )}} } ],
              "Upstreams": [ { "StackUrl": "https://github.com/signature-opensource/CK-Stack", "World": "CK", "Version": "2026.12.18" } ]
            }
            """ ) );
        // The analyses of the packages of Shop are the ones of their version.
        var packages = CatalogPackages().Select( p => p.PackageId.StartsWith( "CK.Sample.", StringComparison.Ordinal )
                                                        ? new PackageAnalysis { PackageId = p.PackageId, Version = "2.0.0", Dependencies = p.Dependencies, Assembly = p.Assembly }
                                                        : p );
        return CatalogModel.Create( TestHelper.Monitor, new CatalogSource( new ProfileChain( shop, [ck] ) ), packages.ToList() );
    }

    // The packages of the catalog.
    static PackageAnalysis[] CatalogPackages() =>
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

    // The profile of a catalog: its packages (but the ones without) at packageVersion, and CK.AppBuilder. With tombstones:
    // CK.Retired.Model is produced as a tombstone and CK.Gone.Model was retired by a previous profile (in 0.5.0).
    static string ProfileText( string feed, string version, string packageVersion, string appBuilderVersion, string[] without, bool tombstones = false )
    {
        var produced = CatalogPackages().Where( p => !without.Contains( p.PackageId ) )
                                        .Select( p => $"\"{p.PackageId}@{packageVersion}\"" )
                                        .Append( $"\"CK.AppBuilder@{appBuilderVersion}\"" );
        if( tombstones ) produced = produced.Append( $"\"CK.Retired.Model@{packageVersion}\"" );
        var retired = tombstones
                        ? $", \"Tombstones\": [ \"CK.Retired.Model\" ], \"Retired\": [ \"CK.Gone.Model@0.5.0\", \"CK.Retired.Model@{packageVersion}\" ]"
                        : "";
        return $$"""
            {
              "StackUrl": "https://github.com/signature-opensource/CK-Stack",
              "World": "CK",
              "Version": "{{version}}",
              "IsDeprecated": false,
              "Repositories": [
                { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE", "Packages": [ {{string.Join( ", ", produced )}} ] }
              ],
              "Feeds": [ { "Name": "Local", "Url": {{JsonSerializer.Serialize( feed.Replace( '\\', '/' ) )}} } ]{{retired}}
            }
            """;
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
        text = SolutionFiles.AddSlnxProjects( TestHelper.Monitor, text, "/Front/", ["Front\\Front.Builder\\Front.Builder.csproj", "Front/Front.App/Front.App.csproj"] );
        text = SolutionFiles.AddSlnxProjects( TestHelper.Monitor, text, null, ["Tools/Tool.csproj"] );
        text = SolutionFiles.AddSlnxProjects( TestHelper.Monitor, text, "/Front/", ["Front/Front.Host/Front.Host.csproj", "Front/Front.App/Front.App.csproj"] );
        text.ShouldBe( """
            <Solution>
              <Folder Name="/Solution Items/">
                <File Path=".gitignore" />
                <File Path="ckonf.jsonc" />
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
        var removed = SolutionFiles.RemoveSlnxProjects( TestHelper.Monitor, text, ["Front/Front.App/Front.App.csproj", "Front/Front.Host/Front.Host.csproj"] );
        removed.ShouldNotContain( "Front.App" );
        removed.ShouldContain( "<Folder Name=\"/Front/\">" );
        removed = SolutionFiles.RemoveSlnxProjects( TestHelper.Monitor, removed, ["Front\\Front.Builder\\Front.Builder.csproj", "Tools/Tool.csproj"] );
        removed.ShouldBe( SolutionFiles.Slnx().Replace( "\r\n", "\n" ) );
    }

    [Test]
    public void the_ProjectReferences_of_a_project_are_edited_as_text()
    {
        var text = SolutionFiles.BuilderProject( "9.0.0", [("CK.Sample.Engine", "1.0.0")], ["..\\Front.App\\Front.App.csproj"] );
        ProjectFileEditor.GetPackageReferences( text ).ShouldBe( ["CK.AppBuilder", "CK.Sample.Engine"] );
        text = ProjectFileEditor.AddProjectReference( TestHelper.Monitor, text, "..\\Jobs.App\\Jobs.App.csproj" );
        ProjectFileEditor.AddProjectReference( TestHelper.Monitor, text, "../Jobs.App/Jobs.App.csproj" ).ShouldBe( text );
        ProjectFileEditor.GetProjectReferences( text ).ShouldBe( ["..\\Front.App\\Front.App.csproj", "..\\Jobs.App\\Jobs.App.csproj"] );
        text = ProjectFileEditor.RemoveProjectReference( TestHelper.Monitor, text, "../Front.App/Front.App.csproj" ).ShouldNotBeNull();
        text = ProjectFileEditor.RemoveProjectReference( TestHelper.Monitor, text, "..\\Jobs.App\\Jobs.App.csproj" ).ShouldNotBeNull();
        ProjectFileEditor.GetProjectReferences( text ).ShouldBeEmpty();
        text.ShouldNotContain( "The App projects" + Environment.NewLine + "  <ItemGroup>" + Environment.NewLine + "  </ItemGroup>" );
        ProjectFileEditor.RemoveProjectReference( TestHelper.Monitor, text, "..\\Jobs.App\\Jobs.App.csproj" ).ShouldBeNull();
        // A project without ProjectReference gets an ItemGroup.
        ProjectFileEditor.AddProjectReference( TestHelper.Monitor, text, "..\\A\\A.csproj" ).ShouldContain( "<ProjectReference Include=\"..\\A\\A.csproj\" />" );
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
            foreach( var f in new[] { "Shop.slnx", "ckonf.jsonc", "nuget.config", "global.json", "Directory.Build.props", ".gitignore" } )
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
            var frontProjects = front.Apps.ShouldHaveSingleItem();
            frontProjects.Path.ShouldBe( "AppContexts:Front:App" );
            frontProjects.AppProject.ShouldBe( Path.Combine( folder, "Front", "Front.App", "Front.App.csproj" ) );
            frontProjects.AppExists.ShouldBeTrue();
            frontProjects.HostProject.ShouldBe( Path.Combine( folder, "Front", "Front.Host", "Front.Host.csproj" ) );
            frontProjects.HostExists.ShouldBeTrue();

            // A client with its package, and the "HttpEndpoint" that it needs: one edit (one undo).
            var appFile = Path.Combine( folder, "Front", "Front.App", "Front.App.csproj" );
            const string local = "AppContexts:Front:App:AppIdentity:Local";
            s = await editor.AddClientAsync( TestHelper.Monitor, "AppContexts:Front:App", "App", ["CK.Sample.Model"], """{ "TypeScript": true }""", """{ "Urls": "http://localhost:5001" }""" );
            s.Nodes.ShouldContain( n => n.Path == $"{local}:PartyClient:App:TypeScript" );
            s.Nodes.Single( n => n.Path == $"{local}:HttpEndpoint:Urls" ).Value.ShouldBe( "\"http://localhost:5001\"" );
            s.Apps.Single().References.ShouldContain( "CK.Sample.Model" );
            // Its name is free, and the "HttpEndpoint" is kept.
            (await Should.ThrowAsync<CKException>( () => editor.AddClientAsync( TestHelper.Monitor, "AppContexts:Front:App", "app", [], "{}", null ) ))
                .Message.ShouldContain( "already has the client" );
            await Should.ThrowAsync<CKException>( () => editor.AddClientAsync( TestHelper.Monitor, "AppContexts:Front:App", "A:B", [], "{}", null ) );
            s = await editor.AddClientAsync( TestHelper.Monitor, "AppContexts:Front:App", "Admin", ["CK.Sample.Model"], "{}", """{ "Urls": "http://localhost:5002" }""" );
            s.Nodes.Single( n => n.Path == $"{local}:HttpEndpoint:Urls" ).Value.ShouldBe( "\"http://localhost:5001\"" );
            // An unknown package: nothing is written.
            await Should.ThrowAsync<CKException>( () => editor.AddClientAsync( TestHelper.Monitor, "AppContexts:Front:App", "Other", ["CK.Unknown"], "{}", null ) );
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.Nodes.ShouldNotContain( n => n.Path == $"{local}:PartyClient:Admin" || n.Path == $"{local}:PartyClient:Other" );
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.Nodes.ShouldNotContain( n => n.Path.StartsWith( $"{local}:" ) );
            s.IsDirty.ShouldBeFalse();
            File.ReadAllText( appFile ).ShouldNotContain( "CK.Sample.Model" );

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
            s = await editor.AddAppAsync( TestHelper.Monitor, "Front", "$Jobs", ["CK.Sample.Model"], acceptAllExchangeable: true );
            Log( s );
            ReadJson( folder ).GetProperty( "Defaults" ).GetProperty( "App" ).GetProperty( "AppIdentity" ).GetProperty( "Defaults" ).GetProperty( "CrisChannel" )
                              .GetProperty( "Frontier" ).GetProperty( "Types" )[0].GetString().ShouldBe( "AllExchangeable" );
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
            File.WriteAllText( builder, ProjectFileEditor.AddPackageReference( TestHelper.Monitor, builderText, "CK.AppIdentity.Engine", "1.0.0" ) );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            s.Problems.ShouldContain( p => p.Path == "AppContexts:Front" && p.Severity == "Info"
                                           && p.Fix == EditorProblemData.SyncEnginesFix
                                           && p.Message.Contains( "brought by another engine: 'CK.AppIdentity.Engine'" )
                                           && !p.Message.Contains( "not required" ) );
            File.WriteAllText( builder, builderText );
            // An App of "Apps" is a row of the editor (its panel): its "Types" is written in its entry.
            s = await editor.GetStateAsync( TestHelper.Monitor );
            s.Nodes.ShouldContain( n => n.Path == "AppContexts:Front:Apps:$Jobs" && n.Role == "App" );
            s.Apps.Select( a => a.AppPath ).ShouldBe( ["AppContexts:Front:Apps:$Front", "AppContexts:Front:Apps:$Jobs"], ignoreOrder: true );
            s = await editor.AddAppTypeAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Jobs", "Some.Type, Some.Assembly" );
            s.Nodes.Single( n => n.Path == "AppContexts:Front:Apps:$Jobs:Types" ).Value.ShouldBe( """[ "Some.Type, Some.Assembly" ]""" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.Exists( Path.Combine( folder, "Front", "Jobs.Host", "Jobs.Host.csproj" ) ).ShouldBeTrue();
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Front/Jobs.App/Jobs.App.csproj" ).ShouldBe( "/Front/" );
            await Should.ThrowAsync<CKException>( () => editor.AddAppAsync( TestHelper.Monitor, "Front", "Jobs", ["CK.AppIdentity"] ) );

            // Renaming an App of "Apps": its projects (folders and files), their references, its key and the values that
            // name its party. The documents must be saved (the client saves them first: "Save and rename"), the name must
            // be free. Its impact is computed with unsaved edits: on the documents of the editor, what the save writes.
            s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Front:Peer", "\"$Jobs\"", createPath: true );
            // A remote that is the App (its key is its party name) follows it; another party with the same name doesn't.
            s = await editor.AddRemoteAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Front", "Jobs" );
            s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Front:AppIdentity:Tenants:Paris:Remotes:Jobs:DomainName", "\"External\"", createPath: true );
            (await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Batch", false )).Error.ShouldBeNull();
            (await Should.ThrowAsync<CKException>( () => editor.RenameAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Batch", false ) ))
                .Message.ShouldContain( "unsaved" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            (await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Front", false )).Error.ShouldBe( "The App '$Front' already exists." );
            (await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Bad name", false )).Error.ShouldNotBeNull();
            // A build output is named after the project: it is deleted (a Builder would load the old assembly).
            var jobsBin = Path.Combine( folder, "Front", "Jobs.App", "bin", "Debug" );
            Directory.CreateDirectory( jobsBin );
            File.WriteAllText( Path.Combine( jobsBin, "Jobs.App.dll" ), "" );
            var impact = await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Batch", false );
            impact.Error.ShouldBeNull();
            impact.NewPath.ShouldBe( "AppContexts:Front:Apps:$Batch" );
            impact.Party.ShouldBe( "$Jobs" );
            impact.NewParty.ShouldBe( "$Batch" );
            impact.CanRenameFolder.ShouldBeFalse();
            impact.Changes.ShouldContain( c => c.Kind == "Move" && c.From == Path.Combine( folder, "Front", "Jobs.App" ) && c.To == Path.Combine( folder, "Front", "Batch.App" ) );
            impact.Changes.ShouldContain( c => c.Kind == "Move" && c.From == "Jobs.Host.csproj" && c.To == "Batch.Host.csproj" );
            impact.Changes.ShouldContain( c => c.Kind == "Delete" && c.From == Path.Combine( folder, "Front", "Jobs.App", "bin" ) );
            impact.Changes.ShouldContain( c => c.Kind == "Entry" && c.From == "ckonf.jsonc" && c.To == "\"$Jobs\" → \"$Batch\" (1)" );
            impact.Changes.ShouldContain( c => c.Kind == "Entry" && c.From == "ckonf.jsonc" && c.To == "AppContexts:Front:Apps:$Front:AppIdentity:Remotes:Jobs → Batch" );
            Directory.Exists( Path.Combine( folder, "Front", "Jobs.App" ) ).ShouldBeTrue( "The impact changes nothing." );
            s = await editor.RenameAsync( TestHelper.Monitor, "AppContexts:Front:Apps:$Jobs", "Batch", false );
            Log( s );
            GitLog( folder ).ShouldContain( "Before renaming 'AppContexts:Front:Apps:$Jobs' to 'Batch' (the configurator)." );
            Directory.Exists( Path.Combine( folder, "Front", "Jobs.App" ) ).ShouldBeFalse();
            File.Exists( Path.Combine( folder, "Front", "Batch.App", "Batch.App.csproj" ) ).ShouldBeTrue();
            Directory.Exists( Path.Combine( folder, "Front", "Batch.App", "bin" ) ).ShouldBeFalse();
            var batchHost = File.ReadAllText( Path.Combine( folder, "Front", "Batch.Host", "Batch.Host.csproj" ) );
            batchHost.ShouldContain( "<ProjectReference Include=\"..\\Batch.App\\Batch.App.csproj\" />" );
            batchHost.ShouldContain( "<ProjectReference Include=\"..\\Front.Builder\\Front.Builder.csproj\" ReferenceOutputAssembly=\"false\" Private=\"false\" />" );
            File.ReadAllText( builder ).ShouldContain( "<ProjectReference Include=\"..\\Batch.App\\Batch.App.csproj\" />" );
            File.ReadAllText( Path.Combine( folder, "Front", "Batch.Host", "Properties", "launchSettings.json" ) ).ShouldContain( "\"Batch.Host\": {" );
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Front/Batch.App/Batch.App.csproj" ).ShouldBe( "/Front/" );
            var renamed = ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Front" ).GetProperty( "Apps" );
            renamed.EnumerateObject().Select( a => a.Name ).ShouldBe( ["$Front", "$Batch"] );
            renamed.GetProperty( "$Batch" ).GetProperty( "Types" )[0].GetString().ShouldBe( "Some.Type, Some.Assembly" );
            renamed.GetProperty( "$Front" ).GetProperty( "Peer" ).GetString().ShouldBe( "$Batch" );
            var frontIdentity = renamed.GetProperty( "$Front" ).GetProperty( "AppIdentity" );
            frontIdentity.GetProperty( "Remotes" ).EnumerateObject().Select( r => r.Name ).ShouldBe( ["Batch"] );
            frontIdentity.GetProperty( "Tenants" ).GetProperty( "Paris" ).GetProperty( "Remotes" ).EnumerateObject().Select( r => r.Name ).ShouldBe( ["Jobs"] );
            s.Parties.Single( p => p.Party == "$Batch" ).RemotePaths.ShouldBe( ["AppContexts:Front:Apps:$Front:AppIdentity:Remotes:Batch"] );
            s.AppContexts.Single().Apps.Select( a => a.Path ).ShouldBe( ["AppContexts:Front:Apps:$Front", "AppContexts:Front:Apps:$Batch"] );
            s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Front:Peer" );
            s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Front:Apps:$Front:AppIdentity" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );

            // Removing an App: a commit point first (the repository is dirty), then its projects leave.
            s = await editor.RemoveAppAsync( TestHelper.Monitor, "$Batch" );
            Log( s );
            GitLog( folder ).ShouldContain( "Before removing the App '$Batch' (the configurator)." );
            Directory.Exists( Path.Combine( folder, "Front", "Batch.App" ) ).ShouldBeFalse();
            Directory.Exists( Path.Combine( folder, "Front", "Batch.Host" ) ).ShouldBeFalse();
            File.ReadAllText( builder ).ShouldNotContain( "Batch.App" );
            // The engine that only $Jobs required leaves; CK.AppIdentity.Engine comes back.
            File.ReadAllText( builder ).ShouldNotContain( "CK.Sample.Engine" );
            File.ReadAllText( builder ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"1.0.0\" />" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.SyncEnginesFix );

            // A Builder edited by hand: a warning on the AppContext, and its fix.
            File.WriteAllText( builder, ProjectFileEditor.AddPackageReference( TestHelper.Monitor, File.ReadAllText( builder ), "CK.Other.Engine", "1.0.0" ) );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            Log( s );
            s.Problems.ShouldContain( p => p.Path == "AppContexts:Front" && p.Severity == "Warning"
                                           && p.Fix == EditorProblemData.SyncEnginesFix && p.FixArgument == "Front"
                                           && p.Message.Contains( "not required: 'CK.Other.Engine'" ) );
            s = await editor.SyncBuilderEnginesAsync( TestHelper.Monitor, null, "Front" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.SyncEnginesFix );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.ReadAllText( builder ).ShouldNotContain( "CK.Other.Engine" );
            File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ).ShouldNotContain( "Batch" );
            ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Front" ).GetProperty( "Apps" ).EnumerateObject().Select( a => a.Name ).ShouldBe( ["$Front"] );
            // The single App of an AppContext is removed with it.
            await Should.ThrowAsync<CKException>( () => editor.RemoveAppAsync( TestHelper.Monitor, "$Front" ) );

            // Renaming an AppContext with its folder (its RootPath is its name): its Builder is renamed, the projects of
            // its Apps move with the folder. Its App is keyed by its party ("Apps"): no party is renamed.
            impact = await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Front", "Store", renameFolder: true );
            impact.Error.ShouldBeNull();
            impact.CanRenameFolder.ShouldBeTrue();
            impact.Party.ShouldBeNull();
            impact.NewPath.ShouldBe( "AppContexts:Store" );
            s = await editor.RenameAsync( TestHelper.Monitor, "AppContexts:Front", "Store", renameFolder: true );
            Log( s );
            Directory.Exists( Path.Combine( folder, "Front" ) ).ShouldBeFalse();
            File.ReadAllText( Path.Combine( folder, "Store", "Store.Builder", "Store.Builder.csproj" ) ).ShouldContain( "<ProjectReference Include=\"..\\Front.App\\Front.App.csproj\" />" );
            File.ReadAllText( Path.Combine( folder, "Store", "Front.Host", "Front.Host.csproj" ) )
                .ShouldContain( "<ProjectReference Include=\"..\\Store.Builder\\Store.Builder.csproj\" ReferenceOutputAssembly=\"false\" Private=\"false\" />" );
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Store/Store.Builder/Store.Builder.csproj" ).ShouldBe( "/Store/" );
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Store/Front.App/Front.App.csproj" ).ShouldBe( "/Store/" );
            ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Store" ).GetProperty( "RootPath" ).GetString().ShouldBe( "Store" );
            s.AppContexts.Single().Path.ShouldBe( "AppContexts:Store" );

            // The single App of an AppContext is named after it: renaming it renames the AppContext and the party.
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Back", ["CK.AppIdentity"] );
            s = await editor.SetValueAsync( TestHelper.Monitor, null, "AppContexts:Store:Apps:$Front:Peer", "\"$Back\"", createPath: true );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            impact = await editor.GetRenameImpactAsync( TestHelper.Monitor, "AppContexts:Back:App", "Office", renameFolder: true );
            impact.Error.ShouldBeNull();
            impact.NewPath.ShouldBe( "AppContexts:Office" );
            impact.Party.ShouldBe( "$Back" );
            s = await editor.RenameAsync( TestHelper.Monitor, "AppContexts:Back:App", "Office", renameFolder: true );
            Log( s );
            Directory.Exists( Path.Combine( folder, "Back" ) ).ShouldBeFalse();
            foreach( var p in new[] { "Office.Builder", "Office.App", "Office.Host" } )
            {
                File.Exists( Path.Combine( folder, "Office", p, p + ".csproj" ) ).ShouldBeTrue( p );
            }
            File.ReadAllText( Path.Combine( folder, "Office", "Office.Host", "Office.Host.csproj" ) ).ShouldContain( "<ProjectReference Include=\"..\\Office.App\\Office.App.csproj\" />" );
            ReadJson( folder ).GetProperty( "AppContexts" ).GetProperty( "Store" ).GetProperty( "Apps" ).GetProperty( "$Front" ).GetProperty( "Peer" ).GetString().ShouldBe( "$Office" );
            s.AppContexts.Select( c => c.Path ).ShouldBe( ["AppContexts:Store", "AppContexts:Office"] );
            s = await editor.RemovePropertyAsync( TestHelper.Monitor, null, "AppContexts:Store:Apps:$Front:Peer" );
            // The impact of a domain rename is computed with unsaved edits too; the rename needs them saved.
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Store", "Acme" )).Error.ShouldBeNull();
            (await Should.ThrowAsync<CKException>( () => editor.RenameDomainAsync( TestHelper.Monitor, "Acme/Store", "Acme" ) ))
                .Message.ShouldContain( "unsaved" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            s = await editor.RemoveAppContextAsync( TestHelper.Monitor, "Office" );

            // Renaming the domain: its "Domain" and "GlobalDomainPrefix". When the prefix of the projects changes (the
            // domain without the global prefix), the projects of the Apps move as an App rename moves them.
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Shop", "Acme/Shop" )).Error.ShouldBe( "The domain and its prefix are the current ones." );
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "acme/Shop", "acme/Shop" )).Error.ShouldBe( "A change of case is not a rename." );
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Shop.Web", null )).Error.ShouldNotBeNull();
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Store", "Acme/Shop" )).Error.ShouldNotBeNull();
            // A deployment under a domain path must not spell the new domain.
            var deployments = Path.Combine( folder, "Deployment" );
            Directory.CreateDirectory( Path.Combine( deployments, "Acme", "Store", "#Production" ) );
            (await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Store", "Acme" )).Error
                .ShouldBe( "The deployment 'Acme/Store/#Production' spells the domain 'Acme/Store': move or rename it first." );
            Directory.Delete( deployments, recursive: true );
            impact = await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Acme/Store", "Acme" );
            impact.Error.ShouldBeNull();
            impact.FullNameChanges.ShouldBe( 1 );
            impact.Changes.ShouldContain( c => c.Kind == "Move" && c.From == Path.Combine( folder, "Store", "Front.App" ) && c.To == Path.Combine( folder, "Store", "Store.Front.App" ) );
            impact.Changes.ShouldContain( c => c.Kind == "Entry" && c.From == "ckonf.jsonc" && c.To == "GlobalDomainPrefix: \"Acme/Shop\" → \"Acme\"" );
            s = await editor.RenameDomainAsync( TestHelper.Monitor, "Acme/Store", "Acme" );
            Log( s );
            GitLog( folder ).ShouldContain( "Before renaming the domain to 'Acme/Store' (the configurator)." );
            central = ReadJson( folder );
            central.GetProperty( "Domain" ).GetString().ShouldBe( "Acme/Store" );
            central.GetProperty( "GlobalDomainPrefix" ).GetString().ShouldBe( "Acme" );
            Directory.Exists( Path.Combine( folder, "Store", "Front.App" ) ).ShouldBeFalse();
            File.Exists( Path.Combine( folder, "Store", "Store.Front.App", "Store.Front.App.csproj" ) ).ShouldBeTrue();
            File.ReadAllText( Path.Combine( folder, "Store", "Store.Front.Host", "Store.Front.Host.csproj" ) ).ShouldContain( "<ProjectReference Include=\"..\\Store.Front.App\\Store.Front.App.csproj\" />" );
            File.ReadAllText( Path.Combine( folder, "Store", "Store.Builder", "Store.Builder.csproj" ) ).ShouldContain( "<ProjectReference Include=\"..\\Store.Front.App\\Store.Front.App.csproj\" />" );
            File.ReadAllText( Path.Combine( folder, "Store", "Store.Front.Host", "Properties", "launchSettings.json" ) ).ShouldContain( "\"Store.Front.Host\": {" );
            SolutionFiles.FindSlnxFolder( File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ), "Store/Store.Front.App/Store.Front.App.csproj" ).ShouldBe( "/Store/" );
            // The same prefix of the projects: nothing moves. Without a "GlobalDomainPrefix", the key is removed.
            impact = await editor.GetDomainRenameImpactAsync( TestHelper.Monitor, "Corp/Store", "Corp" );
            impact.Error.ShouldBeNull();
            impact.Changes.ShouldNotContain( c => c.Kind == "Move" );
            s = await editor.RenameDomainAsync( TestHelper.Monitor, "Acme/Shop", null );
            Log( s );
            ReadJson( folder ).TryGetProperty( "GlobalDomainPrefix", out _ ).ShouldBeFalse();
            File.Exists( Path.Combine( folder, "Store", "Acme.Shop.Front.Host", "Acme.Shop.Front.Host.csproj" ) ).ShouldBeTrue();
            s.AppContexts.Single().Apps.Single().HostProject.ShouldBe( Path.Combine( folder, "Store", "Acme.Shop.Front.Host", "Acme.Shop.Front.Host.csproj" ) );
            // A new "GlobalDomainPrefix" is written after the "Domain".
            s = await editor.RenameDomainAsync( TestHelper.Monitor, "Acme/Shop", "Acme" );
            File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ).ReplaceLineEndings( "\n" )
                .ShouldContain( "\"Domain\": \"Acme/Shop\",\n  \"GlobalDomainPrefix\": \"Acme\",\n" );
            File.Exists( Path.Combine( folder, "Store", "Shop.Front.Host", "Shop.Front.Host.csproj" ) ).ShouldBeTrue();

            // Removing the AppContext: its folder, its entries in the .slnx and in the central configuration.
            s = await editor.RemoveAppContextAsync( TestHelper.Monitor, "Store" );
            Log( s );
            Directory.Exists( Path.Combine( folder, "Store" ) ).ShouldBeFalse();
            File.ReadAllText( Path.Combine( folder, "Shop.slnx" ) ).Replace( "\r\n", "\n" ).ShouldBe( SolutionFiles.Slnx().Replace( "\r\n", "\n" ) );
            ReadJson( folder ).GetProperty( "AppContexts" ).EnumerateObject().ShouldBeEmpty();
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task the_engines_of_a_Builder_stay_as_they_are_while_a_set_of_its_Apps_is_not_computed_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "SetNotComputed" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        var stack = ConfiguratorCommandsTests.CreateStack();
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        // The worker of an older profile fails: its packages may also predate the [RequiredEngine] of their models (the
        // packages of CK/2026.12.4 don't declare CK.AppIdentity.Engine), what the catalog says of the engines is not reliable.
        catalogs.AddOpened( stack, _version, CreateCatalog( feed ), _ => (null, "The packages of this profile predate the sets of the Apps.") );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            var builder = Path.Combine( folder, "Front", "Front.Builder", "Front.Builder.csproj" );
            File.WriteAllText( builder, ProjectFileEditor.AddPackageReference( TestHelper.Monitor, File.ReadAllText( builder ), "CK.Other.Engine", "1.0.0" ) );
            var builderText = File.ReadAllText( builder );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            Log( s );
            s.Problems.ShouldContain( p => p.Path == "AppContexts:Front:App" && p.Message.Contains( "The set of the App '$Front' is not computed" ) );
            // No warning on the engines, and no fix.
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.SyncEnginesFix );
            (await Should.ThrowAsync<CKException>( () => editor.SyncBuilderEnginesAsync( TestHelper.Monitor, null, "Front" ) ))
                .Message.ShouldContain( "the set of the App '$Front' is not computed" );
            // An edit of the packages of an App leaves the engines of the Builder as they are.
            s = await editor.AddAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Other.Model" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.ReadAllText( Path.Combine( folder, "Front", "Front.App", "Front.App.csproj" ) ).ShouldContain( "CK.Other.Model" );
            File.ReadAllText( builder ).ShouldBe( builderText );
            s = await editor.RemoveAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Other.Model" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.ReadAllText( builder ).ShouldBe( builderText );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task a_tombstone_is_never_added_and_a_retired_package_is_an_error_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "TombstoneSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        var stack = ConfiguratorCommandsTests.CreateStack();
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, _version, CreateCatalogWithTombstones( feed ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version );
            // A tombstone can't be the package of a new App, nor be added to one.
            (await Should.ThrowAsync<CKException>( () => editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.Retired.Model"] ) ))
                .Message.ShouldContain( "tombstone" );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            (await Should.ThrowAsync<CKException>( () => editor.AddAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Retired.Model" ) ))
                .Message.ShouldContain( "tombstone" );
            (await Should.ThrowAsync<CKException>( () => editor.AddAppPackagesAsync( TestHelper.Monitor, null, "AppContexts:Front:App", ["CK.Sample.Model", "CK.Retired.Model"] ) ))
                .Message.ShouldContain( "tombstone" );
            (await editor.GetAppPackageCandidatesAsync( TestHelper.Monitor, "AppContexts:Front:App" )).ShouldNotContain( c => c.PackageId == "CK.Retired.Model" );

            // A project that references a retired package (the tombstone of the profile or a package retired before it)
            // is an error on its App, and its version is never aligned on the tombstone.
            const string app = "Front/Front.App/Front.App.csproj";
            var text = File.ReadAllText( Path.Combine( folder, app ) );
            text = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, text, "CK.Retired.Model", "0.9.0" );
            text = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, text, "CK.Gone.Model", "0.4.0" );
            File.WriteAllText( Path.Combine( folder, app ), text );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            Log( s );
            var retired = s.Problems.Where( p => p.Severity == "Error" && p.Message.Contains( "retired" ) ).ToList();
            retired.Select( p => p.Path ).ShouldBe( ["AppContexts:Front:App", "AppContexts:Front:App"] );
            retired.ShouldContain( p => p.Message.Contains( "CK.Retired.Model" ) && p.Message.Contains( "CK.Sample.Model replaces it" ) );
            retired.ShouldContain( p => p.Message.Contains( "CK.Gone.Model" ) && p.Message.Contains( "0.5.0" ) );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            // U5: the impact lists the retired references (never moved): the tombstone of the profile with what replaces
            // it (its catalog is opened), the package retired before it with the version of its tombstone.
            var impact = await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, _version );
            impact.Changes.ShouldNotContain( c => c.NewVersion != null && (c.PackageId == "CK.Retired.Model" || c.PackageId == "CK.Gone.Model") );
            var retiredModel = impact.Changes.Single( c => c.PackageId == "CK.Retired.Model" );
            retiredModel.RetiredSince.ShouldNotBeNull();
            retiredModel.RetiredReason.ShouldNotBeNull().ShouldContain( "CK.Sample.Model replaces it" );
            var gone = impact.Changes.Single( c => c.PackageId == "CK.Gone.Model" );
            gone.RetiredSince.ShouldBe( "0.5.0" );
            gone.RetiredReason.ShouldBeNull();
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task the_profile_of_a_solution_is_changed_and_its_versions_are_checked_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "ProfileSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        var stack = ConfiguratorCommandsTests.CreateStack();
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, _version, CreateCatalog( feed ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            const string app = "Front/Front.App/Front.App.csproj";
            const string builder = "Front/Front.Builder/Front.Builder.csproj";
            const string host = "Front/Front.Host/Front.Host.csproj";
            string Read( string project ) => File.ReadAllText( Path.Combine( folder, project ) );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );

            // P2: a package of the profile referenced with another version is a warning on its App, fixed by an
            // alignment of the project (one edit). A third-party package and a version that is not a version (an MSBuild
            // property) are not checked.
            File.WriteAllText( Path.Combine( folder, app ), Read( app ).Replace( "Include=\"CK.AppIdentity\" Version=\"1.0.0\"", "Include=\"CK.AppIdentity\" Version=\"0.9.0\"" ) );
            var hostText = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, Read( host ), "Third.Party", "2.0.0" );
            hostText = ProjectFileEditor.AddPackageReference( TestHelper.Monitor, hostText, "CK.Sample.Model", "$(SampleVersion)" );
            File.WriteAllText( Path.Combine( folder, host ), hostText );
            ProjectFileEditor.GetPackageVersions( hostText ).ShouldContain( ("Third.Party", "2.0.0") );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            Log( s );
            var problem = s.Problems.Single( p => p.Fix == EditorProblemData.AlignVersionsFix );
            problem.Path.ShouldBe( "AppContexts:Front:App" );
            problem.Severity.ShouldBe( "Warning" );
            problem.FixArgument.ShouldBe( app );
            problem.Message.ShouldContain( "CK.AppIdentity 0.9.0 (profile: 1.0.0)" );
            s = await editor.AlignPackageVersionsAsync( TestHelper.Monitor, null, app );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            s.Files.Single( f => f.Name == app ).IsDirty.ShouldBeTrue();
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.Problems.ShouldContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            s = await editor.RedoAsync( TestHelper.Monitor );
            await Should.ThrowAsync<CKException>( () => editor.AlignPackageVersionsAsync( TestHelper.Monitor, null, "Not/A.csproj" ) );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            Read( app ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity\" Version=\"1.0.0\" />" );

            // P1: another profile. Its impact changes nothing: the packages that it produces move to its versions, the
            // ones of the current profile that it doesn't produce are listed (CK.AppHost), the other ones are not touched.
            const string next = "2026.11.23-0.uc.0.ci.0";
            catalogs.AddOpened( stack, next, CreateCatalog( feed, next, "2.0.0", "9.1.0", "CK.AppHost" ) );
            (await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, "2026.11.24-0.uc.0.ci.0" )).Error.ShouldNotBeNull();
            var impact = await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, next );
            impact.Error.ShouldBeNull();
            impact.CurrentVersion.ShouldBe( _version );
            impact.Changes.ShouldBe( [new EditorProfileChange( builder, "CK.AppBuilder", "9.0.0", "9.1.0" ),
                                      new EditorProfileChange( builder, "CK.AppIdentity.Engine", "1.0.0", "2.0.0" ),
                                      new EditorProfileChange( app, "CK.AppIdentity", "1.0.0", "2.0.0" ),
                                      new EditorProfileChange( host, "CK.AppHost", "1.0.0", null )], ignoreOrder: true );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            s.CatalogVersion.ShouldBe( _version );
            s.IsDirty.ShouldBeFalse();

            // The change: "$configurator" and the projects, one edit.
            s = await editor.ChangeProfileAsync( TestHelper.Monitor, null, stack, next );
            Log( s );
            s.CatalogVersion.ShouldBe( next );
            s.Files.Where( f => f.IsDirty ).Select( f => f.Name ).ShouldBe( [app, builder], ignoreOrder: true );
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.CatalogVersion.ShouldBe( _version );
            s.IsDirty.ShouldBeFalse();
            s = await editor.RedoAsync( TestHelper.Monitor );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            var configurator = ReadJson( folder ).GetProperty( "$configurator" );
            configurator.GetProperty( "World" ).GetString().ShouldBe( stack );
            configurator.GetProperty( "Version" ).GetString().ShouldBe( next );
            Read( app ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity\" Version=\"2.0.0\" />" );
            Read( builder ).ShouldContain( "<PackageReference Include=\"CK.AppBuilder\" Version=\"9.1.0\" />" );
            Read( builder ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"2.0.0\" />" );
            Read( host ).ShouldBe( hostText, "CK.AppHost is not in the new profile, the other packages are not anchored by a profile." );

            // A current profile that can't be read: the packages that the new one doesn't produce are unknown, the change
            // is possible.
            s = await editor.SetCatalogSourceAsync( TestHelper.Monitor, null, stack, "2026.11.20-0.uc.0.ci.0" );
            impact = await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, _version );
            impact.CurrentVersion.ShouldBeNull();
            impact.Changes.ShouldNotContain( c => c.NewVersion == null );
            impact.Changes.ShouldContain( new EditorProfileChange( app, "CK.AppIdentity", "2.0.0", "1.0.0" ) );
            s = await editor.ChangeProfileAsync( TestHelper.Monitor, null, stack, _version );
            s.CatalogVersion.ShouldBe( _version );
            s.Files.Single( f => f.Name == app ).IsDirty.ShouldBeTrue();

            // UP11: a solution that names no profile ("Use the profile {version}"): the packages of the profile move to
            // its versions, the other ones are not touched, the "$configurator" is written. One edit.
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            var centralFile = Path.Combine( folder, "ckonf.jsonc" );
            var centralText = File.ReadAllText( centralFile );
            var withoutProfile = System.Text.RegularExpressions.Regex.Replace( centralText, @"""\$configurator""\s*:\s*\{[^}]*\}\s*,?", "" );
            withoutProfile.ShouldNotBe( centralText );
            File.WriteAllText( centralFile, withoutProfile );
            File.WriteAllText( Path.Combine( folder, app ), Read( app ).Replace( "Include=\"CK.AppIdentity\" Version=\"1.0.0\"", "Include=\"CK.AppIdentity\" Version=\"0.9.0\"" ) );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            s.CatalogVersion.ShouldBeNull();
            impact = await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, next );
            impact.Error.ShouldBeNull();
            impact.CurrentVersion.ShouldBeNull();
            impact.Changes.ShouldNotContain( c => c.NewVersion == null );
            impact.Changes.ShouldContain( new EditorProfileChange( app, "CK.AppIdentity", "0.9.0", "2.0.0" ) );
            s = await editor.ChangeProfileAsync( TestHelper.Monitor, null, stack, next );
            s.CatalogVersion.ShouldBe( next );
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.CatalogVersion.ShouldBeNull();
            s.IsDirty.ShouldBeFalse();
            s = await editor.RedoAsync( TestHelper.Monitor );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            ReadJson( folder ).GetProperty( "$configurator" ).GetProperty( "Version" ).GetString().ShouldBe( next );
            Read( app ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity\" Version=\"2.0.0\" />" );
            Read( host ).ShouldContain( "Include=\"Third.Party\" Version=\"2.0.0\"" );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task a_newer_profile_of_the_World_is_offered_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "UpgradedSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        // A World that published a regular profile and a later CI one.
        var stack = Path.Combine( root, "Stack" );
        var published = Path.Combine( stack, "Published" );
        Directory.CreateDirectory( published );
        File.WriteAllText( Path.Combine( published, "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.4" ], "(stable-ci)": [ "2026.12.6--ci.0" ] } }""" );
        File.WriteAllText( Path.Combine( published, "v2026.12.4.json" ), ProfileText( feed, "2026.12.4", "1.0.0", "9.0.0", [] ) );
        File.WriteAllText( Path.Combine( published, "v2026.12.6--ci.0.json" ), ProfileText( feed, "2026.12.6--ci.0", "1.5.0", "9.0.0", [] ) );
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, "2026.12.4", CreateCatalog( feed, "2026.12.4" ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, "2026.12.4" );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            // The choices: the profiles of the branch, regular and CI, the latest first. A CI profile is never offered to a
            // solution on a regular one.
            var choices = (await editor.GetSolutionProfilesAsync( TestHelper.Monitor )).ShouldNotBeNull();
            choices.World.ShouldBe( stack );
            choices.Profiles.Select( p => p.Version.ToString() ).ShouldBe( ["2026.12.6--ci.0", "2026.12.4"] );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.ChangeProfileFix );

            // The World publishes a regular profile: once the solution is read again, it is offered (an Info on
            // "$configurator" whose fix opens the "Upgrade the profile" dialog on it).
            File.WriteAllText( Path.Combine( published, "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.8", "2026.12.4" ], "(stable-ci)": [ "2026.12.6--ci.0" ] } }""" );
            File.WriteAllText( Path.Combine( published, "v2026.12.8.json" ), ProfileText( feed, "2026.12.8", "2.0.0", "9.1.0", [] ) );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            Log( s );
            var problem = s.Problems.Single( p => p.Fix == EditorProblemData.ChangeProfileFix );
            problem.Path.ShouldBe( "$configurator" );
            problem.Severity.ShouldBe( "Info" );
            problem.FixArgument.ShouldBe( "2026.12.8" );

            // Once upgraded, nothing newer is offered.
            catalogs.AddOpened( stack, "2026.12.8", CreateCatalog( feed, "2026.12.8", "2.0.0", "9.1.0" ) );
            s = await editor.ChangeProfileAsync( TestHelper.Monitor, null, stack, "2026.12.8" );
            s.CatalogVersion.ShouldBe( "2026.12.8" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.ChangeProfileFix );

            // B1: the profiles of another branch of the World are listed on demand. B3: a newer profile of another branch
            // is never offered (the solution follows the branch of its profile).
            File.WriteAllText( Path.Combine( published, "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.8", "2026.12.4" ], "(stable-ci)": [ "2026.12.6--ci.0" ], "explo/next": [ "2026.12.10-0.next" ] } }""" );
            Directory.CreateDirectory( Path.Combine( published, "explo", "next" ) );
            File.WriteAllText( Path.Combine( published, "explo", "next", "v2026.12.10-0.next.json" ), ProfileText( feed, "2026.12.10-0.next", "3.0.0-0.next", "9.2.0-0.next", [] ) );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            s.CatalogVersion.ShouldBe( "2026.12.8" );
            s.Problems.Where( p => p.Fix == EditorProblemData.ChangeProfileFix ).Select( p => p.Message ).ShouldBeEmpty();
            var explo = (await editor.GetSolutionProfilesAsync( TestHelper.Monitor, "explo/next" )).ShouldNotBeNull();
            explo.Profiles.Select( p => p.Version.ToString() ).ShouldBe( ["2026.12.10-0.next"] );
            CatalogSources.ToBranchName( explo.Profiles[0].Version.BranchName ).ShouldBe( "explo/next" );
            CatalogSources.ToBranchName( choices.Profiles[0].Version.BranchName ).ShouldBe( "stable" );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task the_profile_of_a_solution_is_the_one_of_the_versions_of_its_projects_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "VersionedSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        // A World that published two profiles: 2026.12.8 has new versions of every package.
        var stack = Path.Combine( root, "Stack" );
        Directory.CreateDirectory( Path.Combine( stack, "Published" ) );
        File.WriteAllText( Path.Combine( stack, "Published", "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.8", "2026.12.4" ] } }""" );
        File.WriteAllText( Path.Combine( stack, "Published", "v2026.12.4.json" ), ProfileText( feed, "2026.12.4", "1.0.0", "9.0.0", [] ) );
        File.WriteAllText( Path.Combine( stack, "Published", "v2026.12.8.json" ), ProfileText( feed, "2026.12.8", "2.0.0", "9.1.0", [] ) );
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, "2026.12.4", CreateCatalog( feed, "2026.12.4" ) );
        catalogs.AddOpened( stack, "2026.12.8", CreateCatalog( feed, "2026.12.8", "2.0.0", "9.1.0" ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, "2026.12.4" );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            s.CatalogVersion.ShouldBe( "2026.12.4" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.UseProfileFix );
            const string app = "Front/Front.App/Front.App.csproj";
            string[] projects = [app, "Front/Front.Builder/Front.Builder.csproj", "Front/Front.Host/Front.Host.csproj"];
            void SetVersions( string from, string to, string fromBuilder, string toBuilder )
            {
                foreach( var p in projects )
                {
                    var file = Path.Combine( folder, p );
                    File.WriteAllText( file, File.ReadAllText( file ).Replace( $"Version=\"{from}\"", $"Version=\"{to}\"" )
                                                                     .Replace( $"Version=\"{fromBuilder}\"", $"Version=\"{toBuilder}\"" ) );
                }
            }

            // The versions moved (a build, a "ckli deps update"): the profile is the one of the versions, the documents are
            // checked against its catalog, and a warning offers to name it. Opening the solution writes nothing.
            SetVersions( "1.0.0", "2.0.0", "9.0.0", "9.1.0" );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            Log( s );
            s.CatalogVersion.ShouldBe( "2026.12.8" );
            s.Catalog.ShouldNotBeNull().Source.Profile.Version.ToString().ShouldBe( "2026.12.8" );
            var problem = s.Problems.Single( p => p.Fix == EditorProblemData.UseProfileFix );
            problem.Path.ShouldBe( "$configurator" );
            problem.Severity.ShouldBe( "Warning" );
            problem.FixArgument.ShouldBe( "2026.12.8" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            s.IsDirty.ShouldBeFalse();
            ReadJson( folder ).GetProperty( "$configurator" ).GetProperty( "Version" ).GetString().ShouldBe( "2026.12.4" );

            // The fix names it (one edit).
            s = await editor.SetCatalogSourceAsync( TestHelper.Monitor, null, stack, problem.FixArgument! );
            s.CatalogVersion.ShouldBe( "2026.12.8" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.UseProfileFix );
            s = await editor.UndoAsync( TestHelper.Monitor );
            s.Problems.ShouldContain( p => p.Fix == EditorProblemData.UseProfileFix );
            s = await editor.RedoAsync( TestHelper.Monitor );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            ReadJson( folder ).GetProperty( "$configurator" ).GetProperty( "Version" ).GetString().ShouldBe( "2026.12.8" );

            // No profile carries the versions: the named one stays, the versions that differ from it are the warnings.
            SetVersions( "2.0.0", "3.0.0", "9.1.0", "9.1.0" );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            s.CatalogVersion.ShouldBe( "2026.12.8" );
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.UseProfileFix );
            s.Problems.ShouldContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            SetVersions( "3.0.0", "1.0.0", "9.1.0", "9.0.0" );

            // A named profile that can't be read: the one of the versions is used.
            s = await editor.SetCatalogSourceAsync( TestHelper.Monitor, null, stack, "2026.12.1" );
            s.CatalogVersion.ShouldBe( "2026.12.4" );
            s.Problems.Single( p => p.Fix == EditorProblemData.UseProfileFix ).FixArgument.ShouldBe( "2026.12.4" );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task between_two_publications_the_profile_is_the_local_build_of_the_World_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "LocalProfileSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        // A clone of a Stack (its World is the local folder of its Stack repository) and a solution in it.
        var stack = Path.Combine( root, ".PublicStack" );
        var folder = Path.Combine( root, "Shop" );
        Directory.CreateDirectory( Path.Combine( stack, "Published" ) );
        File.WriteAllText( Path.Combine( stack, "Published", "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.4" ] } }""" );
        File.WriteAllText( Path.Combine( stack, "Published", "v2026.12.4.json" ), ProfileText( feed, "2026.12.4", "1.0.0", "9.0.0", [] ) );
        var localProfile = Path.Combine( stack, "$Local", "LocalProfile.json" );
        Directory.CreateDirectory( Path.GetDirectoryName( localProfile )! );
        const string firstBuild = "2026.12.11-0.local.0.ci.0";
        const string secondBuild = "2026.12.11-0.local.0.ci.1";
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, "2026.12.4", CreateCatalog( feed, "2026.12.4" ) );
        catalogs.AddOpened( stack, firstBuild, CreateCatalog( feed, firstBuild, "2.0.0", "9.1.0" ) );
        catalogs.AddOpened( stack, secondBuild, CreateCatalog( feed, secondBuild, "2.0.0", "9.1.0" ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, "2026.12.4" );
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            s.CatalogVersion.ShouldBe( "2026.12.4" );
            s.CatalogIsLocal.ShouldBeFalse();
            string[] projects = ["Front/Front.App/Front.App.csproj", "Front/Front.Builder/Front.Builder.csproj", "Front/Front.Host/Front.Host.csproj"];
            foreach( var p in projects )
            {
                var file = Path.Combine( folder, p );
                File.WriteAllText( file, File.ReadAllText( file ).Replace( "Version=\"1.0.0\"", "Version=\"2.0.0\"" ).Replace( "Version=\"9.0.0\"", "Version=\"9.1.0\"" ) );
            }

            // CKli built the World with new versions: no published profile carries them, the local build does. The
            // catalog is the one of the local build, a warning says so without a fix: a local profile is never named.
            File.WriteAllText( localProfile, ProfileText( feed, firstBuild, "2.0.0", "9.1.0", [] ) );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            Log( s );
            s.CatalogVersion.ShouldBe( firstBuild );
            s.CatalogIsLocal.ShouldBeTrue();
            s.Catalog.ShouldNotBeNull().Source.Profile.Version.ToString().ShouldBe( firstBuild );
            var warning = s.Problems.Single( p => p.Path == "$configurator" );
            warning.Severity.ShouldBe( "Warning" );
            warning.Message.ShouldContain( "local build" );
            warning.Fix.ShouldBeNull();
            s.Problems.ShouldNotContain( p => p.Fix == EditorProblemData.AlignVersionsFix );
            (await Should.ThrowAsync<CKException>( () => editor.SetCatalogSourceAsync( TestHelper.Monitor, null, stack, firstBuild ) ))
                .Message.ShouldContain( "never named" );
            // UP13: nor by a change of profile.
            (await editor.GetProfileChangeImpactAsync( TestHelper.Monitor, stack, firstBuild )).Error.ShouldNotBeNull().ShouldContain( "never named" );
            (await Should.ThrowAsync<CKException>( () => editor.ChangeProfileAsync( TestHelper.Monitor, null, stack, firstBuild ) ))
                .Message.ShouldContain( "never named" );

            // Another build: the local profile is read again at each action, even when the projects didn't change.
            File.WriteAllText( localProfile, ProfileText( feed, secondBuild, "2.0.0", "9.1.0", [] ) );
            s = await editor.GetStateAsync( TestHelper.Monitor );
            s.CatalogVersion.ShouldBe( secondBuild );
            s.CatalogIsLocal.ShouldBeTrue();

            // The World published a profile that carries them: it comes first (a reload resolves the profile again).
            File.WriteAllText( Path.Combine( stack, "Published", "index.json" ), """{ "Alive": { "(stable)": [ "2026.12.12", "2026.12.4" ] } }""" );
            File.WriteAllText( Path.Combine( stack, "Published", "v2026.12.12.json" ), ProfileText( feed, "2026.12.12", "2.0.0", "9.1.0", [] ) );
            catalogs.AddOpened( stack, "2026.12.12", CreateCatalog( feed, "2026.12.12", "2.0.0", "9.1.0" ) );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            s.CatalogVersion.ShouldBe( "2026.12.12" );
            s.CatalogIsLocal.ShouldBeFalse();
            s.Problems.Single( p => p.Path == "$configurator" ).Fix.ShouldBe( EditorProblemData.UseProfileFix );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    [Test]
    public async Task the_packages_of_an_upstream_World_have_the_versions_of_its_profile_Async()
    {
        var root = Path.GetFullPath( Path.Combine( TestHelper.TestProjectFolder, "bin", "DownstreamSolution" ) );
        if( Directory.Exists( root ) ) DeleteRepository( root );
        var feed = Path.Combine( root, "Feed" );
        Directory.CreateDirectory( feed );
        var folder = Path.Combine( root, "Shop" );
        var stack = ConfiguratorCommandsTests.CreateStack();
        using var identity = GitIdentity();
        await using var catalogs = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ) } );
        catalogs.AddOpened( stack, _version, CreateDownstreamCatalog( feed ) );
        var editor = new ConfiguratorEditorService( catalogs );
        try
        {
            var s = await editor.CreateSolutionAsync( TestHelper.Monitor, folder, "Acme/Shop", null, stack, _version );
            // The packages of CK (the App, the engine, CK.AppBuilder, CK.AppHost) have the versions of the upstream profile.
            s = await editor.AddAppContextAsync( TestHelper.Monitor, "Front", ["CK.AppIdentity"] );
            Log( s );
            var builder = Path.Combine( folder, "Front", "Front.Builder", "Front.Builder.csproj" );
            var app = Path.Combine( folder, "Front", "Front.App", "Front.App.csproj" );
            var builderText = File.ReadAllText( builder );
            builderText.ShouldContain( "<PackageReference Include=\"CK.AppBuilder\" Version=\"9.0.0\" />" );
            builderText.ShouldContain( "<PackageReference Include=\"CK.AppIdentity.Engine\" Version=\"1.0.0\" />" );
            File.ReadAllText( app ).ShouldContain( "<PackageReference Include=\"CK.AppIdentity\" Version=\"1.0.0\" />" );
            var host = Path.Combine( folder, "Front", "Front.Host", "Front.Host.csproj" );
            File.ReadAllText( host ).ShouldContain( "<PackageReference Include=\"CK.AppHost\" Version=\"1.0.0\" />" );

            // A package of Shop and its engine have the versions of its profile.
            s = await editor.AddAppPackageAsync( TestHelper.Monitor, null, "AppContexts:Front:App", "CK.Sample.Model" );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            Log( s );
            File.ReadAllText( app ).ShouldContain( "<PackageReference Include=\"CK.Sample.Model\" Version=\"2.0.0\" />" );
            File.ReadAllText( builder ).ShouldContain( "<PackageReference Include=\"CK.Sample.Engine\" Version=\"2.0.0\" />" );
            s.Problems.ShouldNotContain( p => p.Severity == "Error" || p.Severity == "Warning" );

            // A reference to a package of CK in another version is checked against the upstream profile.
            File.WriteAllText( host, ProjectFileEditor.SetPackageVersion( TestHelper.Monitor, File.ReadAllText( host ), "CK.AppHost", "0.9.0" ).ShouldNotBeNull() );
            s = await editor.ReloadAsync( TestHelper.Monitor, null );
            Log( s );
            s.Problems.ShouldContain( p => p.Severity == "Warning" && p.Fix == EditorProblemData.AlignVersionsFix
                                           && p.Message.Contains( "CK.AppHost 0.9.0 (profile: 1.0.0)" ) );
            s = await editor.AlignPackageVersionsAsync( TestHelper.Monitor, null, null );
            s = await editor.SaveAsync( TestHelper.Monitor, null, overwrite: false );
            File.ReadAllText( host ).ShouldContain( "<PackageReference Include=\"CK.AppHost\" Version=\"1.0.0\" />" );
        }
        finally
        {
            await editor.CloseAsync( TestHelper.Monitor );
        }
    }

    static void Log( EditorSnapshot s )
    {
        foreach( var p in s.Problems ) TestHelper.Monitor.Info( $"{p.Severity} {p.Path}: {p.Message}" );
    }

    static JsonElement ReadJson( string folder )
    {
        using var d = JsonDocument.Parse( File.ReadAllText( Path.Combine( folder, "ckonf.jsonc" ) ),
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
