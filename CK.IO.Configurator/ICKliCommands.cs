using CK.Core;
using CK.Cris;
using System.Collections.Generic;

namespace CK.IO.Configurator;

/// <summary>
/// Lists the local CKli stacks (CKli must be on the PATH, in version 0.62.0 at least): the stacks where a new solution can
/// be created as a new repository (<see cref="ICreateCKliSolutionCommand"/>).
/// </summary>
public partial interface IGetCKliStacksQCommand : ICommand<ICKliStacks>
{
}

/// <summary>
/// The local CKli stacks.
/// </summary>
public partial interface ICKliStacks : IPoco
{
    /// <summary>
    /// Gets or sets why CKli can't be used (not on the PATH, too old, failed), null when it can.
    /// </summary>
    string? Problem { get; set; }

    /// <summary>
    /// Gets or sets the version of CKli ("0.62.0"), null when it is not found.
    /// </summary>
    string? Version { get; set; }

    /// <summary>
    /// Gets the local stacks.
    /// </summary>
    IList<ICKliStackInfo> Stacks { get; }
}

/// <summary>
/// A local CKli stack.
/// </summary>
public partial interface ICKliStackInfo : IPoco
{
    /// <summary>
    /// Gets or sets the URL of its Stack repository.
    /// </summary>
    string Url { get; set; }

    /// <summary>
    /// Gets or sets whether the stack is private.
    /// </summary>
    bool IsPrivate { get; set; }

    /// <summary>
    /// Gets or sets its folder.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Gets the default World of a CKli stack: the folders that hold its repositories and the names that they take.
/// </summary>
public partial interface IGetCKliWorldQCommand : ICommand<ICKliWorld>
{
    /// <summary>
    /// Gets or sets the folder of the stack.
    /// </summary>
    string StackPath { get; set; }
}

/// <summary>
/// The default World of a CKli stack.
/// </summary>
public partial interface ICKliWorld : IPoco
{
    /// <summary>
    /// Gets or sets why the World can't be read, null when it is read.
    /// </summary>
    string? Problem { get; set; }

    /// <summary>
    /// Gets or sets the name of the stack ("CK").
    /// </summary>
    string StackName { get; set; }

    /// <summary>
    /// Gets or sets the folder of the stack.
    /// </summary>
    string StackPath { get; set; }

    /// <summary>
    /// Gets or sets the name of the World.
    /// </summary>
    string World { get; set; }

    /// <summary>
    /// Gets or sets the URL of a repository of the stack's owner without its name ("https://github.com/Owner/"): the
    /// URL of the Stack repository without its last part. Null when the stack has no remote.
    /// </summary>
    string? RepositoryUrlPrefix { get; set; }

    /// <summary>
    /// Gets the folders that hold repositories, relative to the stack folder ('/' separated, "" for the stack folder).
    /// </summary>
    IList<string> Folders { get; }

    /// <summary>
    /// Gets the names of the repositories of the World (a new repository can't take one of them).
    /// </summary>
    IList<string> RepositoryNames { get; }
}

/// <summary>
/// Creates a solution in a new repository of a CKli stack and opens it. "ckli repo create" creates the REMOTE repository,
/// adds it to the default World (a commit of the Stack repository, pushed later by "ckli push") and clones it on the
/// "dev/" branch of its root branch; "ckli issue --fix" brings the common files of the stack (its ".slnx",
/// "Directory.Build.props", "global.json", ".gitignore", "nuget.config"...). The configurator writes only the
/// "ckonf.jsonc" (in the ".slnx") and commits it on the "dev/" branch. When CKli fails, nothing is written. The catalog
/// (<see cref="ICommandCatalogSource"/>) must be opened: the packages are written at the versions of its profile.
/// </summary>
public partial interface ICreateCKliSolutionCommand : ICommand<IEditorState>, ICommandCatalogSource
{
    /// <summary>
    /// Gets or sets the folder of the stack.
    /// </summary>
    string StackPath { get; set; }

    /// <summary>
    /// Gets or sets the folder of the new repository in the World, relative to the stack folder ('/' separated, "" for
    /// the stack folder): an existing folder of the World or a new one.
    /// </summary>
    string WorldFolder { get; set; }

    /// <summary>
    /// Gets or sets the URL of the repository to create ("https://github.com/Owner/Name"): its last part is its name
    /// (and the name of its folder and of its ".slnx"), that no repository of the World has.
    /// </summary>
    string RepositoryUrl { get; set; }

    /// <summary>
    /// Gets or sets the domain of the solution ("Acme/Shop": '/' separated segments): the domain of its parties.
    /// </summary>
    string Domain { get; set; }

    /// <summary>
    /// Gets or sets the prefix of the domain that the names of the projects leave out: the domain or one of its prefixes,
    /// the domain itself when null.
    /// </summary>
    string? GlobalDomainPrefix { get; set; }
}
