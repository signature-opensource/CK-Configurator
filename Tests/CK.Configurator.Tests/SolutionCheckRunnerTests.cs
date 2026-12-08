using CK.Core;
using CK.Testing;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.Configurator.Tests;

[TestFixture]
public class SolutionCheckRunnerTests
{
    static string CreateBuilder( string name, string? assets )
    {
        var folder = Path.Combine( TestHelper.TestProjectFolder, "bin", "CheckRunner", name );
        if( Directory.Exists( folder ) ) Directory.Delete( folder, recursive: true );
        Directory.CreateDirectory( Path.Combine( folder, "obj" ) );
        if( assets != null ) File.WriteAllText( Path.Combine( folder, "obj", "project.assets.json" ), assets );
        return folder;
    }

    [Test]
    public void a_builder_is_checked_only_when_its_CK_AppBuilder_has_the_check()
    {
        SolutionCheckRunner.FindAppBuilderSupport( CreateBuilder( "not-restored", null ) ).ShouldNotBeNull().ShouldContain( "is not restored" );
        SolutionCheckRunner.FindAppBuilderSupport( CreateBuilder( "no-reference", """{ "libraries": {}, "packageFolders": {} }""" ) )
                           .ShouldBe( "The builder doesn't reference CK.AppBuilder." );
        // A project reference is the current source.
        SolutionCheckRunner.FindAppBuilderSupport( CreateBuilder( "project", """{ "libraries": { "CK.AppBuilder/1.0.0": { "type": "project", "path": "../x.csproj" } }, "packageFolders": {} }""" ) )
                           .ShouldBeNull();
        // A package whose assembly has no CKomposableAppBuilder.CheckArgument (this test assembly stands for it).
        var packages = Path.Combine( TestHelper.TestProjectFolder, "bin", "CheckRunner", "packages" );
        var lib = Path.Combine( packages, "ck.appbuilder", "1.0.0", "lib", "net10.0" );
        Directory.CreateDirectory( lib );
        File.Copy( typeof( SolutionCheckRunnerTests ).Assembly.Location, Path.Combine( lib, "CK.AppBuilder.dll" ), overwrite: true );
        var assets = $$"""
            {
              "libraries": { "CK.AppBuilder/1.0.0": { "type": "package", "path": "ck.appbuilder/1.0.0", "files": [ "lib/net10.0/CK.AppBuilder.dll" ] } },
              "packageFolders": { {{System.Text.Json.JsonSerializer.Serialize( packages + Path.DirectorySeparatorChar )}}: {} }
            }
            """;
        SolutionCheckRunner.FindAppBuilderSupport( CreateBuilder( "old", assets ) ).ShouldNotBeNull().ShouldContain( "a newer version is needed" );
    }

    [Test]
    public async Task the_Builders_are_checked_in_parallel_each_with_its_own_monitor_Async()
    {
        var runner = new SolutionCheckRunner();
        var monitors = new ConcurrentBag<IActivityMonitor>();
        // A and B are checked together (two at a time), C after them.
        using var together = new Barrier( 2 );
        runner.Start( "Solution",
                      [("A", "A/A.Builder"), ("B", "B/B.Builder"), ("C", "C/C.Builder")],
                      ( monitor, appContext, builder, builds, cancel ) => Task.Run( () =>
                      {
                          monitors.Add( monitor );
                          if( appContext == "C" ) throw new InvalidOperationException( "Boom." );
                          together.SignalAndWait( TimeSpan.FromSeconds( 10 ) ).ShouldBeTrue();
                          // The local code analysis after the build logs a lot (a monitor is not thread safe).
                          for( int i = 0; i < 2000; ++i ) monitor.Info( $"{appContext} {i}" );
                          return new SolutionCheckRunner.BuilderCheck( appContext, [], null );
                      } ) );
        var timeout = DateTime.UtcNow.AddSeconds( 30 );
        while( runner.Get().Status == "Running" && DateTime.UtcNow < timeout ) await Task.Delay( 50 );

        var (status, results) = runner.Get();
        monitors.Distinct().Count().ShouldBe( 3 );
        // The failure of a Builder's check is its own: the other ones are checked.
        status.ShouldBe( "Failed" );
        results.Select( r => (r.AppContext, r.Failure) ).ShouldBe( [("A", null), ("B", null), ("C", "The check failed: Boom.")] );
    }

    [Test]
    public async Task the_builds_of_the_Builders_are_one_at_a_time_Async()
    {
        // The Builders of a solution share projects (Sample.Shared): two builds at once write the same files
        // ("Sample.Shared.deps.json [...] is being used by another process").
        var runner = new SolutionCheckRunner();
        int building = 0;
        int maxBuilding = 0;
        using var together = new Barrier( 2 );
        runner.Start( "Solution",
                      [("A", "A/A.Builder"), ("B", "B/B.Builder")],
                      async ( monitor, appContext, builder, builds, cancel ) =>
                      {
                          await builds.WaitAsync( cancel );
                          try
                          {
                              var n = Interlocked.Increment( ref building );
                              InterlockedMax( ref maxBuilding, n );
                              await Task.Delay( 100, cancel );
                              Interlocked.Decrement( ref building );
                          }
                          finally
                          {
                              builds.Release();
                          }
                          // The runs of the built Builders are still together.
                          await Task.Run( () => together.SignalAndWait( TimeSpan.FromSeconds( 10 ) ).ShouldBeTrue(), cancel );
                          return new SolutionCheckRunner.BuilderCheck( appContext, [], null );
                      } );
        var timeout = DateTime.UtcNow.AddSeconds( 30 );
        while( runner.Get().Status == "Running" && DateTime.UtcNow < timeout ) await Task.Delay( 50 );

        runner.Get().Status.ShouldBe( "Succeeded" );
        maxBuilding.ShouldBe( 1 );

        static void InterlockedMax( ref int target, int value )
        {
            int current;
            while( (current = Volatile.Read( ref target )) < value && Interlocked.CompareExchange( ref target, value, current ) != current ) { }
        }
    }
}
