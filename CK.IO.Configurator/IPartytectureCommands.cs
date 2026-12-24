using CK.Core;
using CK.Cris;
using System.Collections.Generic;

namespace CK.IO.Configurator;

/// <summary>
/// Gets the architecture of the System in a view, as the parties see it: the AppContexts, the parties with their clients
/// and their tenant domains, their connections with the Cris frontier of each end.
/// </summary>
public partial interface IGetPartytectureQCommand : ICommand<IPartytecture>, ICommandEditorView
{
}

/// <summary>
/// The architecture of the System in a view (<see cref="IGetPartytectureQCommand"/>).
/// </summary>
public partial interface IPartytecture : IPoco
{
    /// <summary>
    /// Gets the AppContexts, in document order.
    /// </summary>
    IList<IPartytectureAppContext> AppContexts { get; }

    /// <summary>
    /// Gets the connections of the parties, in document order.
    /// </summary>
    IList<IPartytectureConnection> Connections { get; }
}

/// <summary>
/// An AppContext (<see cref="IPartytecture.AppContexts"/>).
/// </summary>
public partial interface IPartytectureAppContext : IPoco
{
    /// <summary>
    /// Gets or sets its path ("AppContexts:Front").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets its configured real objects (known once the catalog is opened).
    /// </summary>
    IList<IPartytectureRealObject> RealObjects { get; }

    /// <summary>
    /// Gets the parties of its Apps.
    /// </summary>
    IList<IPartytectureParty> Parties { get; }
}

/// <summary>
/// A configured real object of an AppContext.
/// </summary>
public partial interface IPartytectureRealObject : IPoco
{
    /// <summary>
    /// Gets or sets its path ("AppContexts:Auth3:SqlServer").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets how its CKonf plugin draws it, null without a plugin.
    /// </summary>
    IPartytectureDrawing? Drawing { get; set; }

    /// <summary>
    /// Gets the paths of the Apps that have it, empty when it is unknown (no plugin analyzes it).
    /// </summary>
    IList<string> AppPaths { get; }
}

/// <summary>
/// A section of a party, of a client or of a tenant domain that a CKonf plugin draws.
/// </summary>
public partial interface IPartytectureBadge : IPoco
{
    /// <summary>
    /// Gets or sets the path of the section.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its drawing.
    /// </summary>
    IPartytectureDrawing Drawing { get; set; }

    /// <summary>
    /// Gets or sets the path of the section of a "Defaults" that gives it to its owner, null when the owner writes it.
    /// </summary>
    string? InheritedFrom { get; set; }
}

/// <summary>
/// What a CKonf plugin draws (CK.CKonf.Abstractions): the page draws the shapes.
/// </summary>
public partial interface IPartytectureDrawing : IPoco
{
    /// <summary>
    /// Gets or sets the name of its shape ("Database"): an unknown one is drawn as "Generic".
    /// </summary>
    string Shape { get; set; }

    /// <summary>
    /// Gets or sets its text.
    /// </summary>
    string Text { get; set; }

    /// <summary>
    /// Gets or sets its size: "Small", "Medium" or "Big" (a badge ignores it).
    /// </summary>
    string Size { get; set; }

    /// <summary>
    /// Gets its items.
    /// </summary>
    IList<IPartytectureDrawingItem> Items { get; }
}

/// <summary>
/// An item of a drawing.
/// </summary>
public partial interface IPartytectureDrawingItem : IPoco
{
    /// <summary>
    /// Gets or sets the name of its shape.
    /// </summary>
    string Shape { get; set; }

    /// <summary>
    /// Gets or sets its text.
    /// </summary>
    string Text { get; set; }

    /// <summary>
    /// Gets or sets its optional detail.
    /// </summary>
    string? Detail { get; set; }

    /// <summary>
    /// Gets or sets the path that it selects, null for the one of its section.
    /// </summary>
    string? Path { get; set; }
}

/// <summary>
/// The party of an App.
/// </summary>
public partial interface IPartytectureParty : IPoco
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets or sets its party name ("$Front").
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets its domain, null without a domain.
    /// </summary>
    string? Domain { get; set; }

    /// <summary>
    /// Gets or sets whether it is a fleet.
    /// </summary>
    bool IsFleet { get; set; }

    /// <summary>
    /// Gets or sets the number of configured instances of a fleet.
    /// </summary>
    int? InstanceCount { get; set; }

    /// <summary>
    /// Gets or sets the bound of an Opened fleet.
    /// </summary>
    int? MaxInstanceCount { get; set; }

    /// <summary>
    /// Gets or sets the date of its last build in the view (UTC, ISO 8601), null when it was never built: its frontiers
    /// have no count.
    /// </summary>
    string? BuiltAt { get; set; }

    /// <summary>
    /// Gets its clients.
    /// </summary>
    IList<IPartytectureClient> Clients { get; }

    /// <summary>
    /// Gets its tenant domains.
    /// </summary>
    IList<IPartytectureTenant> Tenants { get; }

    /// <summary>
    /// Gets its sections that the CKonf plugins draw (not the ones of its clients and of its tenant domains).
    /// </summary>
    IList<IPartytectureBadge> Badges { get; }
}

/// <summary>
/// A client of a party or of a tenant domain.
/// </summary>
public partial interface IPartytectureClient : IPoco
{
    /// <summary>
    /// Gets or sets its path.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets what its code can send, null when it has no Cris.
    /// </summary>
    IPartytectureFrontier? Frontier { get; set; }

    /// <summary>
    /// Gets its sections that the CKonf plugins draw.
    /// </summary>
    IList<IPartytectureBadge> Badges { get; }
}

/// <summary>
/// A tenant domain of an App, or a tenant template.
/// </summary>
public partial interface IPartytectureTenant : IPoco
{
    /// <summary>
    /// Gets or sets its path.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its party name without its '$' (its key).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets whether it is a template ("{Name}").
    /// </summary>
    bool IsTemplate { get; set; }

    /// <summary>
    /// Gets or sets the bound of an Opened template.
    /// </summary>
    int? MaxInstanceCount { get; set; }

    /// <summary>
    /// Gets its clients.
    /// </summary>
    IList<IPartytectureClient> Clients { get; }

    /// <summary>
    /// Gets its sections that the CKonf plugins draw (not the ones of its clients).
    /// </summary>
    IList<IPartytectureBadge> Badges { get; }
}

/// <summary>
/// A connection between two parties (<see cref="IPartytecture.Connections"/>).
/// </summary>
public partial interface IPartytectureConnection : IPoco
{
    /// <summary>
    /// Gets or sets the end of the party that declares it (the first one in document order).
    /// </summary>
    IPartytectureEnd From { get; set; }

    /// <summary>
    /// Gets or sets the other end.
    /// </summary>
    IPartytectureEnd To { get; set; }

    /// <summary>
    /// Gets or sets the name of the other party when it is outside the solution, null otherwise.
    /// </summary>
    string? ExternalName { get; set; }

    /// <summary>
    /// Gets or sets whether the other App doesn't have its side of the connection: an error.
    /// </summary>
    bool IsOneSided { get; set; }
}

/// <summary>
/// The end of a connection at a party.
/// </summary>
public partial interface IPartytectureEnd : IPoco
{
    /// <summary>
    /// Gets or sets the path of the App or of the tenant domain, null for a party outside the solution.
    /// </summary>
    string? PartyPath { get; set; }

    /// <summary>
    /// Gets or sets the path of the remote, in this party, that is the party of the other end; null when it has none.
    /// </summary>
    string? RemotePath { get; set; }

    /// <summary>
    /// Gets or sets what the other party can send to this one, null when the remote has no Cris channel.
    /// </summary>
    IPartytectureFrontier? Frontier { get; set; }
}

/// <summary>
/// A Cris frontier, as the configuration gives it, with the number of its commands in the last build.
/// </summary>
public partial interface IPartytectureFrontier : IPoco
{
    /// <summary>
    /// Gets or sets its path in its owner, written or not (inherited): the editor selects the page of the feature, that shows it.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its short name when it has a single type or named frontier, null otherwise.
    /// </summary>
    string? Name { get; set; }

    /// <summary>
    /// Gets or sets whether it is "AllExchangeable".
    /// </summary>
    bool IsAll { get; set; }

    /// <summary>
    /// Gets or sets its types, one per line (the excluded ones after a "- "), null when it is not configured.
    /// </summary>
    string? Text { get; set; }

    /// <summary>
    /// Gets or sets the number of commands that it lets through in the last build, null when it is unknown.
    /// </summary>
    int? Count { get; set; }

    /// <summary>
    /// Gets or sets whether the configuration changed since this build.
    /// </summary>
    bool IsOutdated { get; set; }
}
