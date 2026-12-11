using CK.Core;
using CK.Cris;
using CK.IO.Configurator;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CK.Configurator;

/// <summary>
/// Handles the editor commands of the configurator (CK.IO.Configurator): each one returns the state of a view
/// (<see cref="ConfiguratorEditorService"/>). No right is checked: the configurator is a development tool that runs
/// locally.
/// </summary>
public sealed class ConfiguratorEditorHandlers : ISingletonAutoService
{
    static IEditorState ToState( PocoDirectory pocos, EditorSnapshot s )
    {
        return pocos.Create<IEditorState>( state =>
        {
            state.Folder = s.Folder;
            state.View = s.View;
            state.FilePath = s.FilePath;
            state.IsDirty = s.IsDirty;
            state.CanUndo = s.CanUndo;
            state.CanRedo = s.CanRedo;
            state.ChangedOnDisk = s.ChangedOnDisk;
            state.CatalogWorld = s.CatalogWorld;
            state.CatalogVersion = s.CatalogVersion;
            state.CatalogIsLocal = s.CatalogIsLocal;
            state.CheckStatus = s.CheckStatus;
            state.CheckIsStale = s.CheckIsStale;
            if( s.Catalog is { } catalog )
            {
                foreach( var p in catalog.Packages.Where( p => p.IsLocal ) )
                {
                    foreach( var t in p.Assemblies.SelectMany( a => a.Types ).Where( t => t.Configurable != null ) )
                    {
                        state.LocalTypes.Add( ConfiguratorCatalogHandlers.ToInfo( pocos, catalog, p, t ) );
                    }
                }
            }
            foreach( var v in s.DefaultedValues )
            {
                state.DefaultedValues.Add( pocos.Create<IEditorDefaultedValue>( dv =>
                {
                    dv.Path = v.Path;
                    dv.Value = v.Value;
                    dv.From = v.From;
                } ) );
            }
            foreach( var p in s.Parties )
            {
                state.Parties.Add( pocos.Create<IEditorParty>( party =>
                {
                    party.AppPath = p.AppPath;
                    party.Party = p.Party;
                    party.Domain = p.Domain;
                    party.Environment = p.Environment;
                    party.FullName = p.FullName;
                    party.IsDerived = p.IsDerived;
                    party.IsFleet = p.IsFleet;
                    party.RemoteKey = p.RemoteKey;
                    party.RemotePaths.AddRange( p.RemotePaths );
                } ) );
            }
            foreach( var f in s.Files )
            {
                state.Files.Add( pocos.Create<IEditorFile>( file =>
                {
                    file.Name = f.Name;
                    file.FilePath = f.FilePath;
                    file.IsDirty = f.IsDirty;
                    file.IsNew = f.IsNew;
                    file.ChangedOnDisk = f.ChangedOnDisk;
                } ) );
            }
            foreach( var c in s.AppContexts )
            {
                state.AppContexts.Add( pocos.Create<IEditorAppContext>( ctx =>
                {
                    ctx.Path = c.Path;
                    ctx.BuilderFolder = c.BuilderFolder;
                    ctx.BuilderExists = c.BuilderExists;
                    foreach( var a in c.Apps )
                    {
                        ctx.Apps.Add( pocos.Create<IEditorAppProjects>( p =>
                        {
                            p.Path = a.Path;
                            p.AppProject = a.AppProject;
                            p.AppExists = a.AppExists;
                            p.HostProject = a.HostProject;
                            p.HostExists = a.HostExists;
                        } ) );
                    }
                } ) );
            }
            foreach( var a in s.Apps )
            {
                state.Apps.Add( pocos.Create<IEditorApp>( app =>
                {
                    app.AppPath = a.AppPath;
                    app.AppName = a.AppName;
                    app.ProjectFile = a.ProjectFile;
                    app.LocalProjects.AddRange( a.LocalProjects );
                    app.Heads.AddRange( a.Heads );
                    app.LocalHeads.AddRange( a.LocalHeads );
                    app.References.AddRange( a.References );
                    foreach( var (package, by) in a.BroughtBy.OrderBy( kv => kv.Key, System.StringComparer.OrdinalIgnoreCase ) )
                    {
                        app.Brought.Add( pocos.Create<IEditorBroughtPackage>( b =>
                        {
                            b.PackageId = package;
                            b.BroughtBy.AddRange( by );
                        } ) );
                    }
                    app.ExcludedPackages.AddRange( a.ExcludedPackages );
                    app.ExcludedPackageIds.AddRange( a.ExcludedPackageIds );
                    app.ExcludedTypes.AddRange( a.ExcludedTypes );
                    app.IsComputed = a.Result != null;
                    if( a.Result != null )
                    {
                        foreach( var k in a.KeptAssemblies )
                        {
                            app.Kept.Add( pocos.Create<IEditorKeptAssembly>( e =>
                            {
                                e.Assembly = k.Assembly;
                                e.PackageId = k.PackageId;
                                e.IsHead = k.IsHead;
                                e.BroughtBy.AddRange( k.BroughtBy );
                            } ) );
                        }
                        app.Cut.AddRange( a.Result.Cut );
                    }
                    app.Error = a.Error;
                    app.ConfigurableTypes.AddRange( a.ConfigurableTypes );
                    foreach( var x in a.ExcludedConfigurableTypes )
                    {
                        app.ExcludedConfigurableTypes.Add( pocos.Create<IEditorExcludedType>( e =>
                        {
                            e.TypeName = x.TypeName;
                            e.Entry = x.Entry;
                        } ) );
                    }
                } ) );
            }
            foreach( var d in s.Documents )
            {
                state.Documents.Add( pocos.Create<IEditorDocument>( document =>
                {
                    document.Name = d.Name;
                    document.Base = d.Base;
                    document.FilePath = d.FilePath;
                    document.IsDirty = d.IsDirty;
                    document.IsNew = d.IsNew;
                    document.ChangedOnDisk = d.ChangedOnDisk;
                    document.Errors = d.Errors;
                    document.Warnings = d.Warnings;
                } ) );
            }
            foreach( var n in s.Nodes )
            {
                state.Nodes.Add( pocos.Create<IEditorNode>( node =>
                {
                    node.Path = n.Path;
                    node.Name = n.Name;
                    node.Depth = n.Depth;
                    node.Kind = n.Kind;
                    node.Value = n.Value;
                    node.Comment = n.Comment;
                    node.Role = n.Role;
                    node.TypeName = n.TypeName;
                    node.Origin = n.Origin;
                    node.LockLevel = n.LockLevel;
                    node.LockSource = n.LockSource;
                    node.CanUnlock = n.CanUnlock;
                    node.MaxLevel = n.MaxLevel;
                    node.SecretName = n.SecretName;
                    node.SecretStatus = n.SecretStatus;
                    node.SecretDevDefault = n.SecretDevDefault;
                } ) );
            }
            foreach( var p in s.Problems )
            {
                state.Problems.Add( pocos.Create<IEditorProblem>( problem =>
                {
                    problem.Path = p.Path;
                    problem.Severity = p.Severity;
                    problem.Message = p.Message;
                    problem.Layer = p.Layer;
                    problem.Fix = p.Fix;
                    problem.FixArgument = p.FixArgument;
                } ) );
            }
        } );
    }

    /// <summary>
    /// Checks the folder of an <see cref="IOpenSolutionCommand"/> (<see cref="ConfiguratorEditorService.CheckSolutionFolder"/>):
    /// a folder that is not a solution is a validation error, its message is shown as is.
    /// </summary>
    /// <param name="c">The message collector.</param>
    /// <param name="command">The command.</param>
    [CommandHandlingValidator]
    public void Validate( UserMessageCollector c, IOpenSolutionCommand command )
    {
        if( ConfiguratorEditorService.CheckSolutionFolder( command.Folder ) is string error ) c.Error( error, "Configurator.Editor.NotASolution" );
    }

    /// <summary>
    /// Opens a solution.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IOpenSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.OpenAsync( monitor, command.Folder ).ConfigureAwait( false ) );

    /// <summary>
    /// Creates a solution and opens it.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.CreateSolutionAsync( monitor, command.Folder, command.Domain, command.GlobalDomainPrefix, command.World, command.Version ).ConfigureAwait( false ) );

    /// <summary>
    /// Creates a solution in a new repository of a CKli stack and opens it.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateCKliSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.CreateCKliSolutionAsync( monitor, command.StackPath, command.WorldFolder, command.RepositoryUrl, command.Domain, command.GlobalDomainPrefix, command.World, command.Version ).ConfigureAwait( false ) );

    /// <summary>
    /// Lists the local CKli stacks.
    /// </summary>
    [CommandHandler]
    public Task<ICKliStacks> HandleAsync( IActivityMonitor monitor, IGetCKliStacksQCommand command, PocoDirectory pocos )
    {
        return Task.Run( () => pocos.Create<ICKliStacks>( r =>
        {
            r.Problem = CKli.CheckVersion( out var version );
            r.Version = version?.ToString();
            if( r.Problem != null ) return;
            try
            {
                foreach( var s in CKli.GetStacks() )
                {
                    r.Stacks.Add( pocos.Create<ICKliStackInfo>( i =>
                    {
                        i.Url = s.Url;
                        i.IsPrivate = s.IsPrivate;
                        i.Path = s.Path;
                    } ) );
                }
            }
            catch( CKException ex )
            {
                monitor.Warn( ex );
                r.Problem = ex.Message;
            }
        } ) );
    }

    /// <summary>
    /// Gets the default World of a CKli stack.
    /// </summary>
    [CommandHandler]
    public Task<ICKliWorld> HandleAsync( IActivityMonitor monitor, IGetCKliWorldQCommand command, PocoDirectory pocos )
    {
        return Task.Run( () => pocos.Create<ICKliWorld>( r =>
        {
            r.StackPath = command.StackPath;
            try
            {
                var w = CKli.GetWorld( System.IO.Path.GetFullPath( command.StackPath ) );
                r.StackName = w.StackName;
                r.StackPath = w.StackPath;
                r.World = w.World;
                r.RepositoryUrlPrefix = w.RepositoryUrlPrefix;
                foreach( var f in w.Folders ) r.Folders.Add( f );
                foreach( var n in w.RepositoryNames ) r.RepositoryNames.Add( n );
            }
            catch( Exception ex ) when( ex is CKException or System.IO.IOException or ArgumentException )
            {
                monitor.Warn( ex );
                r.Problem = ex.Message;
            }
        } ) );
    }

    /// <summary>
    /// Adds an AppContext with its first App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppContextCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddAppContextAsync( monitor, command.Name, command.Packages.ToList() ).ConfigureAwait( false ) );

    /// <summary>
    /// Adds a remote to an App (and its reverse, when it is an App).
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddRemoteCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddRemoteAsync( monitor, command.AppPath, command.Name, command.Reverse ).ConfigureAwait( false ) );

    /// <summary>
    /// Adds an App to an AppContext.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddAppAsync( monitor, command.AppContext, command.Party, command.Packages.ToList() ).ConfigureAwait( false ) );

    /// <summary>
    /// Removes an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemoveAppAsync( monitor, command.AppName ).ConfigureAwait( false ) );

    /// <summary>
    /// Removes an AppContext.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppContextCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemoveAppContextAsync( monitor, command.Name ).ConfigureAwait( false ) );

    /// <summary>
    /// Opens an item of the solution with the operating system.
    /// </summary>
    [CommandHandler]
    public Task HandleAsync( IActivityMonitor monitor, IOpenSolutionItemCommand command, ConfiguratorEditorService editor )
        => editor.OpenItemAsync( monitor, command.Deployment, command.Item, command.Path );

    /// <summary>
    /// Gets what a rename changes.
    /// </summary>
    [CommandHandler]
    public async Task<IRenameImpact> HandleAsync( IActivityMonitor monitor, IGetRenameImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToImpact( pocos, await editor.GetRenameImpactAsync( monitor, command.Path, command.NewName, command.RenameFolder ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets what a rename of the domain changes.
    /// </summary>
    [CommandHandler]
    public async Task<IRenameImpact> HandleAsync( IActivityMonitor monitor, IGetDomainRenameImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToImpact( pocos, await editor.GetDomainRenameImpactAsync( monitor, command.Domain, command.GlobalDomainPrefix ).ConfigureAwait( false ) );

    static IRenameImpact ToImpact( PocoDirectory pocos, EditorRenameImpact i )
    {
        return pocos.Create<IRenameImpact>( r =>
        {
            r.Error = i.Error;
            r.NewPath = i.NewPath;
            r.CanRenameFolder = i.CanRenameFolder;
            r.Party = i.Party;
            r.NewParty = i.NewParty;
            r.FullNameChanges = i.FullNameChanges;
            foreach( var c in i.Changes )
            {
                r.Changes.Add( pocos.Create<IRenameChange>( p =>
                {
                    p.Kind = c.Kind;
                    p.From = c.From;
                    p.To = c.To;
                } ) );
            }
        } );
    }

    /// <summary>
    /// Renames an AppContext or an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRenameCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RenameAsync( monitor, command.Path, command.NewName, command.RenameFolder ).ConfigureAwait( false ) );

    /// <summary>
    /// Renames the domain of the solution.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRenameDomainCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RenameDomainAsync( monitor, command.Domain, command.GlobalDomainPrefix ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets the state.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IGetEditorStateQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.GetStateAsync( command.Deployment ).ConfigureAwait( false ) );

    /// <summary>
    /// Closes the solution.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( ICloseSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.CloseAsync().ConfigureAwait( false ) );

    /// <summary>
    /// Replaces a value.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetValueCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.SetValueAsync( monitor, command.Deployment, command.Path, command.Json, command.CreatePath, command.WithLeadingComments ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets the source text of a value ("Edit as JSON" of an object).
    /// </summary>
    [CommandHandler]
    public Task<string?> HandleAsync( IGetValueTextQCommand command, ConfiguratorEditorService editor )
        => editor.GetValueTextAsync( command.Deployment, command.Path );

    /// <summary>
    /// Gets the commands of an App as its last build describes them.
    /// </summary>
    [CommandHandler]
    public async Task<IAppCommands> HandleAsync( IGetAppCommandsQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var d = await editor.GetAppCommandsAsync( command.Deployment, command.AppPath ).ConfigureAwait( false );
        return pocos.Create<IAppCommands>( r =>
        {
            r.File = d.File;
            r.BuiltAt = d.BuiltAt?.ToString( "o", System.Globalization.CultureInfo.InvariantCulture );
            r.ChangedSince = d.ChangedSince;
            r.Error = d.Error;
            r.Commands.AddRange( d.Commands.Select( x => pocos.Create<IAppCommand>( c =>
            {
                c.Name = x.Command.Name;
                c.Kind = x.Command.Kind;
                c.Exposure = x.Command.Exposure;
                c.Result = x.Command.Result;
                c.Sensitive = x.Command.Sensitive;
                c.AmbientValues.AddRange( x.Command.AmbientValues );
                c.Handler = x.Command.Handler;
                c.IncomingValidators.AddRange( x.Command.IncomingValidators );
                c.HandlingValidators.AddRange( x.Command.HandlingValidators );
                c.Configurators.AddRange( x.Command.Configurators );
                c.Restorers.AddRange( x.Command.Restorers );
                c.PostHandlers.AddRange( x.Command.PostHandlers );
                c.Route = x.Command.Route;
                c.Summary = x.Summary;
                c.Package = x.Package;
                c.IsLocal = x.IsLocal;
            } ) ) );
            r.Events.AddRange( d.Events.Select( x => pocos.Create<IAppEvent>( e =>
            {
                e.Name = x.Name;
                e.Kind = x.Kind;
                e.Exposure = x.Exposure;
                e.Handlers.AddRange( x.Handlers );
            } ) ) );
        } );
    }

    /// <summary>
    /// Adds a property.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddPropertyAsync( monitor, command.Deployment, command.ObjectPath, command.Name, command.Json ).ConfigureAwait( false ) );

    /// <summary>
    /// Removes a property.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemovePropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemovePropertyAsync( monitor, command.Deployment, command.Path ).ConfigureAwait( false ) );

    /// <summary>
    /// Reverts a property of a deployment to the inherited one.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRevertPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RevertPropertyAsync( monitor, command.Deployment, command.Path ).ConfigureAwait( false ) );

    /// <summary>
    /// Locks a property.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ILockPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.LockPropertyAsync( monitor, command.Deployment, command.Path, command.Level ).ConfigureAwait( false ) );

    /// <summary>
    /// Unlocks a property.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IUnlockPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.UnlockPropertyAsync( monitor, command.Deployment, command.Path ).ConfigureAwait( false ) );

    /// <summary>
    /// Removes an entry of a "$LOCK".
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveLockEntryCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemoveLockEntryAsync( monitor, command.Deployment, command.ObjectPath, command.Pattern ).ConfigureAwait( false ) );

    /// <summary>
    /// Makes a value a secret.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IMakeSecretCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.MakeSecretAsync( monitor, command.Deployment, command.Path, command.Name, command.IsOptional, command.Overwrite, command.KeepAsDevDefault ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets the items of the modal of a level.
    /// </summary>
    [CommandHandler]
    public async Task<IList<IEditorLevelItem>> HandleAsync( IGetLevelItemsQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var items = await editor.GetLevelItemsAsync( command.Deployment, command.Path, command.Kind, command.OwnerTypeName ).ConfigureAwait( false );
        return items.Select( i => pocos.Create<IEditorLevelItem>( p =>
        {
            p.TypeName = i.TypeName;
            p.State = i.State;
            p.Source = i.Source;
            p.From = i.From;
            p.InheritedOn = i.InheritedOn;
            p.ExcludedBy = i.ExcludedBy;
            p.Requires.AddRange( i.Requires );
        } ) ).ToList();
    }

    /// <summary>
    /// Gets the ranked candidates of an App.
    /// </summary>
    [CommandHandler]
    public async Task<IList<IAppPackageCandidate>> HandleAsync( IGetAppPackageCandidatesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var candidates = await editor.GetAppPackageCandidatesAsync( command.AppPath ).ConfigureAwait( false );
        return candidates.Select( c => pocos.Create<IAppPackageCandidate>( p =>
        {
            p.PackageId = c.PackageId;
            p.Version = c.Version;
            p.Description = c.Description;
            p.Rank = c.Rank;
            p.IsReferenced = c.IsReferenced;
            p.ConfigurableTypes.AddRange( c.ConfigurableTypes );
            p.MissingRequirements.AddRange( c.MissingRequirements );
            p.CutBy.AddRange( c.CutBy );
            p.Requirements.AddRange( c.Requirements );
            p.OpenedBy.AddRange( c.OpenedBy );
            foreach( var r in c.ClosedBy )
            {
                p.ClosedBy.Add( pocos.Create<IAppPackageClosedRequirement>( x =>
                {
                    x.PackageId = r.PackageId;
                    x.Features.AddRange( r.Features );
                } ) );
            }
            p.HasFeatures = c.HasFeatures;
        } ) ).ToList();
    }

    /// <summary>
    /// Computes the impact of adding a package to an App.
    /// </summary>
    [CommandHandler]
    public async Task<IAppPackageImpact> HandleAsync( IActivityMonitor monitor, IGetAppPackageImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToImpact( pocos, await editor.GetAppPackageImpactAsync( monitor, command.AppPath, command.PackageId, command.Removal ).ConfigureAwait( false ) );

    /// <summary>
    /// Computes the impact of adding several packages to an App.
    /// </summary>
    [CommandHandler]
    public async Task<IAppPackageImpact> HandleAsync( IActivityMonitor monitor, IGetAppPackagesImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToImpact( pocos, await editor.GetAppPackagesImpactAsync( monitor, command.AppPath, command.PackageIds.ToList() ).ConfigureAwait( false ) );

    static IAppPackageImpact ToImpact( PocoDirectory pocos, EditorAppPackageImpact i )
    {
        return pocos.Create<IAppPackageImpact>( p =>
        {
            p.PackageId = i.PackageId;
            p.AddsReference = i.AddsReference;
            p.OptimizedOut.AddRange( i.OptimizedOut );
            p.NewPackages.AddRange( i.NewPackages );
            p.LeavingPackages.AddRange( i.LeavingPackages );
            p.OptOutComponents.AddRange( i.OptOutComponents );
            p.Problems.AddRange( i.Problems );
            p.OptInTypes.AddRange( i.OptInTypes );
            p.OtherApps.AddRange( i.OtherApps );
            p.NewHeads.AddRange( i.NewHeads );
        } );
    }

    /// <summary>
    /// Adds a package to an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddAppPackageAsync( monitor, command.Deployment, command.AppPath, command.PackageId ).ConfigureAwait( false ) );

    /// <summary>
    /// Adds several packages to an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppPackagesCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddAppPackagesAsync( monitor, command.Deployment, command.AppPath, command.PackageIds.ToList() ).ConfigureAwait( false ) );

    /// <summary>
    /// Removes a head of an App (a PackageReference of its App project).
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemoveAppPackageAsync( monitor, command.Deployment, command.AppPath, command.PackageId ).ConfigureAwait( false ) );

    /// <summary>
    /// Synchronizes the engines of the Builder of an AppContext.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISyncBuilderEnginesCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.SyncBuilderEnginesAsync( monitor, command.Deployment, command.AppContext ).ConfigureAwait( false ) );

    /// <summary>
    /// Adds a single type to the "Types" of an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppTypeCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AddAppTypeAsync( monitor, command.Deployment, command.AppPath, command.TypeName ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets the names that "Add a type..." suggests.
    /// </summary>
    [CommandHandler]
    public async Task<IList<string>> HandleAsync( IActivityMonitor monitor, IGetAppTypeCandidatesQCommand command, ConfiguratorEditorService editor )
        => (await editor.GetAppTypeCandidatesAsync( monitor, command.AppPath ).ConfigureAwait( false )).ToList();

    /// <summary>
    /// Removes an entry of the "Types" of an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppTypeCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RemoveAppTypeAsync( monitor, command.Deployment, command.AppPath, command.Entry ).ConfigureAwait( false ) );

    /// <summary>
    /// Excludes a package or a type from an App.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IExcludeAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.ExcludeAppPackageAsync( monitor, command.Deployment, command.AppPath, command.Entry, command.Requirers.ToList() ).ConfigureAwait( false ) );

    /// <summary>
    /// Computes the impact of an exclusion.
    /// </summary>
    [CommandHandler]
    public async Task<IExclusionImpact> HandleAsync( IActivityMonitor monitor, IGetExclusionImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var i = await editor.GetExclusionImpactAsync( monitor, command.AppPath, command.Entry ).ConfigureAwait( false );
        return pocos.Create<IExclusionImpact>( p =>
        {
            p.Entry = i.Entry;
            p.Leaving.AddRange( i.Leaving );
            p.LeavingTypes.AddRange( i.LeavingTypes );
            p.Problems.AddRange( i.Problems );
            p.HasRequirers = i.Requirers != null;
            if( i.Requirers != null ) p.Requirers.AddRange( i.Requirers );
        } );
    }

    /// <summary>
    /// Includes again an excluded package or type.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IIncludeAgainCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.IncludeAgainAsync( monitor, command.Deployment, command.AppPath, command.Entry ).ConfigureAwait( false ) );

    /// <summary>
    /// Creates a deployment.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateDeploymentCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.CreateDeploymentAsync( monitor, command.Name, command.Base, command.WriteValuesPerDeployment ).ConfigureAwait( false ) );

    /// <summary>
    /// Checks the saved configuration with the builders.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( ICheckSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.CheckAsync( command.Deployment ).ConfigureAwait( false ) );

    /// <summary>
    /// Sets the source of the catalog of the document.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetCatalogSourceCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.SetCatalogSourceAsync( monitor, command.Deployment, command.World, command.Version ).ConfigureAwait( false ) );

    /// <summary>
    /// Gets what changing the profile of the solution changes.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="command">The command.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="pocos">The Poco directory.</param>
    /// <returns>The impact.</returns>
    [CommandHandler]
    public async Task<IProfileImpact> HandleAsync( IActivityMonitor monitor, IGetProfileChangeImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var i = await editor.GetProfileChangeImpactAsync( monitor, command.World, command.Version ).ConfigureAwait( false );
        return pocos.Create<IProfileImpact>( r =>
        {
            r.Error = i.Error;
            r.CurrentVersion = i.CurrentVersion;
            foreach( var c in i.Changes )
            {
                r.Changes.Add( pocos.Create<IProfileChange>( p =>
                {
                    p.Project = c.Project;
                    p.PackageId = c.PackageId;
                    p.Version = c.Version;
                    p.NewVersion = c.NewVersion;
                } ) );
            }
        } );
    }

    /// <summary>
    /// Changes the profile of the solution.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="command">The command.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="pocos">The Poco directory.</param>
    /// <returns>The state.</returns>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IChangeProfileCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.ChangeProfileAsync( monitor, command.Deployment, command.World, command.Version ).ConfigureAwait( false ) );

    /// <summary>
    /// Aligns the versions of the packages of the profile that the projects reference.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="command">The command.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="pocos">The Poco directory.</param>
    /// <returns>The state.</returns>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAlignPackageVersionsCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.AlignPackageVersionsAsync( monitor, command.Deployment, command.Project ).ConfigureAwait( false ) );

    /// <summary>
    /// Undoes the last edit.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IUndoCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.UndoAsync().ConfigureAwait( false ) );

    /// <summary>
    /// Redoes the last undone edit.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IRedoCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.RedoAsync().ConfigureAwait( false ) );

    /// <summary>
    /// Saves the document.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISaveCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.SaveAsync( monitor, command.Deployment, command.Overwrite ).ConfigureAwait( false ) );

    /// <summary>
    /// Reloads the file.
    /// </summary>
    [CommandHandler]
    public async Task<IEditorState> HandleAsync( IActivityMonitor monitor, IReloadCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => ToState( pocos, await editor.ReloadAsync( monitor, command.Deployment ).ConfigureAwait( false ) );
}
