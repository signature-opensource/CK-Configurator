<!-- Generated from Configurator.Builder/ckonf.json: do not edit. -->
# The App '$Configurator'

Its run time configuration is `appsettings.json`; this document describes it from its content and its compile time choices.

## The projects

- The App: `../Configurator.App`
- The Builder: `../Configurator.Builder`

## The type set

The types of the packages of the App project (discovered from its folder).

## The configurable types by package

| Package | Configurable types |
|---|---|
| CK.AppIdentity | DevRunningStatus |
| CK.AppIdentity.Configuration | AppIdentity |
| CK.AppIdentity.HttpEndpoint | ForwardedHeaders, HttpEndpoint |
| CK.AppIdentity.PartyClient | PartyClient |
| CK.Configurator | Configurator |
| CK.Cris.Executor | CrisExecutionHost |
| CK.TS.Angular | NgApp |
| CK.TS.AspNet.Clients | Hosting, StaticFiles |
| CK.TypeScript | TypeScript |

## The singletons

### Singleton `AppIdentity`

Package: `CK.AppIdentity.Configuration`, type: `CK.AppIdentity.AppIdentityConfiguration`

| Key | Value |
|---|---|
| FullName | `CK/$Configurator/#Dev` |
| DomainName | *(none)* *(default)* |
| PartyName | *(none)* *(default)* |
| EnvironmentName | *(none)* *(default)* |
| Local | `{"PublicUrl":null,"DefaultAssembly":null,"Assemblies":null,"Features":{"HttpEndpoint":{"Key":"HttpEndpoint","Path":"ckonf:App:AppIdentity:Local:HttpEndpoint","Value":null},"PartyClient":{"Key":"PartyClient","Path":"ckonf:App:AppIdentity:Local:PartyClient","Value":null}}}` |
| Remotes | `{}` *(default)* |
| Tenants | `{}` *(default)* |
| StoreRootPath | *(none)* *(default)* |
| TrashBinRetention | `7.00:00:00` *(default)* |
| StrictConfigurationMode | *(none)* *(default)* |

### Singleton `Configurator`

Package: `CK.Configurator`, type: `CK.Configurator.ConfiguratorConfiguration`

| Key | Value |
|---|---|
| CacheRoot | *(none)* *(default)* |
| AnalyzerProject | `CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj` |

### Singleton `CrisExecutionHost`

Package: `CK.Cris.Executor`, type: `CK.Cris.CrisExecutionHostConfiguration`

| Key | Value |
|---|---|
| ParallelRunnerCount | `1` *(default)* |

## The party '$Configurator'

- Full name: `CK/$Configurator/#Dev`

### Feature `HttpEndpoint`

Package: `CK.AppIdentity.HttpEndpoint`

### Feature `PartyClient`

Package: `CK.AppIdentity.PartyClient`

## The client 'App' of '$Configurator'

### Client feature `TypeScript`

Package: `CK.TypeScript`

Build time:

| Key | Value |
|---|---|
| TargetProjectPath | *(none)* *(default)* |
| DefaultTypeScriptVersion | *(none)* *(default)* |
| IntegrationMode | *(none)* *(default)* |
| InstallYarn | *(none)* *(default)* |
| GitIgnoreCKGenFolder | *(none)* *(default)* |
| AutoInstallJest | *(none)* *(default)* |
| EnableTSProjectReferences | *(none)* *(default)* |
| DefaultCulture | *(none)* *(default)* |
| ActiveCultures | *(none)* *(default)* |
| TypeFilterName | *(none)* *(default)* |
| Barrels | *(none)* *(default)* |
| Types | *(none)* *(default)* |
| ProjectPath | *(none)* *(default)* |
| Facts | `{}` *(default)* |

### Client feature `NgApp`

Package: `CK.TS.Angular`

Build time:

| Key | Value |
|---|---|
| RequestPath | `/` |
| DevServerPort | `4500` |

### Client feature `Hosting`

Package: `CK.TS.AspNet.Clients`

## The other root keys

The App owns none of them (no configurable type, no structural key): they are the sections that its host reads.

`Logging`, `CK-Monitoring`
