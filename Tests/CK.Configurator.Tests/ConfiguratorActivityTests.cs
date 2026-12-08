using CK.Configurator.Catalog;
using NUnit.Framework;
using Shouldly;
using System.Linq;

namespace CK.Configurator.Tests;

[TestFixture]
public class ConfiguratorActivityTests
{
    [Test]
    public void activities_run_inside_each_other_and_end_when_disposed()
    {
        var activity = new ConfiguratorActivity();
        activity.Current.ShouldBeEmpty();
        using( var set = activity.Start( "CK.Configurator.Activity.ComputeSet", ("app", "$Auth3") ) )
        {
            set.Arguments["app"].ShouldBe( "$Auth3" );
            set.Step.ShouldBeNull();
            using( var worker = activity.Start( "CK.Configurator.Activity.StartWorker" ) )
            {
                worker.OnWorkerStep( CatalogWorkerStep.Loading );
                worker.Step.ShouldBe( "CK.Configurator.Activity.Step.Loading" );
                activity.Current.Select( e => e.Key ).ShouldBe( ["CK.Configurator.Activity.ComputeSet", "CK.Configurator.Activity.StartWorker"] );
            }
            activity.Current.ShouldHaveSingleItem().ShouldBeSameAs( set );
        }
        activity.Current.ShouldBeEmpty();
    }
}
