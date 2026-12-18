using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class CKliTests
{
    // The "data" of "ckli status --json" (CKli 0.62.0), in a stack and outside of any stack.
    const string _inStack = """
        {
          "stack": { "name": "CK", "isPublic": true, "workingFolder": "C:/Dev/CK/.PublicStack", "originUrl": "https://github.com/Owner/CK-Stack" },
          "world": "CK",
          "worldRepoCount": 3,
          "repos": [
            { "name": "Core/Basic/CK-Core", "path": "C:/Dev/CK/Core/Basic/CK-Core", "index": 0, "branch": "dev/stable" },
            { "name": "Sample/CK-Sample-Shop", "path": "C:/Dev/CK/Sample/CK-Sample-Shop", "index": 1, "branch": "stable" },
            { "name": "CK-Root", "path": "C:/Dev/CK/CK-Root", "index": 2, "branch": "stable" }
          ]
        }
        """;

    const string _outside = """
        {
          "stacks": [
            { "url": "https://github.com/Owner/CK-Stack", "isPrivate": false,
              "paths": [ { "path": "C:/Dev/CK", "isDuplicate": false }, { "path": "C:/Tests/DuplicateOf-CK", "isDuplicate": true } ] },
            { "url": "https://gitlab.com/Other/Secret-Stack", "isPrivate": true, "paths": [ { "path": "C:/Dev/Secret", "isDuplicate": false } ] }
          ]
        }
        """;

    static JsonObject Data( string json ) => JsonNode.Parse( json )!.AsObject();

    [Test]
    public void the_version_of_CKli_is_read()
    {
        CKli.ParseVersion( "CKli - 0.62.0 - 0.62.0/9071bc76e2c804b00ba71bd524bcf06b2bbb8b57/2026-12-05 11:03:23Z." ).ShouldBe( new Version( 0, 62, 0 ) );
        CKli.ParseVersion( "Something else" ).ShouldBeNull();
        (new Version( 0, 61, 9 ) < CKli.MinimalVersion).ShouldBeTrue();
    }

    [Test]
    public void the_status_outside_of_a_stack_lists_the_local_stacks()
    {
        var stacks = CKli.ParseStacks( Data( _outside ) ).ShouldNotBeNull();
        stacks.ShouldBe( [new CKliStack( "https://github.com/Owner/CK-Stack", false, Path.GetFullPath( "C:/Dev/CK" ) ),
                          new CKliStack( "https://gitlab.com/Other/Secret-Stack", true, Path.GetFullPath( "C:/Dev/Secret" ) )] );
        CKli.ParseWorld( Data( _outside ) ).ShouldBeNull();
        CKli.ParseStacks( Data( _inStack ) ).ShouldBeNull();
    }

    [Test]
    public void the_status_in_a_stack_gives_its_World()
    {
        var w = CKli.ParseWorld( Data( _inStack ) ).ShouldNotBeNull();
        w.StackName.ShouldBe( "CK" );
        w.StackPath.ShouldBe( Path.GetFullPath( "C:/Dev/CK" ) );
        w.World.ShouldBe( "CK" );
        w.Folders.ShouldBe( ["", "Core/Basic", "Sample"] );
        w.RepositoryNames.ShouldBe( ["CK-Core", "CK-Sample-Shop", "CK-Root"] );
        w.RepositoryUrlPrefix.ShouldBe( "https://github.com/Owner/" );
    }

    [TestCase( "Sample", "https://github.com/Owner/CK-Sample-Cart", "CK-Sample-Cart", "Sample" )]
    [TestCase( "", "https://github.com/Owner/CK-Cart.git", "CK-Cart", "" )]
    [TestCase( "Sample/Shops", "https://github.com/Owner/Cart/", "Cart", "Sample/Shops" )]
    [TestCase( "\\Core\\Basic\\", "https://github.com/Owner/CK-Cart", "CK-Cart", "Core/Basic" )]
    public void a_new_repository_is_checked_before_CKli_runs( string worldFolder, string url, string name, string folder )
    {
        var w = CKli.ParseWorld( Data( _inStack ) ).ShouldNotBeNull();
        CKli.CheckNewRepository( w, worldFolder, url, out var n ).ShouldBe( Path.GetFullPath( Path.Combine( "C:/Dev/CK", folder ) ) );
        n.ShouldBe( name );
    }

    [TestCase( "Other", "https://github.com/Owner/ck-sample-shop", "already has the repository 'Sample/CK-Sample-Shop'" )]
    [TestCase( "Sample/CK-Sample-Shop/Inner", "https://github.com/Owner/Cart", "is in the repository 'Sample/CK-Sample-Shop'" )]
    [TestCase( "CK-Root", "https://github.com/Owner/Cart", "is in the repository 'CK-Root'" )]
    [TestCase( "@net8/Sample", "https://github.com/Owner/Cart", "Long Term Support World" )]
    [TestCase( ".PublicStack", "https://github.com/Owner/Cart", "is hidden" )]
    [TestCase( "Sample/../Core", "https://github.com/Owner/Cart", "Invalid folder" )]
    [TestCase( "Sample", "not an url", "Invalid repository URL" )]
    [TestCase( "Sample", "https://github.com/Owner/", "has no repository name" )]
    [TestCase( "Sample", "https://github.com/Owner", "has no repository name" )]
    [TestCase( "Sample", "https://github.com/Owner/Other-Stack", "is the name of a Stack repository" )]
    [TestCase( "Sample", "https://github.com/Owner/Bad%20Name", "Invalid repository name" )]
    public void a_new_repository_that_CKli_would_refuse_is_refused_first( string worldFolder, string url, string message )
    {
        var w = CKli.ParseWorld( Data( _inStack ) ).ShouldNotBeNull();
        Should.Throw<CKException>( () => CKli.CheckNewRepository( w, worldFolder, url, out _ ) ).Message.ShouldContain( message );
    }

    [Test]
    public void the_local_stacks_and_the_World_are_read_by_CKli()
    {
        if( CKli.CheckVersion( out var version ) is { } problem ) Assert.Ignore( problem );
        TestHelper.Monitor.Info( $"CKli {version}." );
        // This repository is in a stack: it is a local one, and its World has this repository.
        var stacks = CKli.GetStacks();
        var stack = stacks.FirstOrDefault( s => Path.GetFullPath( TestHelper.TestProjectFolder ).StartsWith( s.Path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase ) ).ShouldNotBeNull();
        var world = CKli.GetWorld( stack.Path );
        world.StackPath.ShouldBe( stack.Path, StringCompareShould.IgnoreCase );
        world.RepositoryNames.ShouldContain( "CK-Configurator" );
        world.RepositoryUrlPrefix.ShouldNotBeNull();
    }

    [Test]
    public void the_configurator_commits_on_a_dev_branch_in_a_stack()
    {
        CKli.CanCommitOn( "dev/stable" ).ShouldBeTrue();
        CKli.CanCommitOn( "dev/explo/ucc" ).ShouldBeTrue();
        CKli.CanCommitOn( "fix/v1.2" ).ShouldBeTrue();
        CKli.CanCommitOn( "stable" ).ShouldBeFalse();
        CKli.CanCommitOn( "explo/ucc" ).ShouldBeFalse();
        // This repository is one of the World (it has the root branch "stable"). An independent solution created in a
        // stack (by "git init") is not: the test of the solution commits on its "master" (SolutionTests).
        ConfiguratorEditorService.IsWorldRepository( TestHelper.TestProjectFolder ).ShouldBeTrue();
        // This repository is in the CK stack.
        CKli.IsInStack( TestHelper.TestProjectFolder ).ShouldBeTrue();
        CKli.IsInStack( Path.GetTempPath() ).ShouldBeFalse();
    }

    [Test]
    public void the_ckonf_json_goes_in_the_slnx_of_CKli()
    {
        // The .slnx of a new repository of the CK stack ([InitOnly] $RepositoryName$.slnx).
        var text = SolutionFiles.AddSlnxFiles( TestHelper.Monitor, "<Solution>\n</Solution>", SolutionFiles.SolutionItemsFolder, ["ckonf.jsonc"] );
        text.ShouldBe( "<Solution>\n  <Folder Name=\"/Solution Items/\">\n    <File Path=\"ckonf.jsonc\" />\n  </Folder>\n</Solution>" );
        SolutionFiles.AddSlnxFiles( TestHelper.Monitor, text, SolutionFiles.SolutionItemsFolder, ["ckonf.jsonc"] ).ShouldBe( text );
        SolutionFiles.AddSlnxFiles( TestHelper.Monitor, text, SolutionFiles.SolutionItemsFolder, ["README.md"] )
            .ShouldBe( "<Solution>\n  <Folder Name=\"/Solution Items/\">\n    <File Path=\"ckonf.jsonc\" />\n    <File Path=\"README.md\" />\n  </Folder>\n</Solution>" );
        // The projects of the Apps are not packages, in a stack too (its Directory.Build.props is for packages).
        SolutionFiles.AppProject( [("CK.AppIdentity", "1.0.0")] ).ShouldContain( "<IsPackable>false</IsPackable>" );
        SolutionFiles.HostProject( "1.0.0", "..\\A.App\\A.App.csproj", "..\\A.Builder\\A.Builder.csproj" ).ShouldContain( "<IsPackable>false</IsPackable>" );
        SolutionFiles.BuilderProject( "1.0.0", [], ["..\\A.App\\A.App.csproj"] ).ShouldContain( "<IsPackable>false</IsPackable>" );
    }
}
