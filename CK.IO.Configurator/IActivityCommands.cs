using CK.Core;
using CK.Cris;
using System.Collections.Generic;

namespace CK.IO.Configurator;

/// <summary>
/// Gets the long activities that the backend runs now (opening a catalog, starting its worker, computing the set of an
/// App, analyzing the local code), the oldest first: the client shows them while it waits for a command. It is answered
/// while the other commands run.
/// </summary>
public partial interface IGetActivitiesQCommand : ICommand<IList<IConfiguratorActivity>>
{
}

/// <summary>
/// A long activity of the backend.
/// </summary>
public partial interface IConfiguratorActivity : IPoco
{
    /// <summary>
    /// Gets or sets the locale key of the activity ("CK.Configurator.Activity.ComputeSet").
    /// </summary>
    string Key { get; set; }

    /// <summary>
    /// Gets the parameters of the <see cref="Key"/> ("app": "$Auth3").
    /// </summary>
    IDictionary<string, string> Arguments { get; }

    /// <summary>
    /// Gets or sets the locale key of its current step ("CK.Configurator.Activity.Step.Loading"), null when it has none.
    /// </summary>
    string? Step { get; set; }

    /// <summary>
    /// Gets or sets the seconds since it started.
    /// </summary>
    int Seconds { get; set; }
}
