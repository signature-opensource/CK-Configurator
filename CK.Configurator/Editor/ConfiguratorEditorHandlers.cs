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
    // Runs an editor command. A refusal of the editor (a CKException: the command doesn't apply to the solution as it is)
    // is the standard result of the command (IStandardResultPart): the state of its view, with Success false and the
    // reason. Any other exception is a bug that Cris reports as such.
    static async Task<IEditorState> RunAsync( IActivityMonitor monitor,
                                              PocoDirectory pocos,
                                              ConfiguratorEditorService editor,
                                              ICommand<IEditorState> command,
                                              Func<Task<EditorSnapshot>> action )
    {
        try
        {
            return ToState( pocos, await action().ConfigureAwait( false ) );
        }
        catch( CKException ex )
        {
            monitor.Warn( $"The command '{command.CrisPocoModel.PocoName}' is refused: {ex.Message}" );
            var state = ToState( pocos, await editor.GetStateAsync( monitor, (command as ICommandEditorView)?.Deployment ).ConfigureAwait( false ) );
            state.Success = false;
            state.UserMessages.Add( UserMessage.Error( NormalizedCultureInfo.CodeDefault, ex.Message, "Configurator.Editor.Refused" ) );
            return state;
        }
    }

    // The short C# form of a type: its C# name without its namespace ("Outer.Inner", "Cache<T>").
    static string ShortName( Catalog.TypeAnalysis t )
    {
        var full = t.FullName;
        int end = full.IndexOfAny( ['+', '`'] );
        int dot = full.LastIndexOf( '.', end < 0 ? full.Length - 1 : end );
        return dot > 0 && t.CSharpName.StartsWith( full.AsSpan( 0, dot + 1 ), StringComparison.Ordinal )
                ? t.CSharpName.Substring( dot + 1 )
                : t.CSharpName;
    }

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
                    foreach( var t in p.Types.Where( t => t.Configurable != null ) )
                    {
                        state.LocalTypes.Add( ConfiguratorCatalogHandlers.ToInfo( pocos, catalog, p, t ) );
                    }
                    state.LocalAssemblies.Add( pocos.Create<IEditorLocalAssembly>( l =>
                    {
                        l.Name = p.PackageId;
                        l.Types.AddRange( p.Types.Where( t => t.Kinds != Catalog.CKomposableKinds.None )
                                                 .Select( ShortName )
                                                 .Order( StringComparer.Ordinal ) );
                    } ) );
                }
            }
            state.DevSecrets.AddRange( s.DevSecrets );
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
            foreach( var c in s.Connections )
            {
                state.Connections.Add( pocos.Create<IEditorConnection>( connection =>
                {
                    connection.Path = c.Path;
                    connection.AppPath = c.AppPath;
                    connection.ReversePaths.AddRange( c.ReversePaths );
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
                    app.ExcludedTypes.AddRange( a.ExcludedTypes );
                    app.IsComputed = a.Result != null;
                    if( a.Result != null )
                    {
                        foreach( var k in a.KeptPackages )
                        {
                            app.Kept.Add( pocos.Create<IEditorKeptPackage>( e =>
                            {
                                e.PackageId = k.PackageId;
                                e.IsLocal = k.IsLocal;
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
                    node.LockContainer = n.LockContainer;
                    node.CanUnlock = n.CanUnlock;
                    node.MaxLevel = n.MaxLevel;
                    node.SecretName = n.SecretName;
                    node.SecretStatus = n.SecretStatus;
                    node.SecretDevDefault = n.SecretDevDefault;
                    node.SecretIsAuto = n.SecretIsAuto;
                    node.SecretCodeDevDefault = n.SecretCodeDevDefault;
                } ) );
            }
            foreach( var r in s.SectionReports )
            {
                state.SectionReports.Add( pocos.Create<IEditorSectionReport>( report =>
                {
                    report.Path = r.Path;
                    foreach( var e in r.Entries )
                    {
                        report.Entries.Add( pocos.Create<IEditorReportEntry>( entry =>
                        {
                            entry.Path = e.Path;
                            entry.Kind = e.Kind;
                            entry.Detail = e.Detail;
                            entry.State = e.State;
                        } ) );
                    }
                    foreach( var p in r.Previews )
                    {
                        // The list of the types is long: it is read on demand (IGetFrontierTypesQCommand).
                        if( p.Group == EditorPluginReports.TypesPreview ) report.TypeCount++;
                        else report.Previews.Add( CreatePreview( pocos, p ) );
                    }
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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IOpenSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.OpenAsync( monitor, command.Folder ) );

    /// <summary>
    /// Creates a solution and opens it.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.CreateSolutionAsync( monitor, command.Folder, command.Domain, command.GlobalDomainPrefix, command.World, command.Version ) );

    /// <summary>
    /// Creates a solution in a new repository of a CKli stack and opens it.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateCKliSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.CreateCKliSolutionAsync( monitor, command.StackPath, command.WorldFolder, command.RepositoryUrl, command.Domain, command.GlobalDomainPrefix, command.World, command.Version ) );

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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppContextCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddAppContextAsync( monitor, command.Name, command.Packages.ToList(), command.AcceptAllExchangeable ) );

    /// <summary>
    /// Adds a remote to an App (and its reverse, when it is an App).
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddRemoteCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddRemoteAsync( monitor, command.AppPath, command.Name ) );

    /// <summary>
    /// Adds the missing side of a connection between two Apps.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddReverseRemoteCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddReverseRemoteAsync( monitor, command.Deployment, command.Path ) );

    /// <summary>
    /// Adds an App to an AppContext.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddAppAsync( monitor, command.AppContext, command.Party, command.Packages.ToList(), command.AcceptAllExchangeable ) );

    /// <summary>
    /// Removes an App.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveAppAsync( monitor, command.AppName ) );

    /// <summary>
    /// Removes an AppContext.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppContextCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveAppContextAsync( monitor, command.Name ) );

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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRenameCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RenameAsync( monitor, command.Path, command.NewName, command.RenameFolder ) );

    /// <summary>
    /// Renames the domain of the solution.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRenameDomainCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RenameDomainAsync( monitor, command.Domain, command.GlobalDomainPrefix ) );

    /// <summary>
    /// Gets the state.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IGetEditorStateQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.GetStateAsync( monitor, command.Deployment ) );

    /// <summary>
    /// Closes the solution.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICloseSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.CloseAsync( monitor ) );

    /// <summary>
    /// Replaces a value.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetValueCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SetValueAsync( monitor, command.Deployment, command.Path, command.Json, command.CreatePath, command.WithLeadingComments ) );

    /// <summary>
    /// Sets or removes several properties in one edit.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetValuesCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SetValuesAsync( monitor, command.Deployment, command.Values.Select( v => (v.Path, v.Json) ).ToList() ) );

    /// <summary>
    /// Sets the comment of a property (the comment of its page).
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetCommentCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SetCommentAsync( monitor, command.Deployment, command.Path, command.Comment, command.CreateSection ) );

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
    public async Task<IAppCommands> HandleAsync( IActivityMonitor monitor, IGetAppCommandsQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var d = await editor.GetAppCommandsAsync( monitor, command.Deployment, command.AppPath ).ConfigureAwait( false );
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
                c.Handler = x.Command.Handler != null ? ToPoco( x.Command.Handler ) : null;
                c.IncomingValidators.AddRange( x.Command.IncomingValidators.Select( ToPoco ) );
                c.HandlingValidators.AddRange( x.Command.HandlingValidators.Select( ToPoco ) );
                c.Configurators.AddRange( x.Command.Configurators.Select( ToPoco ) );
                c.Restorers.AddRange( x.Command.Restorers.Select( ToPoco ) );
                c.PostHandlers.AddRange( x.Command.PostHandlers.Select( ToPoco ) );
                c.Route = x.Command.Route;
                c.Remotes.AddRange( x.Command.Remotes );
                c.Clients.AddRange( x.Command.Clients );
                c.Summary = x.Summary;
                c.Package = x.Package;
                c.IsLocal = x.IsLocal;
            } ) ) );
            r.Events.AddRange( d.Events.Select( x => pocos.Create<IAppEvent>( e =>
            {
                e.Name = x.Name;
                e.Kind = x.Kind;
                e.Exposure = x.Exposure;
                e.Handlers.AddRange( x.Handlers.Select( ToPoco ) );
            } ) ) );
            r.Remotes.AddRange( d.Remotes.Select( x => pocos.Create<IAppRemote>( m =>
            {
                m.Path = x.Path;
                m.Frontier = x.Frontier;
                m.IsTemplate = x.IsTemplate;
                m.InsideSystem = x.InsideSystem;
                m.Commands.AddRange( x.Commands );
                m.Refused.AddRange( x.Refused.Select( f => $"{f.Command}: {f.Reason}" ) );
            } ) ) );
            r.Clients.AddRange( d.Clients.Select( x => pocos.Create<IAppClient>( m =>
            {
                m.Name = x.Name;
                m.Frontier = x.Frontier;
                m.Filter = x.Filter;
                m.Commands.AddRange( x.Commands );
            } ) ) );
        } );

        IAppHandler ToPoco( EditorAppCommands.Handler h ) => pocos.Create<IAppHandler>( p =>
        {
            p.Type = h.Type;
            p.Method = h.Method;
            p.Assembly = h.Assembly;
            p.Parameter = h.Parameter;
        } );
    }

    /// <summary>
    /// Gets the architecture of the System in a view.
    /// </summary>
    [CommandHandler]
    public async Task<IPartytecture> HandleAsync( IActivityMonitor monitor, IGetPartytectureQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var d = await editor.GetPartytectureAsync( monitor, command.Deployment ).ConfigureAwait( false );
        return pocos.Create<IPartytecture>( r =>
        {
            r.AppContexts.AddRange( d.AppContexts.Select( x => pocos.Create<IPartytectureAppContext>( c =>
            {
                c.Path = x.Path;
                c.Name = x.Name;
                c.RealObjects.AddRange( x.RealObjects.Select( o => pocos.Create<IPartytectureRealObject>( p =>
                {
                    p.Path = o.Path;
                    p.Name = o.Name;
                    p.Drawing = o.Drawing == null ? null : ToDrawing( o.Drawing );
                    p.AppPaths.AddRange( o.AppPaths );
                } ) ) );
                c.Parties.AddRange( x.Parties.Select( ToParty ) );
            } ) ) );
            r.Connections.AddRange( d.Connections.Select( x => pocos.Create<IPartytectureConnection>( c =>
            {
                c.From = ToEnd( x.From );
                c.To = ToEnd( x.To );
                c.ExternalName = x.ExternalName;
                c.IsOneSided = x.IsOneSided;
            } ) ) );
        } );

        IPartytectureParty ToParty( PartytecturePartyData x ) => pocos.Create<IPartytectureParty>( p =>
        {
            p.AppPath = x.AppPath;
            p.Name = x.Name;
            p.Domain = x.Domain;
            p.IsFleet = x.IsFleet;
            p.InstanceCount = x.InstanceCount;
            p.MaxInstanceCount = x.MaxInstanceCount;
            p.BuiltAt = x.BuiltAt?.ToString( "o", System.Globalization.CultureInfo.InvariantCulture );
            p.Clients.AddRange( x.Clients.Select( ToClient ) );
            p.Tenants.AddRange( x.Tenants.Select( t => pocos.Create<IPartytectureTenant>( o =>
            {
                o.Path = t.Path;
                o.Name = t.Name;
                o.IsTemplate = t.IsTemplate;
                o.MaxInstanceCount = t.MaxInstanceCount;
                o.Clients.AddRange( t.Clients.Select( ToClient ) );
                o.Badges.AddRange( t.Badges.Select( ToBadge ) );
            } ) ) );
            p.Badges.AddRange( x.Badges.Select( ToBadge ) );
        } );

        IPartytectureBadge ToBadge( PartytectureBadgeData x ) => pocos.Create<IPartytectureBadge>( b =>
        {
            b.Path = x.Path;
            b.Drawing = ToDrawing( x.Drawing );
            b.InheritedFrom = x.InheritedFrom;
        } );

        IPartytectureDrawing ToDrawing( Catalog.ReportDrawing x ) => pocos.Create<IPartytectureDrawing>( d =>
        {
            d.Shape = x.Shape;
            d.Text = x.Text;
            d.Size = x.Size;
            d.Items.AddRange( x.Items.Select( i => pocos.Create<IPartytectureDrawingItem>( o =>
            {
                o.Shape = i.Shape;
                o.Text = i.Text;
                o.Detail = i.Detail;
                o.Path = i.Path;
            } ) ) );
        } );

        IPartytectureClient ToClient( PartytectureClientData x ) => pocos.Create<IPartytectureClient>( c =>
        {
            c.Path = x.Path;
            c.Name = x.Name;
            c.Frontier = ToFrontier( x.Frontier );
            c.Badges.AddRange( x.Badges.Select( ToBadge ) );
        } );

        IPartytectureEnd ToEnd( PartytectureEndData x ) => pocos.Create<IPartytectureEnd>( e =>
        {
            e.PartyPath = x.PartyPath;
            e.RemotePath = x.RemotePath;
            e.Frontier = ToFrontier( x.Frontier );
        } );

        IPartytectureFrontier? ToFrontier( PartytectureFrontierData? x ) => x == null ? null : pocos.Create<IPartytectureFrontier>( f =>
        {
            f.Path = x.Path;
            f.Name = x.Name;
            f.IsAll = x.IsAll;
            f.Text = x.Text;
            f.Count = x.Count;
            f.IsOutdated = x.IsOutdated;
        } );
    }

    /// <summary>
    /// Gets the source files of the handlers of an App.
    /// </summary>
    [CommandHandler]
    public async Task<IAppHandlerSources> HandleAsync( IActivityMonitor monitor, IGetHandlerSourcesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var d = await editor.GetHandlerSourcesAsync( monitor, command.Deployment, command.AppPath ).ConfigureAwait( false );
        return pocos.Create<IAppHandlerSources>( r =>
        {
            r.LocalUnavailable = d.LocalUnavailable;
            r.Sources.AddRange( d.Sources.Select( x => pocos.Create<IAppHandlerSource>( s =>
            {
                s.Assembly = x.Handler.Assembly;
                s.Type = x.Handler.Type;
                s.Method = x.Handler.Method;
                s.Parameter = x.Handler.Parameter;
                s.Line = x.Line;
                s.Path = x.Path;
                // The commit of the build (the lines are the ones of this commit).
                s.Url = Catalog.SourceFileUrl.TryParse( x.Url, out var file ) ? $"{file.GetPageUrl()}#L{x.Line}" : null;
            } ) ) );
        } );
    }

    /// <summary>
    /// Opens the source file of a handler of the local code with the operating system.
    /// </summary>
    [CommandHandler]
    public Task HandleAsync( IActivityMonitor monitor, IOpenHandlerSourceCommand command, ConfiguratorEditorService editor )
        => editor.OpenHandlerSourceAsync( monitor, command.Deployment, command.AppPath, new Catalog.HandlerIdentity( command.Assembly, command.Type, command.Method, command.Parameter ) );

    /// <summary>
    /// Adds a property.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddPropertyAsync( monitor, command.Deployment, command.ObjectPath, command.Name, command.Json ) );

    /// <summary>
    /// Removes a property.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemovePropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemovePropertyAsync( monitor, command.Deployment, command.Path ) );

    /// <summary>
    /// Renames a property.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRenamePropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RenamePropertyAsync( monitor, command.Deployment, command.Path, command.NewName ) );

    /// <summary>
    /// Reverts a property of a deployment to the inherited one.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRevertPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RevertPropertyAsync( monitor, command.Deployment, command.Path ) );

    /// <summary>
    /// Locks a property.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ILockPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.LockPropertyAsync( monitor, command.Deployment, command.Path, command.Level ) );

    /// <summary>
    /// Unlocks a property.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IUnlockPropertyCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.UnlockPropertyAsync( monitor, command.Deployment, command.Path ) );

    /// <summary>
    /// Removes an entry of a "$LOCK".
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveLockEntryCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveLockEntryAsync( monitor, command.Deployment, command.ObjectPath, command.Pattern ) );

    /// <summary>
    /// Sets a development secret.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetDevSecretCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SetDevSecretAsync( monitor, command.Name, command.Value ) );

    /// <summary>
    /// Removes a development secret.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveDevSecretCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveDevSecretAsync( monitor, command.Name ) );

    /// <summary>
    /// Gets the value of a development secret.
    /// </summary>
    [CommandHandler]
    public Task<string?> HandleAsync( IGetDevSecretQCommand command, ConfiguratorEditorService editor ) => editor.GetDevSecretAsync( command.Name );

    /// <summary>
    /// Gets the items of a level.
    /// </summary>
    [CommandHandler]
    public async Task<IList<IEditorLevelItem>> HandleAsync( IActivityMonitor monitor, IGetLevelItemsQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var items = await editor.GetLevelItemsAsync( monitor, command.Deployment, command.Path, command.Kind, command.OwnerTypeName ).ConfigureAwait( false );
        return items.Select( i => pocos.Create<IEditorLevelItem>( p =>
        {
            p.TypeName = i.TypeName;
            p.State = i.State;
            p.Source = i.Source;
            p.From = i.From;
            p.InheritedOn = i.InheritedOn;
            p.ExcludedBy = i.ExcludedBy;
            p.DisabledBy = i.DisabledBy;
            p.RequiredBy = i.RequiredBy;
            p.Requires.AddRange( i.Requires );
        } ) ).ToList();
    }

    /// <summary>
    /// Gets what plugging or unplugging an item of a level changes.
    /// </summary>
    [CommandHandler]
    public async Task<IPlugImpact> HandleAsync( IActivityMonitor monitor, IGetPlugImpactQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var impact = await editor.GetPlugImpactAsync( monitor, command.Deployment, command.Path, command.Kind, command.OwnerTypeName,
                                                      command.TypeName, command.Plug, command.Chosen.ToList() ).ConfigureAwait( false );
        return pocos.Create<IPlugImpact>( p =>
        {
            foreach( var e in impact.Edits )
            {
                p.Edits.Add( pocos.Create<IPlugEdit>( x =>
                {
                    x.LevelPath = e.LevelPath;
                    x.TypeName = e.TypeName;
                    x.Name = e.Name;
                    x.Path = e.Path;
                    x.Json = e.Json;
                } ) );
            }
            foreach( var c in impact.Choices )
            {
                p.Choices.Add( pocos.Create<IPlugChoice>( x =>
                {
                    x.LevelPath = c.LevelPath;
                    x.Requirement = c.Requirement;
                    foreach( var o in c.Candidates )
                    {
                        x.Candidates.Add( pocos.Create<IPlugCandidate>( y =>
                        {
                            y.LevelPath = o.LevelPath;
                            y.TypeName = o.TypeName;
                            y.Name = o.Name;
                            y.State = o.State;
                            y.ExcludedBy = o.ExcludedBy;
                        } ) );
                    }
                } ) );
            }
        } );
    }

    /// <summary>
    /// Gets the ranked candidates of an App.
    /// </summary>
    [CommandHandler]
    public async Task<IList<IAppPackageCandidate>> HandleAsync( IActivityMonitor monitor, IGetAppPackageCandidatesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var candidates = await editor.GetAppPackageCandidatesAsync( monitor, command.AppPath ).ConfigureAwait( false );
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
            foreach( var r in c.ClosedBy )
            {
                p.ClosedBy.Add( pocos.Create<IAppPackageClosedRequirement>( x =>
                {
                    x.PackageId = r.PackageId;
                    x.Features.AddRange( r.Features );
                } ) );
            }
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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddAppPackageAsync( monitor, command.Deployment, command.AppPath, command.PackageId ) );

    /// <summary>
    /// Adds several packages to an App.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppPackagesCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddAppPackagesAsync( monitor, command.Deployment, command.AppPath, command.PackageIds.ToList() ) );

    /// <summary>
    /// Adds a client to the party of an App, with the packages that it needs.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddClientCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddClientAsync( monitor, command.AppPath, command.Name, command.PackageIds.ToList(), command.Json, command.HttpEndpointJson ) );

    /// <summary>
    /// Removes a head of an App (a PackageReference of its App project).
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveAppPackageAsync( monitor, command.Deployment, command.AppPath, command.PackageId ) );

    /// <summary>
    /// Synchronizes the engines of the Builder of an AppContext.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISyncBuilderEnginesCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SyncBuilderEnginesAsync( monitor, command.Deployment, command.AppContext ) );

    /// <summary>
    /// Adds a single type to the "Types" of an App.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAddAppTypeCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AddAppTypeAsync( monitor, command.Deployment, command.AppPath, command.TypeName ) );

    /// <summary>
    /// Gets the names that "Add a type..." suggests.
    /// </summary>
    [CommandHandler]
    public async Task<IList<string>> HandleAsync( IActivityMonitor monitor, IGetAppTypeCandidatesQCommand command, ConfiguratorEditorService editor )
        => (await editor.GetAppTypeCandidatesAsync( monitor, command.AppPath ).ConfigureAwait( false )).ToList();

    /// <summary>
    /// Gets what the frontier editor offers in "Add...".
    /// </summary>
    [CommandHandler]
    public async Task<IFrontierCandidates> HandleAsync( IActivityMonitor monitor, IGetFrontierCandidatesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var (named, commands) = await editor.GetFrontierCandidatesAsync( monitor, command.AppPath ).ConfigureAwait( false );
        return pocos.Create<IFrontierCandidates>( r =>
        {
            r.NamedFrontiers.AddRange( named.Select( x => pocos.Create<INamedFrontier>( f =>
            {
                f.Name = x.Name;
                f.Types.AddRange( x.Types );
                f.ExcludedTypes.AddRange( x.ExcludedTypes );
            } ) ) );
            r.Commands.AddRange( commands.Select( x => pocos.Create<IFrontierCommand>( c =>
            {
                c.Name = x.Name;
                c.TypeName = x.TypeName;
                c.Assembly = x.Assembly;
                c.Exposure = x.Exposure;
                c.Summary = x.Summary;
            } ) ) );
        } );
    }

    /// <summary>
    /// Gets all the Poco types of a frontier.
    /// </summary>
    [CommandHandler]
    public async Task<IList<IEditorReportPreview>> HandleAsync( IGetFrontierTypesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var types = await editor.GetFrontierTypesAsync( command.Path ).ConfigureAwait( false );
        return types.Select( t => CreatePreview( pocos, t ) ).ToList();
    }

    static IEditorReportPreview CreatePreview( PocoDirectory pocos, Catalog.ReportPreview p ) => pocos.Create<IEditorReportPreview>( preview =>
    {
        preview.Group = p.Group;
        preview.Text = p.Text;
        preview.Detail = p.Detail;
        preview.Path = p.Path;
        preview.Fix = p.Fix;
        preview.FixArgument = p.FixArgument;
    } );

    /// <summary>
    /// Gets what the "Types" of a client offers in "Add..." (DS4).
    /// </summary>
    [CommandHandler]
    public async Task<IList<IClientTypeCandidate>> HandleAsync( IActivityMonitor monitor, IGetClientTypeCandidatesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var types = await editor.GetClientTypeCandidatesAsync( monitor, command.AppPath ).ConfigureAwait( false );
        return types.Select( x => pocos.Create<IClientTypeCandidate>( c =>
        {
            c.Name = x.Name;
            c.TypeName = x.TypeName;
            c.Features.AddRange( x.Features );
        } ) ).ToList();
    }

    /// <summary>
    /// Removes an entry of a list of type names (a client's "Types" or "ExcludedTypes").
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveEntryCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveEntryAsync( monitor, command.Deployment, command.Path, command.Entry ) );

    /// <summary>
    /// Removes an entry of the "Types" of an App.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRemoveAppTypeCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RemoveAppTypeAsync( monitor, command.Deployment, command.AppPath, command.Entry ) );

    /// <summary>
    /// Excludes a package or a type from an App.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IExcludeAppPackageCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.ExcludeAppPackageAsync( monitor, command.Deployment, command.AppPath, command.Entry, command.Requirers.ToList() ) );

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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IIncludeAgainCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.IncludeAgainAsync( monitor, command.Deployment, command.AppPath, command.Entry ) );

    /// <summary>
    /// Creates a deployment.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICreateDeploymentCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.CreateDeploymentAsync( monitor, command.Name, command.Base, command.WriteValuesPerDeployment ) );

    /// <summary>
    /// Checks the saved configuration with the builders.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ICheckSolutionCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.CheckAsync( monitor, command.Deployment ) );

    /// <summary>
    /// Sets the source of the catalog of the document.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISetCatalogSourceCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SetCatalogSourceAsync( monitor, command.Deployment, command.World, command.Version ) );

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
                    p.RetiredSince = c.RetiredSince;
                    p.RetiredReason = c.RetiredReason;
                } ) );
            }
        } );
    }

    /// <summary>
    /// Lists the profiles of a branch of the World of the solution (by default the branch of its profile).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="command">The command.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="pocos">The Poco directory.</param>
    /// <returns>The profiles.</returns>
    [CommandHandler]
    public async Task<IList<IProfileInfo>> HandleAsync( IActivityMonitor monitor, IGetSolutionProfilesQCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
    {
        var r = await editor.GetSolutionProfilesAsync( monitor, command.Branch ).ConfigureAwait( false )
                ?? throw new CKException( "Unable to list the profiles of the World of the solution (see the logs)." );
        return r.Profiles.Select( p => pocos.Create<IProfileInfo>( i => ConfiguratorCatalogHandlers.Fill( i, p ) ) ).ToList();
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
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IChangeProfileCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.ChangeProfileAsync( monitor, command.Deployment, command.World, command.Version ) );

    /// <summary>
    /// Aligns the versions of the packages of the profile that the projects reference.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="command">The command.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="pocos">The Poco directory.</param>
    /// <returns>The state.</returns>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IAlignPackageVersionsCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.AlignPackageVersionsAsync( monitor, command.Deployment, command.Project ) );

    /// <summary>
    /// Undoes the last edit.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IUndoCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.UndoAsync( monitor ) );

    /// <summary>
    /// Redoes the last undone edit.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IRedoCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.RedoAsync( monitor ) );

    /// <summary>
    /// Saves the document.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, ISaveCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.SaveAsync( monitor, command.Deployment, command.Overwrite ) );

    /// <summary>
    /// Reloads the file.
    /// </summary>
    [CommandHandler]
    public Task<IEditorState> HandleAsync( IActivityMonitor monitor, IReloadCommand command, ConfiguratorEditorService editor, PocoDirectory pocos )
        => RunAsync( monitor, pocos, editor, command, () => editor.ReloadAsync( monitor, command.Deployment ) );
}
