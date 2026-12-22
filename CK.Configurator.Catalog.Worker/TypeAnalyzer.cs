using CK.CodeGen;
using CK.Core;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace CK.Configurator.Catalog.Worker;

/// <summary>
/// Reads what an assembly declares for the configurator.
/// <para>
/// The attributes of CK.Abstractions (the configurable types, the configuration declarations) are known
/// types; the topology is read by <see cref="ResPackageRelationReader"/> (the rules and the checks of the ResourceSpace).
/// The others are read by their name: the ones of the packages that the analyzer doesn't reference (CK.TypeScript's
/// <c>[TypeScriptPackage]</c>, CK.Cris' commands) and <c>[PartyClientFact]</c> (an older profile has it in
/// CK.AppIdentity.PartyClient).
/// </para>
/// <para>
/// The configuration model of a type (designated by its constructor, see <see cref="ConfigurationOwner"/>; by its base
/// type for a feature driver, <c>ApplicationIdentityFeatureDriver&lt;TModel&gt;</c>) gives its JSON Schema:
/// <see cref="ConfigurationModelSchema"/> on the description of the model, built by reflection
/// (<see cref="ConfigurationModelDescription.TryGet"/>; its documentation from the Xml documentation file of the package).
/// </para>
/// <para>
/// The Xml documentation of a type (the ".xml" file next to its assembly: the worker project copies the documentation
/// files of the packages) is read by CK.CodeGen's <see cref="XmlDocumentationReader"/> and its &lt;summary&gt; and
/// &lt;remarks&gt; are converted to Markdown by its <see cref="DocumentationTextBuilder"/>.
/// </para>
/// <para>
/// The source files of a type and of its configuration model are found in the PDB of their assembly
/// (<see cref="SourceLocator"/>).
/// </para>
/// </summary>
sealed class TypeAnalyzer
{
    const string _partyClientFact = "CK.AppIdentity.PartyClientFactAttribute";
    const string _typeScriptPackage = "CK.TypeScript.TypeScriptPackageAttribute";
    const string _abstractCommand = "CK.Cris.IAbstractCommand";
    const string _commandPart = "CK.Cris.ICommandPart";
    const string _internal = "CK.Cris.InternalAttribute";
    const string _private = "CK.Cris.PrivateAttribute";
    const string _externalName = "CK.Core.ExternalNameAttribute";
    const string _configurableOption = "CK.Core.IConfigurableOption`1";
    const string _partyComponentAbstraction = "CK.AppIdentity.IPartyComponentAbstraction";
    // Read by name: an older CK.ResourceSpace.Abstractions (in an older profile) doesn't have it.
    const string _centralKey = "CK.Core.CentralConfigurationKeyAttribute";
    // Read by name: an older CK.Abstractions doesn't have it.
    const string _spaceKind = "CK.Core.ISpaceKindAttribute";
    // A feature driver designates the model of its feature by its base type (CK.AppIdentity, not referenced).
    const string _featureDriver = "CK.AppIdentity.ApplicationIdentityFeatureDriver`1";
    const string _staticFeatureDriver = "CK.AppIdentity.ApplicationIdentityStaticFeatureDriver`1";

    readonly GlobalTypeCache _typeCache;
    readonly Dictionary<object, object?> _documentationCache;
    readonly SourceLocator _sources;
    bool _success;

    /// <summary>
    /// Initializes a new analyzer.
    /// </summary>
    /// <param name="typeCache">The type cache.</param>
    /// <param name="localAssemblies">The names of the local assemblies (the local code): their types have their local source path.</param>
    public TypeAnalyzer( GlobalTypeCache typeCache, IReadOnlySet<string>? localAssemblies = null )
    {
        _typeCache = typeCache;
        _documentationCache = new Dictionary<object, object?>();
        _sources = new SourceLocator( localAssemblies );
        _success = true;
    }

    /// <summary>
    /// Gets whether no error occurred.
    /// </summary>
    public bool Success => _success;

    public AssemblyAnalysis Analyze( IActivityMonitor monitor, CachedAssembly assembly )
    {
        var kind = assembly.Kind;
        var role = kind.IsEngine()
                    ? AssemblyRole.Engine
                    : kind.IsModel()
                        ? AssemblyRole.Model
                        : kind.IsModelDefiner()
                            ? AssemblyRole.ModelDefiner
                            : AssemblyRole.Basic;
        var types = new List<TypeAnalysis>();
        if( role == AssemblyRole.Model )
        {
            foreach( var t in GetModelTypes( assembly, _typeCache ).OrderBy( t => t.Type.FullName, StringComparer.Ordinal ) )
            {
                var a = AnalyzeType( monitor, t );
                if( a != null ) types.Add( a );
            }
        }
        // The assembly declarations: read on any assembly (an engine declares the structure it reads).
        var perDeployment = new List<string>();
        var centralKeys = new List<CentralKey>();
        var anchors = new List<HostSection>();
        foreach( var a in assembly.CustomAttributes )
        {
            if( a.AttributeType == typeof( ConfigurationPerDeploymentAttribute ) )
            {
                perDeployment.Add( (string)a.ConstructorArguments[0].Value! );
            }
            else if( typeof( ConfigurationHostSectionAttribute ).IsAssignableFrom( a.AttributeType ) )
            {
                // A host section: free JSON, an external JSON Schema, or a model (ConfigurationHostSection<TModel>).
                var model = a.AttributeType.IsGenericType ? a.AttributeType.GetGenericArguments()[0] : null;
                anchors.Add( new HostSection( (string)a.ConstructorArguments[0].Value!,
                                              (string?)GetNamed( a, nameof( ConfigurationHostSectionAttribute.SchemaUri ) ),
                                              model?.FullName,
                                              model != null ? GetSchema( monitor, model, model ) : null ) );
            }
            else if( a.AttributeType.FullName == _centralKey )
            {
                var patterns = GetNamed( a, "PerDeployment" ) is IReadOnlyCollection<CustomAttributeTypedArgument> p
                                ? p.Select( v => (string)v.Value! ).ToList()
                                : [];
                centralKeys.Add( new CentralKey( (string)a.ConstructorArguments[0].Value!, patterns ) );
            }
        }
        return new AssemblyAnalysis
        {
            Name = assembly.Name,
            Role = role,
            RequiredEngines = assembly.RequiredEngines.Select( e => new RequiredEngine( e.Name, e.VersionRange ) ).ToList(),
            Types = types,
            PerDeployment = perDeployment,
            CentralKeys = centralKeys,
            HostSections = anchors
        };
    }

    /// <summary>
    /// Gets the types of a model: its type set (its [RegisterCKType]/[ExcludeCKType] applied) when the assembly cache
    /// computed it, its exported types otherwise (a model that no head uses).
    /// </summary>
    /// <param name="assembly">The model assembly.</param>
    /// <param name="typeCache">The type cache.</param>
    /// <returns>The types of the model.</returns>
    public static IEnumerable<ICachedType> GetModelTypes( CachedAssembly assembly, GlobalTypeCache typeCache )
    {
        return assembly.Types != null
                ? assembly.Types.AllTypes.Where( t => t.Assembly == assembly )
                : assembly.Assembly.GetExportedTypes().Select( typeCache.Get );
    }

    TypeAnalysis? AnalyzeType( IActivityMonitor monitor, ICachedType t )
    {
        var type = t.Type;
        if( type.FullName == null ) return null;
        // A command interface is analyzed even when it is abstract (a definer: a command part, a base like
        // ICommandTargetParty): the exposure of a family is the most restrictive one of all its interfaces.
        bool isCommandInterface = type.IsInterface
                                  && t.Interfaces.Any( i => i.Type.FullName == _abstractCommand || i.Type.FullName == _commandPart );
        bool isAbstract = t.IsTypeDefiner || t.IsSuperTypeDefiner;
        if( isAbstract && !isCommandInterface ) return null;

        ConfigurableType? configurable = null;
        if( !t.TryGetConfigurableType( monitor, out var c ) )
        {
            _success = false;
        }
        else if( c != null )
        {
            // Only a configurable package (a feature, an option) has an activation: opt-in or opt-out.
            var configurableKind = WithoutAttributeSuffix( c.GetType().Name );
            configurable = new ConfigurableType( configurableKind, c.Name, c is IConfigurablePackageAttribute { OptOut: true }, GetParentSectionKind( type, configurableKind, c ), c.SectionKey, GetSpace( c ) );
        }

        // A configurable real object or singleton: its name is read on the base that declares it (the attributes are
        // inherited). The type that declares it is the configurable type (it has no activation), a specialization has
        // its name.
        string? realObject = type.GetCustomAttribute<ConfigurableRealObjectAttribute>( inherit: true )?.Name;
        string? singleton = type.GetCustomAttribute<ConfigurableSingletonAttribute>( inherit: true )?.Name;
        List<ConfigurationLock>? locks = null;
        List<SecretDeclaration>? secrets = null;
        List<string>? perDeployment = null;
        List<TypeRelation>? relations = null;
        List<ClientFact>? facts = null;
        TypeScriptPackage? typeScriptPackage = null;
        bool isInternal = false;
        bool isPrivate = false;
        string? externalName = null;
        var modelType = GetModelType( monitor, type );

        foreach( var a in t.AttributesData )
        {
            var aType = a.AttributeType;
            if( aType == typeof( ConfigurationLockAttribute ) )
            {
                (locks ??= []).Add( new ConfigurationLock( (string)a.ConstructorArguments[0].Value!,
                                                           ((ConfigurationLevel)(int)a.ConstructorArguments[1].Value!).ToString(),
                                                           (string?)GetNamed( a, "Value" ) ) );
            }
            else if( aType == typeof( ConfigurationPerDeploymentAttribute ) )
            {
                // The kind-and-path form: a restriction of the section of the type by where it is.
                (perDeployment ??= []).Add( (string)a.ConstructorArguments[0].Value! );
            }
            else if( aType.FullName == _partyClientFact )
            {
                (facts ??= []).Add( new ClientFact( (string)a.ConstructorArguments[0].Value!,
                                                    a.ConstructorArguments.Count > 1 ? (string?)a.ConstructorArguments[1].Value ?? "" : "" ) );
            }
            else if( aType.FullName == _internal )
            {
                isInternal = true;
            }
            else if( aType.FullName == _private )
            {
                isPrivate = true;
            }
            else if( IsOrSpecializes( aType, _externalName ) )
            {
                externalName = (string?)a.ConstructorArguments[0].Value;
            }
            else if( IsOrSpecializes( aType, _typeScriptPackage ) )
            {
                typeScriptPackage = new TypeScriptPackage( WithoutAttributeSuffix( aType.Name ),
                                                           GetNamed( a, "IsOptional" ) is true,
                                                           (string?)GetNamed( a, "TypeScriptFolder" ) );
            }
        }
        // The space kinds of its own attributes (and the ones that they extend).
        var spaces = t.AttributesData.SelectMany( a => a.AttributeType.GetInterfaces() )
                                     .Where( IsSpaceKind )
                                     .Select( i => i.FullName! )
                                     .Distinct()
                                     .Order( StringComparer.Ordinal )
                                     .ToList();
        // The relations: read by the reader of the ResourceSpace (the rules and the checks of the space).
        var relationCollector = new RelationCollector();
        if( !ResPackageRelationReader.Read( monitor, t, ref relationCollector ) ) _success = false;
        // The types that come with this one ([AlsoRegisterType], [OptionalAlsoRegisterType]): the impact and the checks
        // of the editor know them.
        foreach( var also in t.AlsoRegisterTypes ) relationCollector.Add( "AlsoRegisterType", also, isOptional: false );
        foreach( var also in t.OptionalAlsoRegisterTypes ) relationCollector.Add( "AlsoRegisterType", also, isOptional: true );
        relations = relationCollector.Relations;

        // The levels of its own properties ([Compile], [Init], [Run]).
        List<PropertyLevel>? levels = null;
        foreach( var p in type.GetProperties( BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly ) )
        {
            if( p.GetCustomAttribute<ConfigurationLevelAttribute>( inherit: true ) is { } level )
            {
                (levels ??= []).Add( new PropertyLevel( p.Name, level.Level.ToString() ) );
            }
        }

        CommandDeclaration? command = null;
        if( isCommandInterface )
        {
            command = new CommandDeclaration( isAbstract,
                                              // A generic base (ICommand<TResult>) by its C# name: its full name is assembly qualified.
                                              t.DirectInterfaces.Select( i => i.Type.IsGenericType ? i.CSharpName : i.Type.FullName ?? i.CSharpName ).ToList(),
                                              isPrivate ? "Private" : isInternal ? "Internal" : "Public",
                                              externalName?.Trim() );
        }

        List<string>? optionOwners = null;
        List<string>? abstractions = null;
        foreach( var i in t.Interfaces )
        {
            if( i.Type.IsGenericType && i.Type.GetGenericTypeDefinition().FullName == _configurableOption )
            {
                var owner = i.Type.GetGenericArguments()[0].FullName;
                if( owner != null ) (optionOwners ??= []).Add( owner );
            }
            // A party component abstraction (as the engine of CK.AppIdentity finds them): an interface that extends
            // IPartyComponentAbstraction.
            else if( i.Type.FullName is { } name && name != _partyComponentAbstraction
                     && i.Type.GetInterfaces().Any( x => x.FullName == _partyComponentAbstraction ) )
            {
                (abstractions ??= []).Add( name );
            }
        }

        var groupKind = typeof( IResourcePackage ).IsAssignableFrom( type )
                            ? ResourceGroupKind.Package
                            : typeof( IResourceGroup ).IsAssignableFrom( type )
                                ? ResourceGroupKind.Group
                                : ResourceGroupKind.None;

        var kinds = GetKinds( type );
        if( configurable == null && singleton == null && realObject == null && locks == null && secrets == null && perDeployment == null
            && relations == null && facts == null && typeScriptPackage == null && levels == null && command == null
            && optionOwners == null && abstractions == null && modelType == null
            && groupKind == ResourceGroupKind.None && kinds == CKomposableKinds.None )
        {
            return null;
        }
        var documentation = XmlDocumentationReader.GetDocumentationFor( monitor, type, _documentationCache );
        var description = modelType != null ? GetDescription( monitor, type, modelType ) : null;
        var schema = description != null ? ConfigurationModelSchema.ToJsonSchema( description ) : null;
        // The secrets and the values per deployment of its model (properties of the model: a ConfigurationSecretValue,
        // a [ConfigurationPerDeployment]) are where the section of the type is: the kind of its anchors, then the path in
        // the section ("Party:Urls"), as the kind-and-path form. A configurable singleton's section is the root key of
        // each App ("Singleton:Remotes:*:Address"), a configurable real object's the root key of each AppContext
        // ("RealObject:DefaultDatabaseConnectionString"): both are found by their name.
        var anchorKind = configurable?.ParentSectionKind
                         ?? (singleton != null ? "Singleton" : realObject != null ? "RealObject" : null);
        if( description != null && anchorKind != null )
        {
            foreach( var s in description.GetSecrets() ) (secrets ??= []).Add( new SecretDeclaration( $"{anchorKind}:{s.Path}", s.IsOptional, s.DevDefault ) );
            foreach( var p in description.GetPerDeploymentPaths() ) (perDeployment ??= []).Add( $"{anchorKind}:{p}" );
        }
        var source = _sources.GetSource( monitor, type );
        var modelSource = modelType != null ? _sources.GetSource( monitor, modelType ) : default;
        return new TypeAnalysis
        {
            FullName = type.FullName,
            CSharpName = t.CSharpName,
            ResourceGroup = groupKind,
            Kinds = kinds,
            Configurable = configurable,
            Singleton = singleton,
            RealObject = realObject,
            Locks = (IReadOnlyList<ConfigurationLock>?)locks ?? [],
            Secrets = (IReadOnlyList<SecretDeclaration>?)secrets ?? [],
            PerDeployment = (IReadOnlyList<string>?)perDeployment ?? [],
            PropertyLevels = (IReadOnlyList<PropertyLevel>?)levels ?? [],
            Relations = (IReadOnlyList<TypeRelation>?)relations ?? [],
            Facts = (IReadOnlyList<ClientFact>?)facts ?? [],
            OptionOwners = (IReadOnlyList<string>?)optionOwners ?? [],
            Abstractions = abstractions?.Order( StringComparer.Ordinal ).ToList() ?? [],
            TypeScriptPackage = typeScriptPackage,
            Spaces = spaces,
            Command = command,
            ConfigurationModel = modelType?.FullName,
            ConfigurationSchema = schema,
            SourceUrl = source.Url,
            SourcePath = source.Path,
            ConfigurationModelSourceUrl = modelSource.Url,
            ConfigurationModelSourcePath = modelSource.Path,
            Summary = ToMarkdown( documentation?.Element( "summary" ) ),
            Remarks = ToMarkdown( documentation?.Element( "remarks" ) )
        };
    }

    // What makes a type a CKomposable Type (the definers are not analyzed): a configuration model is a class.
    static CKomposableKinds GetKinds( Type type )
    {
        var kinds = CKomposableKinds.None;
        if( typeof( IRealObject ).IsAssignableFrom( type ) ) kinds |= CKomposableKinds.RealObject;
        if( typeof( IAutoService ).IsAssignableFrom( type ) ) kinds |= CKomposableKinds.AutoService;
        if( type.IsInterface && typeof( IPoco ).IsAssignableFrom( type ) ) kinds |= CKomposableKinds.Poco;
        if( typeof( IResourceGroup ).IsAssignableFrom( type ) ) kinds |= CKomposableKinds.ResourceGroup;
        if( type.IsClass && typeof( IConfigurationModel ).IsAssignableFrom( type ) ) kinds |= CKomposableKinds.ConfigurationModel;
        return kinds;
    }

    // The configuration model of a type (its one configuration): a feature driver designates it by its base type, any
    // other type by its construction (ConfigurationOwner: the rule of CK.ConfigurationReader, written once).
    Type? GetModelType( IActivityMonitor monitor, Type type )
    {
        for( var b = type.BaseType; b != null; b = b.BaseType )
        {
            if( b.IsGenericType && b.GetGenericTypeDefinition().FullName is _featureDriver or _staticFeatureDriver )
            {
                return b.GetGenericArguments()[0];
            }
        }
        if( !type.IsClass || type.IsAbstract ) return null;
        try
        {
            if( ConfigurationOwner.TryGet( type, out var modelType, out var error ) )
            {
                // A model is its own model: it is configured as such when it is a configurable singleton
                // ([ConfigurableSingleton], inherited: GlobalizationConfiguration) or a configurable real object
                // ([ConfigurableRealObject], inherited: SqlServerConfiguration). A plain model is the configuration of
                // other types, not a configurable type.
                return modelType == type
                       && !type.IsDefined( typeof( ConfigurableSingletonAttribute ), inherit: true )
                       && !type.IsDefined( typeof( ConfigurableRealObjectAttribute ), inherit: true )
                        ? null
                        : modelType;
            }
            monitor.Warn( $"Invalid configuration of '{type:N}'. {error}" );
        }
        catch( Exception ex )
        {
            monitor.Warn( $"Unable to read the configuration of '{type:N}'.", ex );
        }
        return null;
    }

    // The generated description of a model (its static ModelDescription): its JSON Schema, its secrets and its values
    // per deployment.
    ConfigurationModelDescription? GetDescription( IActivityMonitor monitor, Type type, Type modelType )
    {
        try
        {
            if( ConfigurationModelDescription.TryGet( modelType, out var d, out var error ) )
            {
                return d;
            }
            monitor.Warn( $"The schema of the configuration of '{type:N}' is unknown. {error}" );
        }
        catch( Exception ex )
        {
            monitor.Warn( $"Unable to get the schema of the configuration model '{modelType:N}' of '{type:N}'.", ex );
        }
        return null;
    }

    // The schema of the model of a host section.
    JsonObject? GetSchema( IActivityMonitor monitor, Type type, Type modelType )
    {
        var d = GetDescription( monitor, type, modelType );
        return d != null ? ConfigurationModelSchema.ToJsonSchema( d ) : null;
    }

    // A space kind (CK.TypeCache's CachedTypeExtensions.IsSpaceKind, by name): an interface that extends ISpaceKindAttribute
    // and only space kinds (a pure marker).
    static bool IsSpaceKind( Type t ) => t.IsInterface
                                         && t.FullName != _spaceKind
                                         && t.GetInterfaces().Any( b => b.FullName == _spaceKind )
                                         && t.GetInterfaces().All( b => b.FullName == _spaceKind || IsSpaceKind( b ) );

    // The space of a client feature (PartyClientFeatureAttribute.Space, read by name: an older profile doesn't have it):
    // its space kind, then the ones that it extends. Null when it declares none (or not a space kind: the build reports it).
    static IReadOnlyList<string>? GetSpace( IConfigurableTypeAttribute c )
    {
        if( c.GetType().GetProperty( "Space" )?.GetValue( c ) is not Type space || !IsSpaceKind( space ) ) return null;
        return [space.FullName!, .. space.GetInterfaces().Where( IsSpaceKind ).Select( i => i.FullName! ).Order( StringComparer.Ordinal )];
    }

    // The kind of the slots that a configurable type fills (the kind of the anchors where its section is, as the App
    // builder places its secrets and its values per deployment): its attribute's ParentSectionKind; an option is in the slots of
    // its owner (the kind of the owner's attribute). A configurable singleton or real object fills no slot.
    static string? GetParentSectionKind( Type type, string kind, IConfigurableTypeAttribute c )
    {
        if( c.ParentSectionKind != null ) return c.ParentSectionKind;
        var owner = type.GetInterfaces()
                        .Where( i => i.IsGenericType && i.GetGenericTypeDefinition().FullName == _configurableOption )
                        .Select( i => i.GetGenericArguments()[0] )
                        .FirstOrDefault();
        if( owner == null ) return null;
        var ownerAttribute = owner.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault();
        return ownerAttribute?.ParentSectionKind ?? (kind.Contains( "Client", StringComparison.Ordinal ) ? "Client" : "Party");
    }

    static string? ToMarkdown( XElement? e )
    {
        if( e == null ) return null;
        var text = new DocumentationTextBuilder().AppendLinesFromXElement( e ).ToString();
        return text.Length == 0 ? null : text;
    }

    static object? GetNamed( CustomAttributeData a, string name )
    {
        foreach( var n in a.NamedArguments )
        {
            if( n.MemberName == name ) return n.TypedValue.Value;
        }
        return null;
    }

    static bool IsOrSpecializes( Type? t, string fullName )
    {
        while( t != null )
        {
            if( t.FullName == fullName ) return true;
            t = t.BaseType;
        }
        return false;
    }

    static string WithoutAttributeSuffix( string name )
    {
        int i = name.IndexOf( '`' );
        if( i >= 0 ) name = name[..i];
        return name.EndsWith( "Attribute", StringComparison.Ordinal ) ? name[..^"Attribute".Length] : name;
    }

    struct RelationCollector : IResPackageRelationVisitor
    {
        public List<TypeRelation>? Relations;

        public void OnPackage( IActivityMonitor monitor, ResPackageDescriptor.Ref package )
        {
            (Relations ??= []).Add( new TypeRelation( "Package", package.FullName!, false ) );
        }

        public void OnRelation( IActivityMonitor monitor, ResRelationKind kind, ResPackageDescriptor.Ref target )
        {
            (Relations ??= []).Add( new TypeRelation( kind.ToString(), target.FullName!, target.IsOptional ) );
        }

        public void Add( string kind, ICachedType target, bool isOptional )
        {
            if( target.Type.FullName is string name ) (Relations ??= []).Add( new TypeRelation( kind, name, isOptional ) );
        }
    }
}
