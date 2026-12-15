using CK.Configurator.Catalog;
using CK.Core;
using CK.Cris;
using CK.IO.Configurator;
using CK.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfiguratorCommandsTests
{
    // A local Stack whose explo/uc CI profile has the packages of FixturePackages (at the versions that this project
    // references); the local feed of the Stack (when it exists) has the ones that are not published yet.
    internal static string CreateStack()
    {
        var stack = Path.Combine( TestHelper.TestProjectFolder, "bin", "Stack" );
        var published = Path.Combine( stack, "Published" );
        Directory.CreateDirectory( Path.Combine( published, "explo", "uc" ) );
        File.WriteAllText( Path.Combine( published, "index.json" ), """
            { "Alive": { "explo/uc-ci": [ "2026.11.22-0.uc.0.ci.0" ] }, "Deprecated": { "explo/uc-ci": [ "2026.11.21-0.uc.0.ci.0" ] } }
            """ );
        var localFeed = FixturePackages.LocalFeed is string local ? $"{{ \"Name\": \"Local\", \"Url\": \"{local}\" }}," : "";
        File.WriteAllText( Path.Combine( published, "explo", "uc", "v2026.11.22-0.uc.0.ci.0.json" ), $$"""
            {
              "StackUrl": "https://github.com/signature-opensource/CK-Stack",
              "World": "CK",
              "Version": "2026.11.22-0.uc.0.ci.0",
              "IsDeprecated": false,
              "Repositories": [
                { "Url": "https://github.com/signature-opensource/CK-AppIdentity", "Id": "19avtIQaSUE",
                  "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.PartyClient" )}}" ] },
                { "Url": "https://github.com/signature-opensource/CK-AppIdentity-Transport", "Id": "rzheU9-ntBE",
                  "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.TransportLayer" )}}" ] },
                { "Url": "https://github.com/signature-opensource/CK-AspNet", "Id": "R-8R-4qqyVc",
                  "Packages": [ "{{FixturePackages.Pin( "CK.AppIdentity.HttpEndpoint" )}}" ] },
                { "Url": "https://github.com/signature-opensource/CK-Cris-Abstractions", "Id": "NuqgNBQFZL0",
                  "Packages": [ "{{FixturePackages.Pin( "CK.IO.DynamicConfiguration" )}}" ] },
                { "Url": "https://github.com/signature-opensource/CK-Globalization-Engine", "Id": "2fEdV71a5BA",
                  "Packages": [ "{{FixturePackages.Pin( "CK.Globalization.Abstractions" )}}" ] }
              ],
              "Feeds": [
                {{localFeed}}
                { "Name": "NuGet", "Url": "https://api.nuget.org/v3/index.json" },
                { "Name": "Signature-OpenSource", "Url": "https://pkgs.dev.azure.com/Signature-OpenSource/Feeds/_packaging/NetCore3/nuget/v3/index.json" }
              ]
            }
            """ );
        return stack;
    }

    static async Task<object?> ExecuteAsync<T>( System.IServiceProvider services, System.Action<T> configure ) where T : class, IAbstractCommand
    {
        var command = services.GetRequiredService<PocoDirectory>().Create( configure );
        var r = await services.GetRequiredService<RawCrisExecutor>().RawExecuteAsync( services, command );
        if( r.Result is ICrisResultError e ) Assert.Fail( $"{typeof( T ).Name} failed: {e.Errors.Select( m => m.Text ).Concatenate()}" );
        return r.Result;
    }

    [Test]
    public async Task the_catalog_service_is_configured_by_the_Configurator_singleton_Async()
    {
        // The service receives its configuration object: it never reads the configuration of the host.
        var cache = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" );
        await using var service = new ConfiguratorCatalogService( new ConfiguratorConfiguration { CacheRoot = cache } );
        service.Cache.Root.ShouldBe( Path.GetFullPath( cache ) );
        await using var development = new ConfiguratorCatalogService( new ConfiguratorConfiguration { AnalyzerProject = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj" } );
        development.Analyzer.ShouldNotBeNull().ProjectPath.ShouldNotBeNull().ShouldEndWith( "CK.Configurator.Catalog.Worker.csproj" );
        development.Cache.Root.ShouldBe( Path.GetFullPath( CK.Configurator.Catalog.CatalogCache.DefaultRoot ) );
    }

    [Test]
    public async Task an_editor_command_that_does_not_apply_is_a_standard_result_Async()
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Assemblies.Add( "CK.IO.Configurator" );
        configuration.FirstBinPath.Types.Add( typeof( RawCrisExecutor ),
                                              typeof( ConfiguratorCatalogService ),
                                              typeof( ConfiguratorEditorService ),
                                              typeof( ConfiguratorEditorHandlers ) );
        var config = new ConfigurationBuilder().AddInMemoryCollection( new Dictionary<string, string?>
        {
            ["Configurator:CacheRoot"] = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" )
        } ).Build();
        var startup = new SimpleServiceContainer();
        startup.Add( typeof( IConfiguration ), config );
        await using var auto = (await configuration.RunSuccessfullyAsync()).LoadMap().CreateAutomaticServices( configureServices: services =>
        {
            services.AddSingleton<IConfiguration>( config );
            services.AddScoped<IActivityMonitor>( s => TestHelper.Monitor );
        }, startupServices: startup );
        using var scope = auto.Services.CreateScope();
        var services = scope.ServiceProvider;

        // A solution is created in a new or empty folder: the editor refuses this one. The result is the state (no
        // solution is opened), not successful, with the reason: not an execution error.
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "NotEmpty" );
        Directory.CreateDirectory( folder );
        File.WriteAllText( Path.Combine( folder, "Something.txt" ), "" );
        var state = (IEditorState)(await ExecuteAsync<ICreateSolutionCommand>( services, c =>
        {
            c.Folder = folder;
            c.Domain = "Acme/Shop";
            c.World = CreateStack();
            c.Version = "2026.11.22-0.uc.0.ci.0";
        } ))!;
        state.Success.ShouldBeFalse();
        state.Folder.ShouldBeNull();
        state.UserMessages.Single().Text.ShouldContain( "is not empty" );
        Directory.EnumerateFileSystemEntries( folder ).Count().ShouldBe( 1 );

        // A command that applies is successful, without messages.
        state = (IEditorState)(await ExecuteAsync<IGetEditorStateQCommand>( services, c => { } ))!;
        state.Success.ShouldBeTrue();
        state.UserMessages.ShouldBeEmpty();
    }

    [Test]
    public async Task the_catalog_commands_Async()
    {
        var stack = CreateStack();
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( RawCrisExecutor ),
                                              typeof( ConfiguratorCatalogService ),
                                              typeof( ConfiguratorCatalogHandlers ),
                                              typeof( IOpenCatalogCommand ),
                                              typeof( IGetConfigurableTypesQCommand ),
                                              typeof( IGetClosureQCommand ),
                                              typeof( IGetCommandsQCommand ),
                                              typeof( IGetBranchesQCommand ),
                                              typeof( IGetProfilesQCommand ),
                                              typeof( IBranchInfo ),
                                              typeof( IProfileInfo ),
                                              typeof( IGetWorldsQCommand ),
                                              typeof( IGetPackageQCommand ),
                                              typeof( IPackageInfo ),
                                              typeof( IGetPackagesQCommand ),
                                              typeof( ICatalogPackageInfo ),
                                              typeof( IPackageDependencyInfo ),
                                              typeof( ICatalogInfo ),
                                              typeof( IConfigurableTypeInfo ),
                                              typeof( ILockInfo ),
                                              typeof( IPropertyLevelInfo ),
                                              typeof( ICommandInfo ) );
        // A development build: the workers reference the analyzer project (relative to the solution).
        var config = new ConfigurationBuilder().AddInMemoryCollection( new Dictionary<string, string?>
        {
            ["Configurator:CacheRoot"] = Path.Combine( TestHelper.TestProjectFolder, "bin", "Cache" ),
            ["Configurator:AnalyzerProject"] = "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj"
        } ).Build();
        // The host gives its configuration to its startup services: the generated code creates the "Configurator"
        // singleton (ConfiguratorConfiguration), sets its values and provides it to the catalog service.
        var startup = new SimpleServiceContainer();
        startup.Add( typeof( IConfiguration ), config );
        await using var auto = (await configuration.RunSuccessfullyAsync()).LoadMap().CreateAutomaticServices( configureServices: services =>
        {
            services.AddSingleton<IConfiguration>( config );
            services.AddScoped<IActivityMonitor>( s => TestHelper.Monitor );
        }, startupServices: startup );
        var catalogs = auto.Services.GetRequiredService<ConfiguratorCatalogService>();
        catalogs.Analyzer!.ProjectPath.ShouldBe( Path.GetFullPath( Path.Combine( TestHelper.SolutionFolder, "CK.Configurator.Catalog.Worker", "CK.Configurator.Catalog.Worker.csproj" ) ) );
        using var scope = auto.Services.CreateScope();
        var services = scope.ServiceProvider;

        // The local Stack has no LTS World: its default World only.
        var worlds = (IList<string>)(await ExecuteAsync<IGetWorldsQCommand>( services, c => c.World = stack ))!;
        worlds.ShouldBe( [Path.GetFullPath( stack )] );

        var branches = (IList<IBranchInfo>)(await ExecuteAsync<IGetBranchesQCommand>( services, c => c.World = stack ))!;
        var uc = branches.ShouldHaveSingleItem();
        uc.Name.ShouldBe( "explo/uc" );
        uc.Latest.Version.ShouldBe( "2026.11.22-0.uc.0.ci.0" );
        uc.Latest.Date.ShouldBe( "2026.11.22" );
        uc.Latest.IsCI.ShouldBeTrue();
        uc.Latest.HasFeeds.ShouldBeTrue();

        var profiles = (IList<IProfileInfo>)(await ExecuteAsync<IGetProfilesQCommand>( services, c =>
        {
            c.World = stack;
            c.Branch = "explo/uc";
            c.IncludeDeprecated = true;
        } ))!;
        // The deprecated profile is listed by the index. Its file is missing: it is listed without feeds (it can't be opened).
        profiles.Select( p => p.Version ).ShouldBe( ["2026.11.22-0.uc.0.ci.0", "2026.11.21-0.uc.0.ci.0"] );
        profiles[1].IsDeprecated.ShouldBeTrue();
        profiles[1].HasFeeds.ShouldBeFalse();

        void Source( ICommandCatalogSource s )
        {
            s.World = stack;
            s.Version = "2026.11.22-0.uc.0.ci.0";
        }

        var info = (ICatalogInfo)(await ExecuteAsync<IOpenCatalogCommand>( services, Source ))!;
        info.PackageCount.ShouldBe( 5 );

        var types = (IList<IConfigurableTypeInfo>)(await ExecuteAsync<IGetConfigurableTypesQCommand>( services, Source ))!;
        types.Count.ShouldBe( info.ConfigurableTypeCount );
        var http = types.Single( t => t.Name == "HttpEndpoint" );
        http.Kind.ShouldBe( "PartyFeature" );
        http.PackageId.ShouldBe( "CK.AppIdentity.HttpEndpoint" );
        http.PerDeployment.ShouldBe( ["Local:Urls"] );
        http.Summary.ShouldNotBeNullOrWhiteSpace();

        var package = (IPackageInfo)(await ExecuteAsync<IGetPackageQCommand>( services, c => { Source( c ); c.PackageId = "CK.AppIdentity.HttpEndpoint"; } ))!;
        package.Version.ShouldBe( FixturePackages.GetVersion( "CK.AppIdentity.HttpEndpoint" ) );
        package.Readme.ShouldNotBeNullOrWhiteSpace();
        types.Single( t => t.Name == "ForwardedHeaders" ).OptionOwners.ShouldBe( [http.TypeName] );
        // A feature driver has a configuration model: its schema is in the catalog (the forms of the editor).
        http.ConfigurationModel.ShouldBe( "CK.AppIdentity.HttpEndpointConfiguration" );
        http.ConfigurationSchema.ShouldNotBeNull().ShouldContain( "\"Urls\"" );
        // A configurable singleton is a configurable type without activation: "Globalization" is listed, with the
        // schema of its model.
        var globalization = types.Single( t => t.Name == "Globalization" );
        globalization.Kind.ShouldBe( "ConfigurableSingleton" );
        globalization.OptOut.ShouldBeFalse();
        globalization.ConfigurationSchema.ShouldNotBeNull().ShouldContain( "\"ActiveCultures\"" );

        var kept = (IList<string>)(await ExecuteAsync<IGetClosureQCommand>( services, c =>
        {
            Source( c );
            c.Roots.Add( "CK.AppIdentity.TransportLayer.TransportFeatureDriver" );
            c.Packages.Add( "CK.AppIdentity.TransportLayer" );
            // The transport requires the key management ([Requires<KeyManagementFeatureDriver>]).
            c.Packages.Add( "CK.AppIdentity.KeyManagement" );
            c.Packages.Add( "CK.AppIdentity.HttpEndpoint" );
        } ))!;
        kept.ShouldBe( ["CK.AppIdentity.KeyManagement.KeyManagementFeatureDriver", "CK.AppIdentity.TransportLayer.TransportFeatureDriver"] );

        var commands = (IList<ICommandInfo>)(await ExecuteAsync<IGetCommandsQCommand>( services, Source ))!;
        commands.Count.ShouldBe( info.CommandCount );
        commands.Select( c => c.PrimaryInterface ).ShouldContain( "CK.IO.DynamicConfiguration.IConfigurePropertyCommand" );
        commands.ShouldAllBe( c => c.Packages.Contains( "CK.IO.DynamicConfiguration" ) );
        commands.ShouldContain( c => c.Summary != null );

        var packages = (IList<ICatalogPackageInfo>)(await ExecuteAsync<IGetPackagesQCommand>( services, Source ))!;
        packages.Count.ShouldBe( info.PackageCount );
        var httpPackage = packages.Single( p => p.PackageId == "CK.AppIdentity.HttpEndpoint" );
        httpPackage.Version.ShouldBe( package.Version );
        httpPackage.HasReadme.ShouldBeTrue();
        httpPackage.Description.ShouldNotBeNullOrWhiteSpace();
        httpPackage.Dependencies.ShouldNotBeEmpty();
        httpPackage.ConfigurableTypes.ShouldContain( http.TypeName );
        packages.Single( p => p.PackageId == "CK.IO.DynamicConfiguration" ).Commands.Count.ShouldBe( commands.Count );

        // An unknown World or version is an error result, not an exception.
        var command = services.GetRequiredService<PocoDirectory>().Create<IOpenCatalogCommand>( c => { c.World = Path.Combine( stack, "Nope" ); c.Version = "2026.11.22-0.uc.0.ci.0"; } );
        (await services.GetRequiredService<RawCrisExecutor>().RawExecuteAsync( services, command )).Result.ShouldBeAssignableTo<ICrisResultError>();
        command = services.GetRequiredService<PocoDirectory>().Create<IOpenCatalogCommand>( c => { c.World = stack; c.Version = "2026.11.23-0.uc.0.ci.0"; } );
        (await services.GetRequiredService<RawCrisExecutor>().RawExecuteAsync( services, command )).Result.ShouldBeAssignableTo<ICrisResultError>();
    }
}
