import { Component, computed, DestroyRef, effect, ElementRef, HostListener, inject, signal, untracked, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faBars, faDiagramProject, faDownLeftAndUpRightToCenter, faHouse, faLink, faPen, faPlus, faThumbtack, faUpRightAndDownLeftFromCenter, faXmark } from '@fortawesome/free-solid-svg-icons';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { NzAlertModule } from 'ng-zorro-antd/alert';
import { NzBadgeModule } from 'ng-zorro-antd/badge';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { NzContextMenuService, NzDropdownMenuComponent, NzDropdownModule } from 'ng-zorro-antd/dropdown';
import { NzMenuModule } from 'ng-zorro-antd/menu';
import { NzModalModule, NzModalService } from 'ng-zorro-antd/modal';
import { NzRadioModule } from 'ng-zorro-antd/radio';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzSelectModule } from 'ng-zorro-antd/select';
import { NzSplitterModule } from 'ng-zorro-antd/splitter';
import { NzSwitchModule } from 'ng-zorro-antd/switch';
import { NzTagModule } from 'ng-zorro-antd/tag';
import { NzTooltipModule } from 'ng-zorro-antd/tooltip';
import {
    AddAppCommand, AddAppContextCommand, AddClientCommand, newClient, NewClientKind, AddRemoteCommand, AddReverseRemoteCommand, AlignPackageVersionsCommand, ChangeProfileCommand, GetProfileChangeImpactQCommand, ProfileImpact, ProfileChange, AddAppPackageCommand, SyncBuilderEnginesCommand, AddPropertyCommand, CKliStacks, CKliWorld, CreateCKliSolutionCommand, CreateSolutionCommand,
    PartytectureView,
    AppCommands, CrisHandling, GetAppCommandsQCommand, FrontierBuild,
    GetCKliStacksQCommand, GetCKliWorldQCommand, RemoveAppCommand, RemoveAppContextCommand, EditorAppProjects, GetRenameImpactQCommand, GetDomainRenameImpactQCommand, GetValueTextQCommand, OpenSolutionItemCommand, RenameCommand, RenameDomainCommand, RenameImpact, AppPackageCandidate, AppPackageImpact, AddAppPackagesCommand, GetAppPackagesImpactQCommand, CatalogSource,
    ActivityIndicator, Breadcrumb, BreadcrumbItem, CatalogSourcePicker, CheckSolutionCommand, CloseSolutionCommand, ConfigurableTypeInfo, CreateDeploymentCommand, EditorApp,
    EditorConnection, EditorDocument, EditorNode, EditorParty, EditorProblem, EditorSectionReport, EditorState, GetAppPackageCandidatesQCommand, GetLevelItemsQCommand, EditorLevelItem,
    GetAppPackageImpactQCommand, GetEditorStateQCommand, HttpCrisEndpoint, LockPropertyCommand,
    MarkdownComponent, ModelForm, OpenSolutionCommand, pickFolderAsync, RedoCommand, ReloadCommand, RemoveAppPackageCommand,
    RemoveAppTypeCommand, RemoveEntryCommand, RemoveLockEntryCommand, RemovePropertyCommand, RevertPropertyCommand, SaveCommand, SetCatalogSourceCommand, SetCommentCommand, SetValueCommand, SetValuesCommand, PropertyValue, GetPlugImpactQCommand, PlugImpact, PlugEdit, PlugChoice, PlugCandidate, UndoCommand,
    UnlockPropertyCommand, GetPackageQCommand, SetDevSecretCommand, RemoveDevSecretCommand, GetDevSecretQCommand,
    RenamePropertyCommand, ModelSchema, ModelProperty, JsonSchema,
    GetSolutionProfilesQCommand, ProfileInfo, GetBranchesQCommand, BranchInfo,
    crisFrontierModel, FrontierCandidates, GetFrontierCandidatesQCommand, GetFrontierTypesQCommand, EditorReportPreview, ClientTypeCandidate, GetClientTypeCandidatesQCommand, ClientTypeOffer
} from '@local/ck-gen';

/**
 * What the model of its owner says of a property (D1-D3, see EditorPage.shapes): a typed property is the owner of its
 * model; an untyped one inside a model is folded into the page of its owner when it is flat (ModelSchema.isFlat).
 */
export interface NodeShape {
    /** The path of the configurable type whose model holds the property (the property itself for a typed one). */
    readonly owner: string;
    /** The model of the owner. */
    readonly schema: ModelSchema;
    /**
     * The names that lead from the root of the model of the owner to the model of the value of the property (the
     * submodel of the form of its page): the names of the properties, the names of the entries skipped.
     */
    readonly submodel: ReadonlyArray<string>;
    /** The property of the model (none for the owner, an entry of a dictionary or its "Defaults"). */
    readonly property?: ModelProperty;
    /** The model of its children: a nested model, the root of the owner, or the model of an entry. */
    readonly childModel?: JsonSchema;
    /** The dictionary whose entries are its children. */
    readonly dictionary?: ModelProperty;
    /** Whether it is an entry of a dictionary. */
    readonly isEntry: boolean;
    /** Whether it leaves the tree: it is edited in the page of its owner (D3). */
    folded: boolean;
    /** The path of the page where it is edited: itself, or the nearest ancestor that is not folded. */
    page: string;
}

/**
 * The path of the "#Dev secrets" node (central view): a root node that is no property, the development secrets of the
 * solution (#Dev/Secrets.json).
 */
export const devSecretsPath = '#Dev secrets';

/**
 * The key of the "Cris Handling" node (CH1): the last child of an App that has Cris, that is no property (it is never
 * written).
 */
export const crisHandlingKey = '#Cris Handling';

/** A secret of the "#Dev secrets" page: its name, its status and the properties that use it. */
export interface DevSecret {
    readonly name: string;
    /** "Set", "Default", "Missing" or "MissingOptional" (see EditorNode.secretStatus). */
    readonly status: string;
    /** The paths of the properties whose handle names it. */
    readonly usedBy: ReadonlyArray<string>;
}

/** A row of the tree: a property, its level and its problems (its own and the ones below it). */
export interface EditorRow {
    /** The property, or the App of the "Cris Handling" node. */
    readonly node: EditorNode;
    /** The path of the "Cris Handling" node (crisHandlingKey), undefined for a property. */
    readonly crisPath?: string;
    /** Its indentation: its depth, minus one below the hidden "Apps" of an AppContext (levelOf). */
    readonly level: number;
    readonly errors: number;
    readonly warnings: number;
}

/** An entry of a "$LOCK": its pattern (relative to the object that holds it) and its level. */
export interface LockEntry {
    readonly pattern: string;
    readonly level: string;
}

/** Whether a property is a "$LOCK" or in one: the locks are shown on the properties they lock (and by their holder). */
function isInLock( n: EditorNode ): boolean {
    return n.path.split( ':' ).includes( '$LOCK' );
}

/**
 * Whether a property is not a row of the tree: an entry of a "$LOCK", the "RootPath" of an AppContext (renaming the
 * AppContext changes it, with its folders), or the "Apps" of an AppContext: its Apps are below the AppContext (an
 * AppContext has few Apps, "Apps" has nothing of its own). An "Apps" that is not an object stays (with its error).
 */
function isHiddenNode( n: EditorNode ): boolean {
    if( isInLock( n ) ) return true;
    const p = n.path.split( ':' );
    if( p.length !== 3 || p[0] !== 'AppContexts' ) return false;
    const key = p[2].toLowerCase();
    return key === 'rootpath' || (key === 'apps' && n.kind === 'Object');
}

/**
 * Whether a property is a client feature or one of its options: what it configures is a client application (a Cris
 * frontier there is the one of a client application, that sends the public commands only).
 */
function isClientFeature( n: EditorNode | undefined ): boolean {
    return n?.role === 'ClientFeature' || n?.role === 'ClientFeatureOption';
}

/** The level of a property in the tree and the breadcrumb: its depth, minus one below the hidden "Apps" of an AppContext. */
function levelOf( n: EditorNode ): number {
    const p = n.path.split( ':' );
    return p.length > 3 && p[0] === 'AppContexts' && p[2].toLowerCase() === 'apps' ? n.depth - 1 : n.depth;
}

/** The name of the central configuration in the path: the development deployment (a deployment can't be named so). */
const developmentName = '#Dev';

/** The roles of the structure of a solution that its home shows. */
const structureRoles: ReadonlySet<string> = new Set( ['AppContext', 'App', 'Party', 'Client'] );

/** The kinds of the properties that "Edit as JSON" edits (with the comment above them). */
const jsonKinds: ReadonlySet<string> = new Set( ['Boolean', 'String', 'Object'] );

/** An item of the structure of the home: a node and its level among the items. */
interface StructureItem {
    readonly node: EditorNode;
    readonly level: number;
}

const lastFolderKey = 'ck-configurator-editor-folder';
/** The local storage key of the sizes of the panes (percentages) and of the width of the tree before it was collapsed. */
const panesKey = 'ck-configurator-editor-panes';
/** The local storage key of the "Partytecture" panel: whether it is shown and its height. */
const partytectureKey = 'ck-configurator-editor-partytecture';
/** The levels of a lock, the lowest first. */
const levels = ['Compile', 'Init', 'Run'];

/**
 * The "Add a package" panel of an App (inline in its page): the packages that a click selected. The ones that no other of
 * them brings become heads, the others come with them (AddAppPackagesCommand).
 */
export interface AddPackageDialog {
    readonly appPath: string;
    readonly appName: string;
    /** The selected packages, in their click order. */
    readonly selected: ReadonlyArray<string>;
}

/**
 * The state of a package of the "Add a package" panel: in the set of the App (a head, brought: grayed), selected, brought
 * by the selection (its impact: grayed), excluded (adding it would include it again: no inclusion here), cut by an
 * exclusion (adding it can't bring it back) or free (a click selects it).
 */
export type AddPackageRowState = 'head' | 'brought' | 'selected' | 'added' | 'excluded' | 'cut' | 'free';

/** A package of the "Add a package" panel: a Model package of the catalog. */
export interface AddPackageRow {
    readonly packageId: string;
    readonly state: AddPackageRowState;
    /** The names of its configurable types. */
    readonly configurableTypes: ReadonlyArray<string>;
    /** The spaces of its types, named by their least client feature ("TypeScript", "NgApp"): DS4's tags. */
    readonly spaces: ReadonlyArray<string>;
    /** The exclusions that cut it (state 'cut'). */
    readonly cutBy: ReadonlyArray<string>;
    /** The identifier around the match of the filter (highlighted), all in before when there is no filter. */
    readonly before: string;
    readonly match: string;
    readonly after: string;
}

/** The "Remove a head" dialog of an App: what leaves its set. */
export interface RemovePackageDialog {
    readonly appPath: string;
    readonly appName: string;
    readonly packageId: string;
    /** The number of heads of the App: when its last one is removed, the App has no package left. */
    readonly headCount: number;
}

/** The state of a package in an App (Q5): excluded and cut first, then head, brought, or absent. */
export type AppContextCellState = 'excluded' | 'cut' | 'head' | 'brought' | 'none';

/** A cell of the packages of an AppContext or of an App: a package in one App. */
export interface AppContextCell {
    readonly app: EditorApp;
    readonly state: AppContextCellState;
    /** The heads that bring it (state 'brought'). */
    readonly by: ReadonlyArray<string>;
}

/** A row of the packages of an AppContext or of an App: a package that one of the Apps references, and its state in each App. */
export interface AppContextPackageRow {
    readonly packageId: string;
    readonly cells: ReadonlyArray<AppContextCell>;
    /** Whether it is a head in one of the Apps of the AppContext (the heads come first). */
    readonly hasHead: boolean;
}

/** The "New solution" dialog: its folder, its domain and the prefix of the domain that the names of the projects leave out. */
export interface NewSolutionDialog {
    /** "ckli": a new repository of a CKli stack; "folder": an independent folder. */
    readonly mode: 'ckli' | 'folder';
    /** The folder of an independent solution. */
    readonly folder: string;
    readonly domain: string;
    readonly globalDomainPrefix: string;
    /** In a CKli stack: the folder of the stack. */
    readonly stackPath: string | null;
    /** In a CKli stack: the folder of the repository in the World, relative to the stack folder ("" for the stack folder). */
    readonly worldFolder: string;
    /** In a CKli stack: the URL of the repository to create (its last part is its name). */
    readonly repositoryUrl: string;
    /** In a CKli stack: the creation of the remote repository is confirmed. */
    readonly confirmed: boolean;
}

/**
 * The paragraphs of a comment: its lines are wrapped in the source (the line comments of a JSON file), they are joined
 * with a space; an empty line separates paragraphs and an item of a list ("- ", "* ", "1. ") starts on its own line.
 */
export function commentParagraphs( comment: string ): string[] {
    const paragraphs: string[] = [];
    let current = '';
    for( const raw of comment.split( /\r?\n/ ) ) {
        const line = raw.trim();
        if( line.length === 0 ) {
            if( current ) paragraphs.push( current );
            current = '';
        } else if( !current ) {
            current = line;
        } else {
            current += /^([-*]|\d+\.)\s/.test( line ) ? '\n' + line : ' ' + line;
        }
    }
    if( current ) paragraphs.push( current );
    return paragraphs;
}

/**
 * The name of a repository: the last part of its URL (without ".git"), empty when the URL is invalid or names an owner
 * only ("https://github.com/Owner/"): the owner, then the name.
 */
export function repositoryName( url: string ): string {
    try {
        const parts = new URL( url.trim() ).pathname.split( '/' ).filter( p => p.length > 0 );
        if( parts.length < 2 ) return '';
        const last = decodeURIComponent( parts[parts.length - 1] );
        return last.toLowerCase().endsWith( '.git' ) ? last.slice( 0, -4 ) : last;
    } catch {
        return '';
    }
}

/**
 * The "Add an AppContext" (its first App is "$Name"), "Add an App" or "Add a party" dialog (the "Partytecture": the App of a
 * new AppContext by default, or of the chosen one).
 */
export interface StructureDialog {
    readonly kind: 'AppContext' | 'App' | 'Party';
    /** The AppContext of a new App, undefined for a new AppContext. */
    readonly appContext?: string;
    /** The name of the AppContext, or the party of the App. */
    readonly name: string;
    /** Whether the App has the Cris channel (its package). */
    readonly hasCrisChannel: boolean;
    /** Whether "AllExchangeable" is written as the default frontier. */
    readonly acceptAll: boolean;
}

/** The "Add a client" dialog of an App (AP10). */
export interface NewClientDialog {
    readonly appPath: string;
    readonly name: string;
    readonly kind: NewClientKind;
    /** Whether the party serves the client ("Hosting"). */
    readonly isHosted: boolean;
}

/** The confirmation of the removal of an AppContext or of an App ("$Jobs"). */
/** The "Rename" dialog of an AppContext or of an App. */
/**
 * The prefix of the names of the projects of the Apps: the domain without its "GlobalDomainPrefix", '/' mapped to '.'
 * ("Demo."), empty when the prefix is the whole domain.
 */
function projectPrefix( domain: string, globalDomainPrefix: string | undefined ): string {
    let relative = domain;
    if( globalDomainPrefix ) {
        const lower = domain.toLowerCase();
        const p = globalDomainPrefix.toLowerCase();
        if( lower === p ) relative = '';
        else if( lower.startsWith( p + '/' ) ) relative = domain.substring( p.length + 1 );
    }
    return relative ? relative.replace( /\//g, '.' ) + '.' : '';
}

/** An entry of the "AppIdentity" of an App (a client, a remote, a tenant) and its keys (its features). */
export interface IdentityEntry {
    name: string;
    path: string;
    keys: ReadonlyArray<{ name: string, path: string }>;
    /** The App of the solution that a remote is (its party name is the one of the App), undefined otherwise. */
    app?: EditorParty;
}

/** The "AppIdentity" of an App: its path and the party of the App. */
export interface SelectedIdentity {
    path: string;
    party: EditorParty;
}

/**
 * The page of the "AppIdentity" of an App or of a part of its structure: the "AppIdentity" (the level: its settings and
 * its "Defaults"), a "Local" (the local party of the App or of a tenant), the "Remotes" or the "Tenants" (their lists), a
 * remote or a tenant. The form of a part is its model in the schema of the "AppIdentity" (the names of its submodel).
 */
export interface IdentityPage {
    kind: 'Identity' | 'Local' | 'Remotes' | 'Tenants' | 'Remote' | 'Tenant';
    identity: SelectedIdentity;
    /** Whether the part is in a tenant (its "Local", its "Remotes" or one of them). */
    inTenant: boolean;
    /** The path of the part in the model of the "AppIdentity": the names that lead to its model (none for a list). */
    submodel: ReadonlyArray<string> | undefined;
    /** The paths of the keys that its form doesn't show (the structure has its own pages, the names are on the "Local"). */
    hidden: ReadonlyArray<string>;
}

/**
 * The confirmation of plugging or unplugging an item of a level that changes other items (IGetPlugImpactQCommand): the
 * ones that require it (unplug), its requirements (plug), and the requirements to choose.
 */
export interface PlugDialog {
    readonly level: Level;
    readonly item: LevelItem;
    readonly plug: boolean;
    /** The full names of the candidates chosen so far: the impact is computed again with them. */
    readonly chosen: ReadonlyArray<string>;
    readonly impact: PlugImpact;
}

/** What the "Add..." dialog of a list of the "AppIdentity" adds: a client, a tenant, or a remote of a tenant. */
export interface AddEntryDialog {
    path: string;
    kind: 'Client' | 'Tenant' | 'Remote' | 'Entry';
    name: string;
}

/** The "Rename..." dialog of an entry of a dictionary (D5). */
export interface RenameEntryDialog {
    readonly path: string;
    readonly name: string;
}

/** The "Comment..." dialog of a property (the "..." menu of a row of a form, D4). */
export interface CommentDialog {
    readonly path: string;
    readonly text: string;
}

/** The keys of the "AppIdentity" of an App that its form doesn't show: its names, and the entries that its header lists. */
// The keys of the "AppIdentity" that its form doesn't show: the names of the party (on the page of its "Local"). Its
// structure (Local, Remotes, Tenants) are pages: the form links them (N3).
const identityHiddenKeys = ['FullName', 'DomainName', 'PartyName', 'EnvironmentName'];

export interface RenameDialog {
    /** The path of the renamed AppContext or App (an AppContext for its single App named after it), empty for the domain. */
    readonly path: string;
    readonly kind: 'AppContext' | 'App' | 'Domain';
    /** The current name (the party of an App without its '$'). */
    readonly name: string;
    /** The fixed parts of the project name around the name ("Demo." and ".App", or ".Builder"). */
    readonly prefix: string;
    readonly suffix: string;
    /** Whether the single App of the AppContext is named after it: its party is renamed with it. */
    readonly withApp: boolean;
    readonly newName: string;
    readonly renameFolder: boolean;
    /** The domain: its current "GlobalDomainPrefix" and the new one ('' for none). */
    readonly prefixName?: string;
    readonly newPrefix?: string;
}

/**
 * A configurable real object or singleton: it has no activation, its section is its configuration (written or not), it
 * is never destroyed. The editor doesn't exclude its type: its consumers would stay (their constructor parameters are not
 * relations of the type sets yet, see the engine refactoring).
 */
function isConfigurableObject( n: EditorNode ): boolean {
    return n.role === 'RealObject' || n.role === 'Singleton';
}

/** The roles that "Destroy this..." names (any other property is "Destroy this property..."). */
// The roles of "Remove this {role}...": an AppContext and an App of the central view are destroyed (their projects).
const removeRoles = new Set( ['Party', 'PartyDefaults', 'PartyFeature', 'PartyFeatureOption', 'Client', 'Remote', 'HostSection',
                              'ClientFeature', 'ClientFeatureOption'] );

/** The roles of the items of a level (U4): they are plugged or unplugged (declared or not in a "Defaults"), never removed. */
const itemRoles = new Set( ['PartyFeature', 'PartyFeatureOption', 'ClientFeature', 'ClientFeatureOption'] );

export interface RemoveStructureDialog {
    readonly kind: 'AppContext' | 'App';
    readonly name: string;
}

/** The package preselected in the packages of a new App. */
const defaultAppPackage = 'CK.AppIdentity';
/** The package of the "CrisChannel": it brings CK.AppIdentity. */
const crisChannelPackage = 'CK.AppIdentity.Cris';
/** The default frontier of the remotes of every App. */
const defaultFrontierPath = 'Defaults:App:AppIdentity:Defaults:CrisChannel:Frontier';

/** What the modal of a level edits: the party features of a party, the client features of a client, the options of a feature. */
export type LevelKind = 'Features' | 'ClientFeatures' | 'Options' | 'ClientOptions';

/** A level (M1-M3): its path, what it edits, the type of the owner of the options. */
export interface Level {
    readonly path: string;
    readonly kind: LevelKind;
    readonly ownerTypeName?: string;
}

/** An item of a level: a configurable type and its state on the level. */
export interface LevelItem {
    readonly type: ConfigurableTypeInfo;
    /** On, off, excluded from the set of the App, or brought by another package (the App doesn't reference it). */
    readonly state: 'On' | 'Off' | 'Excluded' | 'Package';
    /**
     * Where the state comes from: written on the level, a "Defaults" above it, the type (opt-out: on, opt-in: off), or a
     * requirement that is off (an option enabled by default is disabled with it: see disabledBy), or a feature of the
     * client that requires it (it is on as long as this feature is: see requiredBy).
     */
    readonly source: 'Here' | 'Defaults' | 'Type' | 'Requirement' | 'RequiredBy';
    /** The property of the level above that gives the state, when the source is 'Defaults'. */
    readonly from?: string | null;
    /** The state without what the level writes (a "Defaults" above, the type, or a requirement that is off). */
    readonly inheritedOn: boolean;
    /** The name of the requirement that is off, when the source is 'Requirement'. */
    readonly disabledBy?: string | null;
    /** The name of the feature that requires it, when the source is 'RequiredBy'. */
    readonly requiredBy?: string | null;
    /** The entry of the "ExcludedTypes" that excludes it (null when its package is cut by another exclusion). */
    readonly excludedBy?: string | null;
    /** What the type requires (R4): required features, abstractions with the features that implement them. */
    readonly requires: ReadonlyArray<string>;
}

/** The configurable kinds that a level edits. */
/** The fixes of the problems of the set of an App: applied by the App package commands (the path of the problem designates the App). */
// The fixes of the exclusions ("RemoveExclusion", "Exclude") are not offered: the exclusions come back with the
// refactoring of the engine.
const appFixes = ['AddPackage', 'MakeReference', 'OptimizeOut', 'RemoveReference', 'RemoveTypesEntry', 'SyncEngines', 'AlignVersions', 'UseProfile', 'ChangeProfile',
                  // The fixes of the CKonf plugins: an entry added to the list of type names at the path, a JSON value written there.
                  'AddEntry', 'SetValue',
                  // The missing side of a connection between two Apps.
                  'AddReverseRemote'];

/**
 * The files that mark the folder of a solution in the folder browser: its central configuration (or its former name,
 * "ckonf.jsonc") or its solution file.
 */
const solutionMarkers = ['ckonf.jsonc', 'ckonf.json', '*.slnx'];

/** The polling of the state while the builders check the configuration. */
const checkPollingMs = 2000;

function readLastFolder(): string {
    try { return localStorage.getItem( lastFolderKey ) ?? ''; } catch { return ''; }
}

/** The sizes of the panes (the tree, the selected property, the side), in percent, and the width of the collapsed tree. */
interface PanesState {
    readonly sizes: ReadonlyArray<number>;
    readonly treeBeforeCollapse: number;
}

function readPanes(): PanesState | undefined {
    try {
        const p = JSON.parse( localStorage.getItem( panesKey ) ?? 'null' ) as PanesState | null;
        return p && Array.isArray( p.sizes ) && p.sizes.length === 3 && p.sizes.every( v => typeof v === 'number' && v >= 0 ) ? p : undefined;
    } catch { return undefined; }
}

/** The "Partytecture" panel above the panes: whether it is shown and its height, in percent. */
interface PartytecturePanel {
    readonly isOpen: boolean;
    readonly height: number;
}

function readPartytecturePanel(): PartytecturePanel {
    try {
        const p = JSON.parse( localStorage.getItem( partytectureKey ) ?? 'null' ) as PartytecturePanel | null;
        if( p && typeof p.isOpen === 'boolean' && p.height >= 10 && p.height <= 90 ) return p;
    } catch { }
    return { isOpen: true, height: 40 };
}

/**
 * The editor of the central configuration of a solution: the document is held by the backend, every edit is a command
 * that returns its whole state (see CK.IO.Configurator).
 */
@Component( {
    selector: 'ck-editor-page',
    imports: [
        FormsModule,
        NgTemplateOutlet,
        TranslatePipe,
        NzAlertModule,
        NzBadgeModule,
        NzButtonModule,
        NzCheckboxModule,
        NzDropdownModule,
        NzMenuModule,
        NzModalModule,
        NzRadioModule,
        NzInputModule,
        NzSelectModule,
        NzSplitterModule,
        NzSwitchModule,
        NzTagModule,
        NzTooltipModule,
        FontAwesomeModule,
        Breadcrumb,
        ActivityIndicator,
        CatalogSourcePicker,
        MarkdownComponent,
        CrisHandling,
        ModelForm,
        PartytectureView
    ],
    templateUrl: './editor-page.html'
} )
export class EditorPage {
    readonly #cris = inject( HttpCrisEndpoint );
    readonly #contextMenu = inject( NzContextMenuService );
    readonly #modal = inject( NzModalService );
    readonly #translate = inject( TranslateService );
    readonly source = inject( CatalogSource );

    /** The folder input. */
    readonly folder = signal( readLastFolder() );
    /** The state of the document (null when no document is opened). */
    readonly state = signal<EditorState | undefined>( undefined );
    /**
     * The configurable types: the ones of the catalog and the ones of the local code of the Apps (the projects of the
     * solution, analyzed by the check of the builders: in the state).
     */
    readonly types = computed<ReadonlyArray<ConfigurableTypeInfo>>( () => {
        const local = this.state()?.localTypes ?? [];
        const types = this.source.types();
        return local.length === 0 ? types : [...types, ...local];
    } );
    /** True while a command runs. */
    readonly busy = signal( false );
    /** Whether the command that is running is an edit of the form: its other fields stay editable (see ModelForm.writing). */
    readonly formWriting = signal( false );
    /** The path to select once the form has emitted the edits that wait for the end of a write. */
    readonly #nextPath = signal<string | undefined>( undefined );
    readonly error = signal<string | null>( null );
    /** The path of the selected property. */
    readonly selectedPath = signal<string | undefined>( undefined );
    /** The collapsed objects (their path). */
    readonly collapsed = signal<ReadonlySet<string>>( new Set() );
    /** The sizes of the panes before the user resizes them: the selected property takes the rest. */
    readonly defaultPaneSizes = ['30%', undefined, '25%'] as const;
    /** The sizes of the panes (percentages), undefined until they are resized; a collapsed tree is "0%". */
    readonly paneSizes = signal<ReadonlyArray<string> | undefined>( readPanes()?.sizes.map( v => `${v}%` ) );
    readonly treeCollapsed = computed( () => this.paneSizes()?.[0] === '0%' );
    #treeBeforeCollapse = readPanes()?.treeBeforeCollapse ?? 30;
    readonly treeToggleIcon = faBars;
    /** The "Partytecture" panel above the panes: shown until it is collapsed, and each time the solution has no AppContext. */
    readonly partytecture = signal( readPartytecturePanel() );
    /** Whether the panel takes the whole height (not remembered). */
    readonly partytectureMaximized = signal( false );
    readonly partytectureSizes = computed( () => {
        const p = this.partytecture();
        return !p.isOpen ? ['0%', '100%'] : this.partytectureMaximized() ? ['100%', '0%'] : [`${p.height}%`, `${100 - p.height}%`];
    } );
    readonly partytectureIcon = faDiagramProject;
    readonly partytectureSizeIcon = computed( () => this.partytectureMaximized() ? faDownLeftAndUpRightToCenter : faUpRightAndDownLeftFromCenter );
    /** The icons of a package of an App: a head (a reference of its App project), a transitive one (brought by a head). */
    readonly packageIcons = { head: faThumbtack, transitive: faLink };
    /** The (+) of "Add an App" in the packages of an AppContext. */
    readonly addIcon = faPlus;
    /** The closing cross (the "Add a package" panel, the comment being edited). */
    readonly closeIcon = faXmark;
    /** The pencil of the comment of a page. */
    readonly editIcon = faPen;
    /** The text of the comment of the page being edited, null when it is not edited. */
    readonly commentEdit = signal<string | null>( null );
    /** The JSON text of the value being edited. */
    readonly valueText = signal( '' );
    /**
     * The text that "Edit as JSON" starts from: the source text of the value, preceded by the comment above the property
     * (null until it is read).
     */
    readonly jsonSource = signal<string | null>( null );
    /** The text of "Edit as JSON" (the comment above the property, then its value). */
    readonly jsonText = signal( '' );
    /** Whether "Edit as JSON" is opened: the text of the selected property is read then. */
    readonly jsonOpen = signal( false );
    #jsonSourceRequest = 0;
    /** The deployment of the view (null for the central configuration). */
    readonly view = signal<string | null>( null );
    /** The form of a new deployment (shown when not null): its name, its base, whether its values per deployment are written. */
    readonly newDeployment = signal<{ name: string, base: string | null, writeValues: boolean } | null>( null );
    #pollTimer: ReturnType<typeof setTimeout> | undefined;
    /** The property of the contextual menu. */
    readonly menuNode = signal<EditorNode | undefined>( undefined );
    /** Whether the property of the contextual menu is kept: a required key of a form (R2) offers no removal. */
    readonly menuKeep = signal( false );
    /**
     * The removal of the property of the contextual menu when it is a value (U1): "Reset to default" (a secret has no
     * default: "Remove"), without confirmation; null for a thing (an object, an entry, a feature...): it is removed once
     * confirmed, a feature or an option is plugged or unplugged.
     */
    readonly menuReset = signal<'Reset' | 'Remove' | null>( null );

    /**
     * The "Add a package" panel (shown in the page of its App when not null), the candidates of the App, the filter of
     * the panel and the impact of its selection.
     */
    readonly addDialog = signal<AddPackageDialog | null>( null );
    readonly candidates = signal<ReadonlyArray<AppPackageCandidate>>( [] );
    readonly candidateFilter = signal( '' );
    readonly impact = signal<AppPackageImpact | null>( null );
    readonly impactLoading = signal( false );
    #addQuery = 0;
    /** The "Add a package" panel when it is shown: a click outside it closes it. */
    readonly modelForm = viewChild( ModelForm );
    readonly addPanel = viewChild<ElementRef<HTMLElement>>( 'addPanel' );
    /** The "Remove a head" dialog (shown when not null) and its impact. */
    readonly removeDialog = signal<RemovePackageDialog | null>( null );
    readonly removeImpact = signal<AppPackageImpact | null>( null );
    /** The "Change the profile of the solution" dialog (shown when not null: the new profile) and its impact. */
    readonly profileDialog = signal<{ readonly world: string, readonly version: string } | null>( null );
    readonly profileImpact = signal<ProfileImpact | null>( null );
    /** The version changes of the impact, by project. */
    readonly profileMoves = computed( () => this.#byProject( this.profileImpact()?.changes.filter( c => !!c.newVersion ) ) );
    /** The packages of the current profile that the new one doesn't produce (not changed), by project. */
    readonly profileAbsents = computed( () => this.#byProject( this.profileImpact()?.changes.filter( c => !c.newVersion && !c.retiredSince ) ) );
    /** U5: the references to the packages that the new profile retired (not changed: they fail the build), by project. */
    readonly profileRetired = computed( () => this.#byProject( this.profileImpact()?.changes.filter( c => !!c.retiredSince ) ) );
    /**
     * U1, U3: the published profiles of the branch of the solution's profile (the choices of "Upgrade the profile"), null
     * when the dialog was not opened by "Upgrade the profile" (the mismatch alert names its profile).
     */
    readonly profileChoices = signal<ReadonlyArray<ProfileInfo> | null>( null );
    /** U3: whether the CI profiles are listed among the choices. */
    readonly showCIProfiles = signal( false );
    /** B1: the branches of the World of the solution (null when the dialog was not opened by "Upgrade the profile"). */
    readonly profileBranches = signal<ReadonlyArray<BranchInfo> | null>( null );
    /** B1: the branch of the solution's profile, and the branch whose profiles are the choices. */
    readonly solutionBranch = signal<string | null>( null );
    readonly profileBranch = signal<string | null>( null );
    /** B2: whether the choices are the profiles of another branch than the one of the solution's profile. */
    readonly isOtherBranch = computed( () => !!this.profileBranch() && !!this.solutionBranch() && this.profileBranch() !== this.solutionBranch() );
    /** The choices shown: the regular ones, the CI ones too when asked (the chosen one is always shown). */
    readonly shownProfileChoices = computed( () => {
        const chosen = this.profileDialog()?.version;
        return (this.profileChoices() ?? []).filter( p => this.showCIProfiles() || !p.isCI || p.version === chosen );
    } );
    /** The modal of a level (shown when not null). */
    /** The "New solution" dialog (shown when not null). */
    readonly newSolution = signal<NewSolutionDialog | null>( null );
    /** The local CKli stacks (null while they are read), and the World of the stack of the "New solution" dialog. */
    readonly ckliStacks = signal<CKliStacks | null>( null );
    readonly ckliWorld = signal<CKliWorld | null>( null );
    readonly ckliLoading = signal( false );
    /** The name of the repository of the "New solution" dialog in a CKli stack, and the repository of the World that has it. */
    readonly ckliName = computed( () => repositoryName( this.newSolution()?.repositoryUrl ?? '' ) );
    readonly ckliClash = computed( () => {
        const n = this.ckliName().toLowerCase();
        return n ? this.ckliWorld()?.repositoryNames.find( r => r.toLowerCase() === n ) ?? null : null;
    } );
    /** Whether the "New solution" dialog can create its solution. */
    readonly canCreateSolution = computed( () => {
        const d = this.newSolution();
        if( !d || this.busy() || !this.source.opened() || !d.domain.trim() ) return false;
        if( d.mode === 'folder' ) return !!d.folder.trim();
        const w = this.ckliWorld();
        return !!w && !w.problem && !!this.ckliName() && !this.ckliClash() && d.confirmed;
    } );
    /** The "Add an AppContext" or "Add an App" dialog (shown when not null). */
    readonly structureDialog = signal<StructureDialog | null>( null );
    /** The confirmation of "Destroy this..." (or "Remove here..." in a deployment) of a property (shown when not null). */
    /** "Destroy this..." of a property. */
    readonly destroyConfirm = signal<{ path: string } | null>( null );
    /** The confirmation of a removal of an AppContext or of an App (shown when not null). */
    readonly removeStructure = signal<RemoveStructureDialog | null>( null );
    /** The confirmation of the closing of the solution (shown when true). */
    readonly closeConfirm = signal( false );
    /** The "Rename" dialog (shown when not null) and what the rename changes (null while it is computed). */
    readonly renameDialog = signal<RenameDialog | null>( null );
    /** The "Names..." dialog of the "AppIdentity" of an App (shown when not null): the parts of its full name. */
    readonly namesDialog = signal<{ identity: SelectedIdentity, fullName: string } | null>( null );
    /** The "Add a client..." dialog of the "PartyClient" feature of a local party (shown when not null): its path. */
    readonly addEntryDialog = signal<AddEntryDialog | null>( null );
    readonly newClientDialog = signal<NewClientDialog | null>( null );
    readonly addRemoteDialog = signal<{ identity: SelectedIdentity, name: string } | null>( null );
    readonly renameImpact = signal<RenameImpact | null>( null );
    #renameQuery = 0;
    #renameTimer: ReturnType<typeof setTimeout> | undefined;
    /** The package of a new App (the first App of a new AppContext too): its other packages are added on its page. */
    readonly newAppPackage = computed( () => this.structureDialog()?.hasCrisChannel ? crisChannelPackage : defaultAppPackage );

    readonly isOpened = computed( () => !!this.state()?.folder );
    readonly documents = computed<ReadonlyArray<EditorDocument>>( () => this.state()?.documents ?? [] );
    readonly deployments = computed( () => this.documents().filter( d => d.name != null ) );
    readonly isDeploymentView = computed( () => this.view() != null );
    /** The file of the view, relative to the folder of the solution ("ckonf.jsonc", "Deployment/#Production/ckonf.jsonc"). */
    readonly viewFile = computed( () => {
        const s = this.state();
        if( !s?.folder || !s.filePath ) return null;
        return s.filePath.startsWith( s.folder ) ? s.filePath.substring( s.folder.length ).replace( /^[\\/]+/, '' ) : s.filePath;
    } );
    readonly problems = computed<ReadonlyArray<EditorProblem>>( () => this.state()?.problems ?? [] );

    /** The visible rows of the tree (the children of a collapsed object are hidden). */
    readonly rows = computed<ReadonlyArray<EditorRow>>( () => {
        const nodes = this.state()?.nodes ?? [];
        const problems = this.problems();
        const collapsed = this.collapsed();
        const shapes = this.shapes();
        const rows: EditorRow[] = [];
        const crisApps = this.#crisApps();
        // The Apps being read whose "Cris Handling" node follows their last property.
        const pending: EditorNode[] = [];
        const closeApps = ( next?: EditorNode ) => {
            while( pending.length > 0 && !next?.path.startsWith( pending[pending.length - 1].path + ':' ) ) {
                const app = pending.pop()!;
                rows.push( { node: app, crisPath: `${app.path}:${crisHandlingKey}`, level: levelOf( app ) + 1, errors: 0, warnings: 0 } );
            }
        };
        for( const n of nodes ) {
            closeApps( n );
            if( isHiddenNode( n ) || shapes.get( n.path.toLowerCase() )?.folded ) continue;
            let hidden = false;
            for( const c of collapsed ) {
                if( n.path.startsWith( c + ':' ) ) { hidden = true; break; }
            }
            if( hidden ) continue;
            const mine = problems.filter( p => p.path === n.path || p.path.startsWith( n.path + ':' ) );
            rows.push( { node: n, level: levelOf( n ), errors: mine.filter( p => p.severity === 'Error' ).length, warnings: mine.filter( p => p.severity === 'Warning' ).length } );
            if( crisApps.has( n.path.toLowerCase() ) && !collapsed.has( n.path ) ) pending.push( n );
        }
        closeApps();
        return rows;
    } );

    /**
     * The paths (lower case) of the Apps that have a "Cris Handling" page: all of them but the ones known to have no Cris
     * (their set is computed and "CK.Cris" is not in the packages that they reference or that these ones bring). Without
     * the catalog, no set is computed: the last build still describes the commands.
     */
    readonly #crisApps = computed<ReadonlySet<string>>( () => {
        const s = this.state();
        const without = new Set( ( s?.apps ?? [] ).filter( a => a.isComputed && !a.references.some( r => r.toLowerCase() === 'ck.cris' ) )
                                                  .map( a => a.appPath.toLowerCase() ) );
        return new Set( ( s?.appContexts ?? [] ).flatMap( c => c.apps ).map( a => a.path.toLowerCase() ).filter( p => !without.has( p ) ) );
    } );

    /** The path of the App whose "Cris Handling" page is selected. */
    readonly crisHandlingApp = computed( () => this.#crisHandlingAppOf( this.selectedPath() ) );

    #crisHandlingAppOf( path: string | undefined ): string | undefined {
        return path?.endsWith( ':' + crisHandlingKey ) ? path.substring( 0, path.length - crisHandlingKey.length - 1 ) : undefined;
    }

    readonly selected = computed( () => {
        const path = this.selectedPath();
        return path ? this.state()?.nodes.find( n => n.path === path ) : undefined;
    } );

    /**
     * The path of the selected property: the home (its separator lists the views), the view ("#Dev" or the name of the
     * deployment: its separator lists the top of the document, the AppContexts instead of "AppContexts"), then the
     * ancestors of the property (without "AppContexts", like shortPath) and itself. An item selects its property (the
     * home and the view select the home); the children of an item are the dropdown of its separator.
     */
    readonly breadcrumb = computed<BreadcrumbItem[]>( () => {
        if( !this.isOpened() ) return [];
        const shapes = this.shapes();
        const nodes = (this.state()?.nodes ?? []).filter( x => !isHiddenNode( x ) && !shapes.get( x.path.toLowerCase() )?.folded );
        // The Apps of an AppContext are its children: its "Apps" is hidden (levelOf).
        const childrenOf = ( a: EditorNode | null ) => nodes.filter( c => a
                                                                        ? levelOf( c ) === levelOf( a ) + 1 && c.path.startsWith( a.path + ':' )
                                                                        : c.depth === 0 );
        const toItem = ( c: EditorNode ): BreadcrumbItem => ( { name: this.displayName( c ), onClick: () => this.select( c.path ) } );
        const views = this.documents().map( d => ( {
            name: d.name ?? developmentName,
            disabled: (d.name ?? null) === this.view(),
            onClick: () => { this.selectViewAsync( d.name ?? null ); }
        } ) );
        const top = childrenOf( null ).flatMap( c => c.path === 'AppContexts' ? childrenOf( c ) : [c] ).map( toItem );
        const items: BreadcrumbItem[] = [
            { name: '', icon: faHouse, onClick: () => this.goHome(), children: views },
            { name: this.view() ?? developmentName, onClick: () => this.goHome(), children: top.length > 0 ? top : undefined }
        ];
        const crisApp = this.crisHandlingApp();
        const n = crisApp ? nodes.find( x => x.path === crisApp ) : this.selected();
        if( !n ) return items;
        const byPath = new Map( nodes.map( x => [x.path, x] ) );
        const segments = n.path.split( ':' );
        for( let i = 1; i <= segments.length; ++i ) {
            const path = segments.slice( 0, i ).join( ':' );
            if( path === 'AppContexts' ) continue;
            const a = byPath.get( path );
            if( !a ) continue;
            const children = childrenOf( a ).map( toItem );
            items.push( { ...toItem( a ), children: children.length > 0 ? children : undefined } );
        }
        if( crisApp ) items.push( { name: this.#translate.instant( 'CK.Configurator.Editor.CrisHandling.Node' ) } );
        return items;
    } );

    /**
     * The structure of the solution that its home shows: its AppContexts, Apps, parties and clients, nested as in the
     * document (the other properties are skipped, and so are the "Defaults").
     */
    readonly structure = computed<ReadonlyArray<StructureItem>>( () => {
        const result: StructureItem[] = [];
        const ancestors: string[] = [];
        for( const n of this.state()?.nodes ?? [] ) {
            if( !n.role || !structureRoles.has( n.role ) || !n.path.startsWith( 'AppContexts:' ) || isInLock( n ) ) continue;
            while( ancestors.length > 0 && !n.path.startsWith( ancestors[ancestors.length - 1] + ':' ) ) ancestors.pop();
            result.push( { node: n, level: ancestors.length } );
            ancestors.push( n.path );
        }
        return result;
    } );

    /** The entries of the "$LOCK" by the path of the object that holds it (an App, a configurable real object...): not rows of the tree. */
    readonly lockEntries = computed<ReadonlyMap<string, ReadonlyArray<LockEntry>>>( () => {
        const nodes = this.state()?.nodes ?? [];
        const result = new Map<string, LockEntry[]>();
        for( let i = 0; i < nodes.length; ++i ) {
            const l = nodes[i];
            if( l.name !== '$LOCK' || l.kind !== 'Object' ) continue;
            const holder = l.depth === 0 ? '' : l.path.substring( 0, l.path.length - l.name.length - 1 );
            const entries: LockEntry[] = [];
            for( let j = i + 1; j < nodes.length && nodes[j].depth > l.depth; ++j ) {
                const e = nodes[j];
                if( e.depth !== l.depth + 1 ) continue;
                let level = e.value ?? '';
                try { level = JSON.parse( level ); } catch { }
                entries.push( { pattern: e.name, level } );
            }
            result.set( holder, entries );
        }
        return result;
    } );

    /** The entries of the "$LOCK" of the selected property. */
    readonly selectedLocks = computed<ReadonlyArray<LockEntry>>( () => {
        const n = this.selected();
        return n ? this.lockEntries().get( n.path ) ?? [] : [];
    } );

    /** The tooltip of the lock counter of the object that holds a "$LOCK": its patterns and their level. */
    lockEntriesTitle( path: string ): string {
        return ( this.lockEntries().get( path ) ?? [] ).map( e => `${e.pattern}: ${e.level}` ).join( '\n' );
    }

    /** Whether a property is absent: a value that a literal pattern of a "$LOCK" locks. */
    isAbsent( n: EditorNode ): boolean {
        return n.kind === 'Absent';
    }

    /** Whether a configurable real object or singleton is there without a section (its type is in the set): its defaults. */
    isImplicit( n: EditorNode ): boolean {
        return n.kind === 'Implicit';
    }

    /** The problems of the selected page: its own and the ones of the keys that it edits (its folded keys, D3). */
    readonly selectedProblems = computed( () => {
        const path = this.selectedPath();
        return path ? this.problems().filter( p => p.path === path || (!!p.path && this.pageOf( p.path ) === path) ) : [];
    } );

    /** The message of a problem of the page: a problem of a key that the page edits is prefixed by its path in the page. */
    problemMessage( p: EditorProblem ): string {
        const page = this.selectedPath();
        return page && p.path !== page && p.path.startsWith( page + ':' ) ? `${p.path.substring( page.length + 1 )}: ${p.message}` : p.message;
    }

    /**
     * The shapes of the properties of the view, by path (lower case): the ones of a model (a typed property, and the
     * untyped ones inside its model). A flat property (ModelSchema.isFlat) and its descendants are folded: they leave the
     * tree and are edited in the page of their owner (D1-D3). A typed property is never folded, nor are its ancestors.
     */
    readonly shapes = computed<ReadonlyMap<string, NodeShape>>( () => {
        const nodes = this.state()?.nodes ?? [];
        const parsed = new Map<string, ModelSchema | undefined>();
        const shapes = new Map<string, NodeShape>();
        const parentOf = ( path: string ) => {
            const i = path.lastIndexOf( ':' );
            return i > 0 ? path.substring( 0, i ) : undefined;
        };
        const typed: string[] = [];
        for( const n of nodes ) {
            if( n.origin === 'Removed' || isHiddenNode( n ) ) continue;
            const key = n.path.toLowerCase();
            const text = this.typeOf( n )?.configurationSchema;
            if( text ) {
                if( !parsed.has( text ) ) parsed.set( text, ModelSchema.parse( text ) );
                const schema = parsed.get( text );
                if( schema ) {
                    shapes.set( key, { owner: n.path, schema, submodel: [], childModel: schema.root, isEntry: false, folded: false, page: n.path } );
                    typed.push( key );
                    continue;
                }
            }
            if( n.role ) typed.push( key );
            const parentPath = parentOf( n.path );
            const parent = parentPath ? shapes.get( parentPath.toLowerCase() ) : undefined;
            if( !parent ) continue;
            const folded = parent.folded;
            const page = folded ? parent.page : n.path;
            if( parent.childModel ) {
                const lower = n.name.toLowerCase();
                const p = parent.schema.properties( parent.childModel ).find( q => q.name.toLowerCase() === lower );
                if( !p ) continue;
                const isFolded = folded || parent.schema.isFlat( p );
                shapes.set( key, {
                    owner: parent.owner,
                    schema: parent.schema,
                    submodel: [...parent.submodel, p.name],
                    property: p,
                    childModel: p.kind === 'model' ? p.model : undefined,
                    dictionary: p.kind === 'dictionary' ? p : undefined,
                    isEntry: false,
                    folded: isFolded,
                    page: isFolded ? parent.page : n.path
                } );
            } else if( parent.dictionary ) {
                // The "Defaults" of a dictionary is no entry: the defaults of its entries.
                const isEntry = n.name.toLowerCase() !== 'defaults';
                shapes.set( key, {
                    owner: parent.owner,
                    schema: parent.schema,
                    submodel: parent.submodel,
                    childModel: isEntry ? parent.dictionary.model : undefined,
                    isEntry,
                    folded,
                    page
                } );
            } else if( folded ) {
                // The inside of a folded value without a model of its own (the "$SECRET" key of a handle): the page of its
                // property edits it, it is never a node.
                shapes.set( key, { owner: parent.owner, schema: parent.schema, submodel: parent.submodel, isEntry: false, folded: true, page } );
            }
        }
        // A typed property is a node (D1): its folded ancestors are not folded.
        let unfolded = false;
        for( const t of typed ) {
            for( let p = parentOf( t ); p; p = parentOf( p ) ) {
                const s = shapes.get( p );
                if( s?.folded ) {
                    s.folded = false;
                    unfolded = true;
                }
            }
        }
        if( unfolded ) {
            // The pages of the folded ones (the parents come first).
            for( const n of nodes ) {
                const s = shapes.get( n.path.toLowerCase() );
                if( !s ) continue;
                if( !s.folded ) {
                    s.page = n.path;
                    continue;
                }
                const parentPath = parentOf( n.path )!;
                const parent = shapes.get( parentPath.toLowerCase() );
                s.page = parent?.folded ? parent.page : parentPath;
            }
        }
        return shapes;
    } );

    /** The paths (lower case) of the properties that are a page: the rows of the tree. */
    readonly pagePaths = computed<ReadonlySet<string>>( () => new Set( this.rows().filter( r => !r.crisPath ).map( r => r.node.path.toLowerCase() ) ) );

    /** Whether a property is folded: it leaves the tree and is edited in the page of its owner (D3). */
    isFolded( n: EditorNode ): boolean {
        return !!this.shapes().get( n.path.toLowerCase() )?.folded;
    }

    /**
     * The page where a path is edited: a property that is a page, the owner of a folded one, the nearest page above an
     * absent key (the path itself when nothing is above it).
     */
    pageOf( path: string ): string {
        const shapes = this.shapes();
        const nodes = this.#allNodesByPath();
        for( let p: string | undefined = path; p; ) {
            const key = p.toLowerCase();
            const s = shapes.get( key );
            if( s ) return s.page;
            const n = nodes.get( key );
            if( n && !isHiddenNode( n ) ) return n.path;
            const i = p.lastIndexOf( ':' );
            p = i > 0 ? p.substring( 0, i ) : undefined;
        }
        return path;
    }

    readonly #allNodesByPath = computed( () => {
        const m = new Map<string, EditorNode>();
        for( const n of this.state()?.nodes ?? [] ) {
            if( n.origin !== 'Removed' ) m.set( n.path.toLowerCase(), n );
        }
        return m;
    } );

    readonly #host = inject( ElementRef<HTMLElement> );

    // Scrolls to the row of a key in the form of the page and flashes it (a folded key, D3).
    #scrollToRow( path: string ): void {
        setTimeout( () => {
            const host = this.#host.nativeElement as HTMLElement;
            let row: HTMLElement | null = null;
            for( let p = path.toLowerCase(); !row && p; p = p.substring( 0, Math.max( 0, p.lastIndexOf( ':' ) ) ) ) {
                row = host.querySelector( `[data-ck-path="${CSS.escape( p )}"]` );
            }
            if( !row ) return;
            row.scrollIntoView( { block: 'center', behavior: 'smooth' } );
            row.classList.add( 'ck-model-form-flash' );
            setTimeout( () => row.classList.remove( 'ck-model-form-flash' ), 1600 );
        }, 60 );
    }

    /** Whether a property is an entry of a dictionary (it can be renamed). */
    isDictionaryEntry( n: EditorNode ): boolean {
        return !!this.shapes().get( n.path.toLowerCase() )?.isEntry;
    }

    /** The entry of a dictionary that is selected (D5): its page has "Rename..." (its removal is at its bottom). */
    readonly selectedDictionaryEntry = computed( () => {
        const n = this.selected();
        if( !n || n.kind === 'Implicit' || n.kind === 'Absent' ) return undefined;
        const s = this.shapes().get( n.path.toLowerCase() );
        return s?.isEntry && !s.folded ? n : undefined;
    } );

    /**
     * The properties below the selected page that are pages and that neither its form, nor its list of entries, nor its
     * features link (N3): an untyped key that its model doesn't declare.
     */
    readonly childPages = computed( () => {
        const n = this.selected();
        if( !n ) return [];
        const shapes = this.shapes();
        const entries = this.selectedEntries();
        const prefix = n.path.toLowerCase() + ':';
        return this.rows().filter( r => !r.crisPath ).map( r => r.node ).filter( c => c.depth === n.depth + 1 && c.path.toLowerCase().startsWith( prefix ) && !c.role
                                                        && !shapes.get( c.path.toLowerCase() )?.property
                                                        && !entries?.entries.some( e => e.path === c.path )
                                                        && c.name.toLowerCase() !== 'defaults' );
    } );

    /** The "Rename..." dialog of an entry (shown when not null). */
    readonly renameEntryDialog = signal<RenameEntryDialog | null>( null );

    startRenameEntry( n: EditorNode ): void {
        this.renameEntryDialog.set( { path: n.path, name: n.name } );
    }

    /** The new name of the entry is free and valid. */
    readonly renameEntryValid = computed( () => {
        const d = this.renameEntryDialog();
        const name = d?.name.trim();
        if( !d || !name || name.includes( ':' ) || name.startsWith( '$' ) || name.toLowerCase() === 'defaults' ) return false;
        const i = d.path.lastIndexOf( ':' );
        const newPath = `${d.path.substring( 0, i )}:${name}`;
        return newPath.toLowerCase() !== d.path.toLowerCase() && !this.hasProperty( newPath );
    } );

    async confirmRenameEntryAsync(): Promise<void> {
        const d = this.renameEntryDialog();
        if( !d || !this.renameEntryValid() ) return;
        const c = new RenamePropertyCommand();
        c.path = d.path;
        c.newName = d.name.trim();
        await this.runAsync( c );
        if( !this.error() ) {
            this.renameEntryDialog.set( null );
            this.select( `${d.path.substring( 0, d.path.lastIndexOf( ':' ) )}:${c.newName}` );
        }
    }

    /** The "Comment..." dialog (shown when not null). */
    readonly commentDialog = signal<CommentDialog | null>( null );

    startCommentDialog( n: EditorNode ): void {
        this.commentDialog.set( { path: n.path, text: n.comment ?? '' } );
    }

    async saveCommentDialogAsync(): Promise<void> {
        const d = this.commentDialog();
        if( !d ) return;
        const c = new SetCommentCommand();
        c.path = d.path;
        c.comment = d.text.trim() || undefined;
        c.createSection = this.state()?.nodes.find( x => x.path === d.path )?.kind === 'Implicit';
        await this.runAsync( c );
        if( !this.error() ) this.commentDialog.set( null );
    }

    /** The "..." menu of a row of a form (D4): the contextual menu of the tree, on the key (the page stays selected). */
    openFormMenu( e: { node: EditorNode, event: MouseEvent, keep: boolean, reset?: 'Reset' | 'Remove' | null }, menu: NzDropdownMenuComponent ): void {
        e.event.preventDefault();
        e.event.stopPropagation();
        this.menuNode.set( e.node );
        this.menuKeep.set( e.keep && !this.isDeploymentView() );
        this.menuReset.set( e.reset !== undefined ? e.reset : this.#resetOf( e.node ) );
        this.#contextMenu.create( e.event, menu );
    }

    /** The configurable type of the selected property (its documentation), from the opened catalog. */
    readonly selectedType = computed( () => this.typeOf( this.selected() ) );

    /**
     * The default comment of the selected page (markdown): the comment of its configurable type (its summary and its
     * remarks), the number of AppContexts for "AppContexts", the number of its Apps for an AppContext (it has at least
     * one). It is shown dimmed when the property has no comment, and below the text box of its edit (C2, C3); it is never
     * written.
     */
    readonly defaultComment = computed<string | undefined>( () => {
        const n = this.selected();
        if( !n ) return undefined;
        if( n.path === 'AppContexts' ) {
            const count = (this.state()?.nodes ?? []).filter( c => c.depth === 1 && c.path.startsWith( 'AppContexts:' )
                                                                   && c.name !== '$LOCK' && c.origin !== 'Removed'
                                                                   && c.kind !== 'Absent' && c.kind !== 'Implicit' ).length;
            const key = count === 0 ? 'None' : count === 1 ? 'One' : 'Count';
            return this.#translate.instant( 'CK.Configurator.Editor.Comment.AppContexts' + key, { count } );
        }
        if( /^appcontexts:[^:$][^:]*$/i.test( n.path ) ) {
            const prefix = n.path.toLowerCase() + ':';
            const count = (this.state()?.apps ?? []).filter( a => a.appPath.toLowerCase().startsWith( prefix ) ).length;
            return this.#translate.instant( 'CK.Configurator.Editor.Comment.AppContext' + (count === 1 ? 'One' : 'Count'), { name: n.name, count } );
        }
        const t = this.selectedType();
        return [t?.summary, t?.remarks].filter( x => !!x ).join( '\n\n' ) || undefined;
    } );

    /**
     * Whether the comment of a page can be edited: the property is written by the document of the view (in a deployment,
     * by its overlay: the comment of an inherited property is the one of the document that writes it).
     */
    canEditComment( n: EditorNode ): boolean {
        if( n.kind === 'Absent' ) return false;
        // C4: a type that is there by its type only gets its section with its comment (never in a deployment).
        if( n.kind === 'Implicit' ) return !this.isDeploymentView();
        return !this.isDeploymentView() || this.isWrittenHere( n );
    }

    /** Starts the edit of the comment of a page: from its comment (C3: the default one stays visible below). */
    startComment( n: EditorNode ): void {
        this.commentEdit.set( n.comment ?? '' );
    }

    /** Writes the comment being edited (an empty one removes the comment): one undo step. */
    async saveCommentAsync( n: EditorNode ): Promise<void> {
        const c = new SetCommentCommand();
        c.path = n.path;
        c.createSection = n.kind === 'Implicit';
        c.comment = this.commentEdit()?.trim() || undefined;
        await this.runAsync( c );
        if( !this.error() ) this.commentEdit.set( null );
    }

    /** The packages of the opened catalog, by identifier (lower case). */
    readonly #packagesById = computed( () => new Map( this.source.packages().map( p => [p.packageId.toLowerCase(), p] ) ) );

    /**
     * Whether a type is documented by its package (its "docs/Package.md", the readme of the package) rather than by the
     * Xml documentation of the type: a configurable real object or singleton is its package's object (the local code
     * has no package: its Xml documentation).
     */
    isPackageDocumented( t: ConfigurableTypeInfo ): boolean {
        return !t.isLocal
               && (t.kind === 'ConfigurableRealObject' || t.kind === 'ConfigurableSingleton')
               && !!this.#packagesById().get( t.packageId.toLowerCase() )?.hasReadme;
    }

    /**
     * The tooltip of a type: for a type documented by its package, the description of the package (the first paragraph
     * of its "docs/Package.md"), otherwise the summary of the type.
     */
    typeTip( t: ConfigurableTypeInfo ): string | undefined {
        return this.isPackageDocumented( t )
                ? this.#packagesById().get( t.packageId.toLowerCase() )?.description ?? t.summary
                : t.summary;
    }

    /** C1: the tooltip of the package of a type: the description of the package. */
    packageTip( t: ConfigurableTypeInfo ): string | undefined {
        return t.isLocal ? undefined : this.#packagesById().get( t.packageId.toLowerCase() )?.description ?? undefined;
    }

    /** C6: whether the package of a type has a readme (its "docs/Package.md"), that its name opens. */
    hasPackageReadme( t: ConfigurableTypeInfo ): boolean {
        return !t.isLocal && !!this.#packagesById().get( t.packageId.toLowerCase() )?.hasReadme;
    }

    /** C6: the readme dialog of a package (shown when not null): its title and the key of its readme. */
    readonly readmeDialog = signal<{ readonly packageId: string, readonly key: string } | null>( null );
    /** The readme of the dialog: undefined while it is read. */
    readonly readmeDialogText = computed( () => {
        const d = this.readmeDialog();
        return d ? this.#readmes().get( d.key ) : undefined;
    } );

    /** C6: opens the readme of the package of a type (read once). */
    openPackageReadme( t: ConfigurableTypeInfo ): void {
        const key = this.#readmeKey( t );
        if( !this.#readmes().has( key ) ) void this.#loadReadmeAsync( t );
        this.readmeDialog.set( { packageId: t.packageId, key } );
    }

    /** The readmes read, by package identifier and version: undefined while it is read. */
    readonly #readmes = signal<ReadonlyMap<string, string | undefined>>( new Map() );

    #readmeKey( t: ConfigurableTypeInfo ): string {
        return `${t.packageId.toLowerCase()}/${this.#packagesById().get( t.packageId.toLowerCase() )?.version}`;
    }

    async #loadReadmeAsync( t: ConfigurableTypeInfo ): Promise<void> {
        const key = this.#readmeKey( t );
        this.#readmes.set( new Map( this.#readmes() ).set( key, undefined ) );
        try {
            const c = this.source.source( new GetPackageQCommand() );
            c.packageId = t.packageId;
            const p = await this.#cris.sendOrThrowAsync( c );
            this.#readmes.set( new Map( this.#readmes() ).set( key, p?.readme ?? '' ) );
        } catch {
            // Read again on the next selection.
            const m = new Map( this.#readmes() );
            m.delete( key );
            this.#readmes.set( m );
        }
    }

    /** Whether the opened catalog is the one of the document. */
    readonly catalogMismatch = computed( () => {
        const s = this.state();
        const o = this.source.opened();
        return !!s?.catalogVersion && !!o && (o.version !== s.catalogVersion || o.world !== s.catalogWorld);
    } );

    /** Whether the catalog of the document failed to open (the opened source is the one of the document, without info). */
    readonly catalogFailed = computed( () => {
        const s = this.state();
        const o = this.source.opened();
        return !!s?.catalogVersion && !!o && o.version === s.catalogVersion && o.world === s.catalogWorld
               && !this.source.info() && !!this.source.error();
    } );


    /**
     * The set of the App of the selected property, in the central view: the App, its "Types" or its "ExcludedTypes" (the
     * packages are edited there).
     */
    readonly selectedApp = computed<EditorApp | undefined>( () => {
        const path = this.selectedPath();
        if( !path || this.isDeploymentView() ) return undefined;
        const p = path.toLowerCase();
        return this.state()?.apps.find( a => {
            const app = a.appPath.toLowerCase();
            return p === app || p === app + ':types' || p === app + ':excludedtypes';
        } );
    } );

    /** The selected AppContext (central view, Q5): its path and its Apps. */
    readonly selectedAppContext = computed( () => {
        const path = this.selectedPath();
        if( !path || this.isDeploymentView() || !/^appcontexts:[^:]+$/i.test( path ) ) return undefined;
        const prefix = path.toLowerCase() + ':';
        const apps = this.state()?.apps.filter( a => a.appPath.toLowerCase().startsWith( prefix ) ) ?? [];
        return apps.length > 0 ? { path, name: path.substring( path.indexOf( ':' ) + 1 ), apps } : undefined;
    } );

    /**
     * The packages of the selected AppContext (Q5): one row per package that one of its Apps references (a head or
     * brought), its state in each App; the heads (in any App) first, then the transitive ones. Nothing is written at the
     * AppContext level.
     */
    readonly appContextPackages = computed( () => this.#packageRows( this.selectedAppContext()?.apps ?? [] ) );

    /** The packages of the selected AppContext that are a head of at least one of its Apps (always shown). */
    readonly appContextDirectPackages = computed( () => this.appContextPackages().filter( r => r.hasHead ) );

    /** The packages of the selected AppContext that are only transitive (no head in any App): below a toggle. */
    readonly appContextTransitivePackages = computed( () => this.appContextPackages().filter( r => !r.hasHead ) );

    /** The packages of the selected App, as the ones of an AppContext: its heads, then the others below a toggle. */
    readonly appPackages = computed( () => {
        const a = this.selectedApp();
        return this.#packageRows( a ? [a] : [] );
    } );

    readonly appDirectPackages = computed( () => this.appPackages().filter( r => r.hasHead ) );

    readonly appTransitivePackages = computed( () => this.appPackages().filter( r => !r.hasHead ) );

    /** Whether the transitive packages of the page (an AppContext, an App) are shown (closed by default). */
    readonly transitiveOpen = signal( false );

    /**
     * The local code of the selected App: its projects (the App project first, then the ones that it references) with
     * their CKomposable Types (null while a project is not analyzed), their count when all of them are analyzed.
     */
    readonly selectedAppLocalCode = computed( () => {
        const a = this.selectedApp();
        if( !a || a.localProjects.length === 0 ) return undefined;
        const analyzed = new Map( ( this.state()?.localAssemblies ?? [] ).map( l => [l.name.toLowerCase(), l.types] ) );
        const projects = a.localProjects.map( name => ( { name, types: analyzed.get( name.toLowerCase() ) ?? null } ) );
        const count = projects.every( p => p.types !== null )
                        ? projects.reduce( ( n, p ) => n + p.types!.length, 0 )
                        : null;
        return { appProject: a.localProjects[0], projects, count };
    } );

    /** Whether the CKomposable Types of the local code of an App are listed (closed by default). */
    readonly localCodeOpen = signal( false );

    /** The tooltip of a package: its number of CKomposable Types, then its description. */
    packageTooltip( packageId: string ): string {
        const info = this.#packagesById().get( packageId.toLowerCase() );
        if( !info ) return '';
        const count = this.#translate.instant( info.cKomposableTypeCount === 1 ? 'CK.Configurator.Editor.Package.TypesOne' : 'CK.Configurator.Editor.Package.TypesCount',
                                               { count: info.cKomposableTypeCount } );
        return info.description ? `${count} ${info.description}` : count;
    }

    #packageRows( apps: ReadonlyArray<EditorApp> ): ReadonlyArray<AppContextPackageRow> {
        const ids = new Map<string, string>();
        for( const a of apps ) {
            for( const p of [...a.heads, ...a.brought.map( b => b.packageId )] ) {
                if( !ids.has( p.toLowerCase() ) ) ids.set( p.toLowerCase(), p );
            }
        }
        const has = ( list: ReadonlyArray<string>, p: string ) => list.some( x => x.toLowerCase() === p.toLowerCase() );
        const rows = [...ids.values()].map( packageId => {
            const cells = apps.map( app => {
                const brought = app.brought.find( b => b.packageId.toLowerCase() === packageId.toLowerCase() );
                const state: AppContextCellState = has( app.excludedPackages, packageId ) ? 'excluded'
                                                    : has( app.cut, packageId ) ? 'cut'
                                                    : has( app.heads, packageId ) ? 'head'
                                                    : brought ? 'brought'
                                                    : 'none';
                return { app, state, by: brought?.broughtBy ?? [] };
            } );
            return { packageId, cells, hasHead: cells.some( c => c.state === 'head' ) };
        } );
        return rows.sort( ( x, y ) => (x.hasHead === y.hasHead ? 0 : x.hasHead ? -1 : 1)
                                      || x.packageId.localeCompare( y.packageId ) );
    }

    /** The projects of the selected App (any view), from the central configuration: the App, its "Types" or its "ExcludedTypes". */
    readonly selectedAppProjects = computed<EditorAppProjects | undefined>( () => {
        const p = this.selectedPath()?.toLowerCase();
        if( !p ) return undefined;
        for( const c of this.state()?.appContexts ?? [] ) {
            const a = c.apps.find( a => {
                const app = a.path.toLowerCase();
                return p === app || p === app + ':types' || p === app + ':excludedtypes';
            } );
            if( a ) return a;
        }
        return undefined;
    } );

    /** The folder of a file. */
    folderOf( file: string ): string {
        return file.replace( /[\\/][^\\/]*$/, '' );
    }

    /** A path relative to the folder of the solution (the path itself when it is outside). */
    relative( path: string ): string {
        const f = this.state()?.folder;
        return f && path.toLowerCase().startsWith( f.toLowerCase() ) && /^[\\/]/.test( path.substring( f.length ) )
                ? path.substring( f.length + 1 )
                : path;
    }

    /** The name of a file or of a folder. */
    nameOf( path: string ): string {
        return path.replace( /^.*[\\/]/, '' );
    }

    /** Opens an item of the solution with the operating system: a folder in its file manager, a file with its application. */
    async openItemAsync( item: string, path?: string ): Promise<void> {
        const c = new OpenSolutionItemCommand();
        c.item = item;
        c.path = path;
        c.deployment = this.view() ?? undefined;
        try {
            await this.#cris.sendOrThrowAsync( c );
        } catch( e ) {
            this.error.set( String( e ) );
        }
    }

    /**
     * Opens the "Rename" dialog of an AppContext or of an App. The single App of an AppContext, named after it, is
     * renamed with its AppContext.
     */
    startRename( path: string ): void {
        const s = this.state();
        if( !s ) return;
        const lower = path.toLowerCase();
        let ctx = s.appContexts.find( c => c.path.toLowerCase() === lower );
        let app: EditorAppProjects | undefined;
        if( !ctx ) {
            ctx = s.appContexts.find( c => c.apps.some( a => a.path.toLowerCase() === lower ) );
            app = ctx?.apps.find( a => a.path.toLowerCase() === lower );
            if( !ctx || !app ) return;
        }
        const single = ctx.apps.length === 1 && /:app$/i.test( ctx.apps[0].path ) && !this.hasProperty( ctx.apps[0].path + ':Name' );
        if( app && single ) app = undefined;
        const ctxName = ctx.path.substring( ctx.path.indexOf( ':' ) + 1 );
        let d: RenameDialog;
        if( !app ) {
            d = { path: ctx.path, kind: 'AppContext', name: ctxName, prefix: '', suffix: '.Builder', withApp: single, newName: ctxName, renameFolder: true };
        } else {
            // The party: the key in "Apps", or the "Name" of the single App.
            const iApps = app.path.toLowerCase().indexOf( ':apps:' );
            const nameNode = this.#nodesByPath().get( (app.path + ':Name').toLowerCase() );
            const party = iApps >= 0 ? app.path.substring( iApps + 6 ) : (nameNode?.value ? JSON.parse( nameNode.value ) as string : '');
            const bare = party.substring( party.indexOf( '$' ) + 1 );
            // The prefix of the project name: the domain of the solution ("Demo.").
            const project = this.nameOf( app.appProject ).replace( /\.App\.csproj$/i, '' );
            const prefix = project.toLowerCase().endsWith( bare.toLowerCase() ) ? project.substring( 0, project.length - bare.length ) : '';
            d = { path: app.path, kind: 'App', name: bare, prefix, suffix: '.App', withApp: false, newName: bare, renameFolder: false };
        }
        this.renameImpact.set( null );
        this.renameDialog.set( d );
    }

    /** The domain of the solution, its "GlobalDomainPrefix" and the prefix of the names of the projects of the Apps ("Demo."). */
    readonly domainInfo = computed( () => {
        const domain = this.#stringValue( 'Domain' );
        if( domain == null ) return undefined;
        const prefix = this.#stringValue( 'GlobalDomainPrefix' );
        return { domain, prefix, projects: projectPrefix( domain, prefix ) };
    } );

    #stringValue( path: string ): string | undefined {
        const v = this.#nodesByPath().get( path.toLowerCase() )?.value;
        if( v == null ) return undefined;
        try {
            const s = JSON.parse( v );
            return typeof s === 'string' ? s : undefined;
        } catch {
            return undefined;
        }
    }

    /** Opens the "Rename" dialog of the domain of the solution: its "Domain" and its "GlobalDomainPrefix". */
    startRenameDomain(): void {
        const i = this.domainInfo();
        if( !i ) return;
        this.renameImpact.set( null );
        this.renameDialog.set( { path: '', kind: 'Domain', name: i.domain, prefix: '', suffix: '', withApp: false, newName: i.domain, renameFolder: false,
                                 prefixName: i.prefix ?? '', newPrefix: i.prefix ?? '' } );
    }

    /** The "GlobalDomainPrefix" of the "Rename" dialog of the domain changed. */
    onRenamePrefixInput( newPrefix: string ): void {
        const d = this.renameDialog();
        if( !d ) return;
        this.renameDialog.set( { ...d, newPrefix } );
        clearTimeout( this.#renameTimer );
        this.#renameTimer = setTimeout( () => this.#updateRenameImpactAsync(), 250 );
    }

    /** The prefix of the names of the projects of the Apps with the domain of the "Rename" dialog ("Demo."). */
    renameProjectPrefix( d: RenameDialog ): string {
        return projectPrefix( d.newName.trim(), d.newPrefix?.trim() || undefined );
    }

    /** The name of the "Rename" dialog changed: what the rename changes is computed again (after a pause in the typing). */
    onRenameInput( newName: string ): void {
        const d = this.renameDialog();
        if( !d ) return;
        this.renameDialog.set( { ...d, newName } );
        clearTimeout( this.#renameTimer );
        this.#renameTimer = setTimeout( () => this.#updateRenameImpactAsync(), 250 );
    }

    onRenameFolder( renameFolder: boolean ): void {
        const d = this.renameDialog();
        if( !d ) return;
        this.renameDialog.set( { ...d, renameFolder } );
        this.#updateRenameImpactAsync();
    }

    cancelRename(): void {
        clearTimeout( this.#renameTimer );
        ++this.#renameQuery;
        this.renameDialog.set( null );
        this.renameImpact.set( null );
    }

    async #updateRenameImpactAsync(): Promise<void> {
        const d = this.renameDialog();
        if( !d ) return;
        const q = ++this.#renameQuery;
        const newName = d.newName.trim();
        if( d.kind === 'Domain' ) {
            if( !newName || (newName === d.name && (d.newPrefix ?? '').trim() === d.prefixName) ) {
                this.renameImpact.set( null );
                return;
            }
            const dc = new GetDomainRenameImpactQCommand();
            dc.domain = newName;
            dc.globalDomainPrefix = d.newPrefix?.trim() || undefined;
            try {
                const i = await this.#cris.sendOrThrowAsync( dc ) as RenameImpact;
                if( q === this.#renameQuery ) this.renameImpact.set( i );
            } catch( e ) {
                if( q === this.#renameQuery ) this.error.set( String( e ) );
            }
            return;
        }
        if( !newName || newName === d.name ) {
            this.renameImpact.set( null );
            return;
        }
        const c = new GetRenameImpactQCommand();
        c.path = d.path;
        c.newName = newName;
        c.renameFolder = d.renameFolder;
        try {
            const i = await this.#cris.sendOrThrowAsync( c ) as RenameImpact;
            if( q === this.#renameQuery ) this.renameImpact.set( i );
        } catch( e ) {
            if( q === this.#renameQuery ) this.error.set( String( e ) );
        }
    }

    /** Renames the AppContext or the App of the dialog, then selects it. */
    async confirmRenameAsync(): Promise<void> {
        const d = this.renameDialog();
        const i = this.renameImpact();
        if( !d || !i || i.error || this.busy() ) return;
        if( !await this.#saveFirstAsync() ) return;
        if( d.kind === 'Domain' ) {
            const dc = new RenameDomainCommand();
            dc.domain = d.newName.trim();
            dc.globalDomainPrefix = d.newPrefix?.trim() || undefined;
            await this.runAsync( dc );
            if( !this.error() ) this.cancelRename();
            return;
        }
        const c = new RenameCommand();
        c.path = d.path;
        c.newName = d.newName.trim();
        c.renameFolder = d.renameFolder;
        await this.runAsync( c );
        if( !this.error() ) {
            this.cancelRename();
            if( i.newPath ) this.select( i.newPath );
        }
    }

    /** The selected AppContext (any view): the folder of its Builder. */
    readonly selectedAppContextInfo = computed( () => {
        const path = this.selectedPath()?.toLowerCase();
        return path ? this.state()?.appContexts.find( c => c.path.toLowerCase() === path ) : undefined;
    } );

    /**
     * The written properties of the view by their path in lower case (the paths are case insensitive); a removed one, an
     * absent locked one and an implicit real object or singleton are not.
     */
    readonly #nodesByPath = computed( () => {
        const m = new Map<string, EditorNode>();
        for( const n of this.state()?.nodes ?? [] ) {
            if( n.origin !== 'Removed' && n.kind !== 'Absent' && n.kind !== 'Implicit' ) m.set( n.path.toLowerCase(), n );
        }
        return m;
    } );

    /** Whether the view has a property (case insensitive). */
    hasProperty( path: string ): boolean {
        return this.#nodesByPath().has( path.toLowerCase() );
    }

    /** The App of a path (the App or a property in it). */
    appOf( path: string ): EditorApp | undefined {
        const p = path.toLowerCase();
        let found: EditorApp | undefined;
        for( const a of this.state()?.apps ?? [] ) {
            const app = a.appPath.toLowerCase();
            if( (p === app || p.startsWith( app + ':' )) && (!found || app.length > found.appPath.length) ) found = a;
        }
        return found;
    }

    /**
     * The configurable real objects of the selected AppContext: the ones in the computed set of one of its Apps (they
     * come with their package, no checkbox), with the Apps that hold them.
     */
    readonly selectedAppContextRealObjects = computed( () => {
        const ctx = this.selectedAppContext();
        if( !ctx ) return [];
        return this.types().filter( t => t.kind === 'ConfigurableRealObject' )
                           .map( type => ( { type, apps: ctx.apps.filter( a => a.isComputed && a.configurableTypes.includes( type.typeName ) ).map( a => a.appName ) } ) )
                           .filter( r => r.apps.length > 0 )
                           .sort( ( x, y ) => x.type.name.localeCompare( y.type.name ) );
    } );

    /** The configurable singletons of the set of the selected App (M4: they come with their package, no checkbox). */
    readonly selectedAppSingletons = computed( () => {
        const a = this.selectedApp();
        if( !a?.isComputed ) return [];
        const inSet = new Set( a.configurableTypes );
        return this.types().filter( t => t.kind === 'ConfigurableSingleton' && inSet.has( t.typeName ) )
                                  .sort( ( x, y ) => x.name.localeCompare( y.name ) );
    } );

    /**
     * The App whose commands are read: the App of the selected node (FE4-d: the preview of a frontier compares it with the
     * build's list of its owner). Its "Cris Handling" page shows them.
     */
    readonly commandsReadPath = computed( () => {
        const p = this.selectedPath();
        return p ? this.crisHandlingApp() ?? this.appOf( p )?.appPath : undefined;
    } );
    /** The commands of the App as its last build describes them (IGetAppCommandsQCommand), null until they are read. */
    readonly appCommands = signal<AppCommands | null>( null );

    /**
     * The build's list of the commands of the owner of a frontier (FE4-d), by the path of the frontier: a client by its
     * name, a remote by its path. Undefined for a named frontier, an owner in a "Defaults", or while the commands of its
     * App are not read.
     */
    readonly frontierBuild = ( path: string ): FrontierBuild | undefined => {
        const ac = this.appCommands();
        const app = this.commandsReadPath();
        if( !ac || ac.error || !app || !path.toLowerCase().startsWith( app.toLowerCase() + ':' ) ) return undefined;
        const relative = path.substring( app.length + 1 );
        const segments = relative.toLowerCase().split( ':' );
        if( segments.includes( 'frontiers' ) || segments.includes( 'defaults' ) ) return undefined;
        const build = { builtAt: ac.builtAt ?? undefined, changedSince: ac.changedSince };
        const client = /^AppIdentity:Local:PartyClient:([^:]+):/i.exec( relative );
        if( client ) {
            const c = ac.clients.find( x => x.name.toLowerCase() === client[1].toLowerCase() );
            return { ...build, commands: c?.commands };
        }
        const r = ac.remotes.filter( x => relative.toLowerCase().startsWith( x.path.toLowerCase() + ':' ) )
                            .sort( ( a, b ) => b.path.length - a.path.length )[0];
        return r || relative.toLowerCase().startsWith( 'appidentity:remotes:' ) ? { ...build, commands: r?.commands } : undefined;
    };
    #commandsRequest = 0;

    async #readAppCommandsAsync( appPath: string ): Promise<void> {
        const request = ++this.#commandsRequest;
        const c = new GetAppCommandsQCommand();
        c.appPath = appPath;
        c.deployment = this.view() ?? undefined;
        try {
            const r = await this.#cris.sendOrThrowAsync( c ) as AppCommands;
            if( request === this.#commandsRequest ) this.appCommands.set( r );
        } catch( e ) {
            if( request === this.#commandsRequest ) this.error.set( String( e ) );
        }
    }

    /**
     * The tooltip of the page of the source file of a type (or of its configuration model): the page of a type of the
     * local code is the one of the commit of its build, it exists once that commit is pushed.
     */
    sourcePageTip( t: ConfigurableTypeInfo, typeName: string ): string {
        return this.#translate.instant( t.isLocal ? 'CK.Configurator.Editor.LocalSourcePage' : 'CK.Configurator.Editor.SourcePage', { type: typeName } );
    }

    /** The short name of a command (its namespace is in its tooltip). */
    shortName( name: string ): string {
        return name.substring( name.lastIndexOf( '.' ) + 1 );
    }

    // The items of a level (IGetLevelItemsQCommand), undefined on error (reported when the request is still the last one).
    async #queryLevelItemsAsync( d: Level, isLast: () => boolean ): Promise<LevelItem[] | undefined> {
        const c = new GetLevelItemsQCommand();
        c.path = d.path;
        c.kind = d.kind;
        c.ownerTypeName = d.ownerTypeName;
        c.deployment = this.view() ?? undefined;
        let items: EditorLevelItem[];
        try {
            items = await this.#cris.sendOrThrowAsync( c ) as EditorLevelItem[];
        } catch( e ) {
            if( isLast() ) this.error.set( String( e ) );
            return undefined;
        }
        const types = new Map( this.types().map( t => [t.typeName, t] ) );
        return items.flatMap( i => {
            const type = types.get( i.typeName );
            return type ? [{ type, state: i.state as LevelItem['state'], source: i.source as LevelItem['source'], from: i.from ?? null,
                             inheritedOn: i.inheritedOn, excludedBy: i.excludedBy ?? null, disabledBy: i.disabledBy ?? null, requiredBy: i.requiredBy ?? null,
                             requires: i.requires }] : [];
        } );
    }

    /**
     * The items of the selected level (LF1-LF4, M1-M3, S18): the configurable types of its kind (the features of a party,
     * a remote, a "Defaults" or a client, the options of a feature) with their state, and the ones that another package
     * brings ("Package"). The backend computes them (IGetLevelItemsQCommand): what a level inherits is found as the run
     * time finds it (its "Defaults" above, the central "Defaults:App"); they are read again when the state changes.
     */
    readonly selectedLevelItems = signal<ReadonlyArray<LevelItem>>( [] );

    /** The items of the selected level that the App has (in its set, or excluded from it). */
    readonly levelAvailable = computed( () => this.selectedLevelItems().filter( i => i.state !== 'Package' ) );

    /** The items of the selected level that another package brings (central view: the App can reference it). */
    readonly levelPackages = computed( () => this.isDeploymentView() ? [] : this.selectedLevelItems().filter( i => i.state === 'Package' ) );
    #selectedLevelRequest = 0;

    async #loadSelectedLevelItemsAsync( n: EditorNode | undefined ): Promise<void> {
        const request = ++this.#selectedLevelRequest;
        const d = n ? this.#levelOf( n ) : undefined;
        if( !d ) {
            this.selectedLevelItems.set( [] );
            return;
        }
        const items = await this.#queryLevelItemsAsync( d, () => request === this.#selectedLevelRequest );
        if( items && request === this.#selectedLevelRequest ) this.selectedLevelItems.set( items );
    }

    /** The node of a property, whatever the case of its path (undefined when it is not written). */
    nodeAt( path: string ): EditorNode | undefined {
        return this.#nodesByPath().get( path.toLowerCase() );
    }

    /** The errors and the warnings of the node of an item of a level and of its content. */
    levelItemProblems( levelPath: string, item: LevelItem ): { errors: number, warnings: number } {
        const p = `${levelPath}:${item.type.name}`.toLowerCase();
        const mine = this.problems().filter( x => {
            const q = x.path.toLowerCase();
            return q === p || q.startsWith( p + ':' );
        } );
        return { errors: mine.filter( x => x.severity === 'Error' ).length, warnings: mine.filter( x => x.severity === 'Warning' ).length };
    }

    /** What a level edits at a property (its features or its options), undefined when it is not a level. */
    levelKind( n: EditorNode ): LevelKind | undefined {
        switch( n.role ) {
            case 'Party':
            case 'Remote':
            case 'PartyDefaults': return 'Features';
            case 'Client': return 'ClientFeatures';
            case 'PartyFeature': return n.kind === 'Absent' ? undefined : 'Options';
            case 'ClientFeature': return n.kind === 'Absent' ? undefined : 'ClientOptions';
        }
        return undefined;
    }

    // The level of a property: its path, what it edits and the owner of the options (undefined when it is not a level).
    #levelOf( n: EditorNode ): Level | undefined {
        const kind = this.levelKind( n );
        if( !kind ) return undefined;
        const ownerTypeName = kind === 'Options' || kind === 'ClientOptions' ? this.typeOf( n )?.typeName : undefined;
        return { path: n.path, kind, ownerTypeName };
    }

    /** The App of the selected level: whether its set is computed (otherwise every type of the catalog is listed). */
    readonly levelApp = computed( () => {
        const n = this.selected();
        return n && this.levelKind( n ) ? this.appOf( n.path ) : undefined;
    } );

    /** Whether a level is a "Defaults": it declares or not (three states), a party has or not (a checkbox). */
    isDefaultsLevel( n: EditorNode ): boolean {
        return n.role === 'PartyDefaults';
    }

    /** The state of an item in a "Defaults": not declared (it inherits), declared on (true or a section) or off. */
    defaultsState( levelPath: string, item: LevelItem ): 'Inherit' | 'On' | 'Off' {
        const own = this.#nodesByPath().get( `${levelPath}:${item.type.name}`.toLowerCase() );
        return !own ? 'Inherit' : own.kind === 'Object' || own.value !== 'false' ? 'On' : 'Off';
    }

    /** Sets the state of an item in a "Defaults": its declaration is removed (inherit), written true or false. */
    setDefaultsItemAsync( levelPath: string, item: LevelItem, state: 'Inherit' | 'On' | 'Off' ): Promise<void> {
        if( item.state === 'Excluded' || state === this.defaultsState( levelPath, item ) ) return Promise.resolve();
        const path = `${levelPath}:${item.type.name}`;
        const own = this.#nodesByPath().get( path.toLowerCase() );
        if( state === 'Inherit' ) return own ? this.removeAsync( own.path ) : Promise.resolve();
        const c = new SetValueCommand();
        c.path = own?.path ?? path;
        c.json = state === 'On' ? 'true' : 'false';
        c.createPath = true;
        return this.runAsync( c );
    }

    /** The property of an item of a level, written or implicit (an active feature that the level doesn't write). */
    itemNode( levelPath: string, item: LevelItem ): EditorNode | undefined {
        const p = `${levelPath}:${item.type.name}`.toLowerCase();
        return this.state()?.nodes.find( n => n.path.toLowerCase() === p && n.origin !== 'Removed' && n.kind !== 'Absent' );
    }

    /**
     * Plugs an item of a level (M3): what the level writes differs from what it inherits (true), or what it writes
     * otherwise is removed. Its requirements that are not plugged are plugged with it, once confirmed: in the party, for
     * a client feature that requires a party feature. A requirement that several items satisfy, or that only another
     * package brings, is chosen in the confirmation.
     */
    plugAsync( n: EditorNode, item: LevelItem ): Promise<void> {
        return item.state === 'Off' ? this.#plugOrUnplugAsync( n, item, true ) : Promise.resolve();
    }

    /**
     * Unplugs an item of a level (M3): what the level writes differs from what it inherits (false), or what it writes
     * otherwise is removed. The items that require it are unplugged with it, once confirmed (the clients of a party too):
     * the run time doesn't unplug a feature whose requirement is missing, its party fails.
     */
    unplugAsync( n: EditorNode, item: LevelItem ): Promise<void> {
        return item.state === 'On' ? this.#plugOrUnplugAsync( n, item, false ) : Promise.resolve();
    }

    async #plugOrUnplugAsync( n: EditorNode, item: LevelItem, plug: boolean ): Promise<void> {
        const level = this.#levelOf( n );
        if( !level ) return;
        const impact = await this.#queryPlugImpactAsync( level, item, plug, [] );
        if( !impact ) return;
        // Alone: no confirmation.
        if( impact.edits.length === 1 && impact.choices.length === 0 ) return this.#applyAsync( impact.edits );
        this.plugDialog.set( { level, item, plug, chosen: [], impact } );
    }

    // The impact of plugging or unplugging an item (IGetPlugImpactQCommand), undefined on error.
    async #queryPlugImpactAsync( level: Level, item: LevelItem, plug: boolean, chosen: ReadonlyArray<string> ): Promise<PlugImpact | undefined> {
        const c = new GetPlugImpactQCommand();
        c.path = level.path;
        c.kind = level.kind;
        c.ownerTypeName = level.ownerTypeName;
        c.typeName = item.type.typeName;
        c.plug = plug;
        c.chosen.push( ...chosen );
        c.deployment = this.view() ?? undefined;
        try {
            return await this.#cris.sendOrThrowAsync( c ) as PlugImpact;
        } catch( e ) {
            this.error.set( String( e ) );
            return undefined;
        }
    }

    // Applies edits in one edit (one undo step).
    async #applyAsync( edits: ReadonlyArray<{ readonly path: string, readonly json?: string }> ): Promise<void> {
        const c = new SetValuesCommand();
        for( const e of edits ) {
            const v = new PropertyValue();
            v.path = e.path;
            v.json = e.json;
            c.values.push( v );
        }
        await this.runAsync( c );
    }

    /** The confirmation of plugging or unplugging an item that changes others (shown when not null). */
    readonly plugDialog = signal<PlugDialog | null>( null );

    /** Whether the "Plug" confirmation can be confirmed: no requirement remains to be chosen. */
    readonly plugValid = computed( () => this.plugDialog()?.impact.choices.length === 0 );

    /** The candidate chosen for a requirement of the confirmation, null when none is. */
    chosenOf( c: PlugChoice ): string | null {
        const chosen = this.plugDialog()?.chosen ?? [];
        return c.candidates.find( x => chosen.includes( x.typeName ) )?.typeName ?? null;
    }

    /** Chooses the candidate of a requirement: the impact is computed again (the candidate's own requirements follow). */
    async choosePlugCandidateAsync( c: PlugChoice, typeName: string ): Promise<void> {
        const d = this.plugDialog();
        if( !d ) return;
        const chosen = [...d.chosen.filter( n => !c.candidates.some( x => x.typeName === n ) ), typeName];
        const impact = await this.#queryPlugImpactAsync( d.level, d.item, d.plug, chosen );
        if( impact && this.plugDialog() === d ) this.plugDialog.set( { ...d, chosen, impact } );
    }

    /** Applies the edits of the confirmation, in one edit (one undo step). */
    async confirmPlugAsync(): Promise<void> {
        const d = this.plugDialog();
        if( !d || (d.plug && !this.plugValid()) ) return;
        await this.#applyAsync( d.impact.edits );
        if( !this.error() ) this.plugDialog.set( null );
    }

    /** Adds the package of a candidate of the "Plug" confirmation: the confirmation closes, the item is plugged again. */
    async addCandidatePackageAsync( candidate: PlugCandidate ): Promise<void> {
        const app = this.levelApp();
        const type = this.types().find( t => t.typeName === candidate.typeName );
        if( !app || !type ) return;
        this.plugDialog.set( null );
        await this.addPackageAsync( app.appPath, type.packageId );
    }

    /** The package of a candidate of the "Plug" confirmation. */
    candidatePackage( candidate: PlugCandidate ): string | undefined {
        return this.types().find( t => t.typeName === candidate.typeName )?.packageId;
    }

    /**
     * The packages of the "Add a package" panel that match its filter (their identifier contains it), alphabetically: the
     * Model packages of the set of the App (grayed), then its candidates, selected, brought by the selection (its impact),
     * cut or free.
     */
    readonly addRows = computed<ReadonlyArray<AddPackageRow>>( () => {
        const d = this.addDialog();
        if( !d ) return [];
        const app = this.state()?.apps.find( a => a.appPath === d.appPath );
        const f = this.candidateFilter().trim().toLowerCase();
        const selected = new Set( d.selected.map( s => s.toLowerCase() ) );
        const added = new Set( this.impact()?.newPackages.map( p => p.toLowerCase() ) ?? [] );
        const excluded = new Set( app?.excludedPackages.map( p => p.toLowerCase() ) ?? [] );
        const rows = new Map<string, Omit<AddPackageRow, 'before' | 'match' | 'after'>>();
        for( const k of app?.kept ?? [] ) {
            if( k.isLocal ) continue;
            const info = this.#packagesById().get( k.packageId.toLowerCase() );
            rows.set( k.packageId.toLowerCase(), {
                packageId: k.packageId,
                state: k.isHead ? 'head' : 'brought',
                configurableTypes: info?.configurableTypes.map( t => t.substring( Math.max( t.lastIndexOf( '.' ), t.lastIndexOf( '+' ) ) + 1 ) ) ?? [],
                spaces: info?.spaces ?? [],
                cutBy: []
            } );
        }
        for( const c of this.candidates() ) {
            const id = c.packageId.toLowerCase();
            if( rows.has( id ) ) continue;
            const state: AddPackageRowState = selected.has( id ) ? 'selected'
                                              : added.has( id ) ? 'added'
                                              : excluded.has( id ) ? 'excluded'
                                              : c.cutBy.length > 0 ? 'cut'
                                              : 'free';
            rows.set( id, { packageId: c.packageId, state, configurableTypes: c.configurableTypes, spaces: this.#packagesById().get( id )?.spaces ?? [], cutBy: c.cutBy } );
        }
        const result: AddPackageRow[] = [];
        for( const r of rows.values() ) {
            const i = f ? r.packageId.toLowerCase().indexOf( f ) : 0;
            if( i < 0 ) continue;
            result.push( f ? { ...r, before: r.packageId.substring( 0, i ), match: r.packageId.substring( i, i + f.length ), after: r.packageId.substring( i + f.length ) }
                           : { ...r, before: r.packageId, match: '', after: '' } );
        }
        return result.sort( ( x, y ) => x.packageId.localeCompare( y.packageId ) );
    } );

    /** The number of packages that the selection of the "Add a package" panel adds to the set: the selected and what they bring. */
    readonly addNewCount = computed( () => {
        const d = this.addDialog();
        if( !d ) return 0;
        return new Set( [...d.selected, ...this.impact()?.newPackages ?? []].map( p => p.toLowerCase() ) ).size;
    } );

    /** The requirements of the selected candidates that are in the set but don't open them (J1): none of their features is declared. */
    readonly addClosedBy = computed( () => {
        const selected = new Set( this.addDialog()?.selected.map( s => s.toLowerCase() ) ?? [] );
        const seen = new Set<string>();
        return this.candidates().filter( c => selected.has( c.packageId.toLowerCase() ) )
                                .flatMap( c => c.closedBy )
                                .filter( r => !seen.has( r.packageId.toLowerCase() ) && !!seen.add( r.packageId.toLowerCase() ) );
    } );

    constructor() {
        // The state of the backend (a document may be opened).
        void this.runAsync( new GetEditorStateQCommand() );
        // FE3: the candidates of the frontier editors, for the App of the selected page when its model has a Cris frontier,
        // again at each state (an edit may change the set of the App or its named frontiers).
        effect( () => {
            const f = this.selectedForm();
            const n = this.selected();
            this.state();
            const app = f && n && f.schema.includes( crisFrontierModel ) ? this.appOf( n.path )?.appPath : undefined;
            untracked( () => void this.#loadFrontierCandidatesAsync( app ) );
        } );
        // DS4: the types that the "Types" of the selected client can name, again at each state (an edit may change the set
        // of its App).
        effect( () => {
            const n = this.selected();
            this.state();
            const app = n?.role === 'Client' ? this.appOf( n.path )?.appPath : undefined;
            untracked( () => void this.#loadClientTypeCandidatesAsync( app ) );
        } );
        // The catalog of the document is opened (S3): it types and checks the document. Only when the catalog of the
        // document changes (U4): a catalog opened by the user (another profile, to compare it or to change to it) stays.
        let documentCatalog: string | undefined;
        effect( () => {
            const s = this.state();
            if( !s?.catalogWorld || !s.catalogVersion ) {
                documentCatalog = undefined;
                return;
            }
            const key = `${s.folder}|${s.catalogWorld}|${s.catalogVersion}`;
            if( key === documentCatalog ) return;
            documentCatalog = key;
            const o = untracked( () => this.source.opened() );
            if( o?.world === s.catalogWorld && o.version === s.catalogVersion ) return;
            if( untracked( () => this.source.opening() ) ) return;
            void this.openCatalogAsync( s.catalogWorld, s.catalogVersion );
        } );
        // A solution without AppContext: the "Partytecture" is where its first party is added (it can be collapsed).
        const hasNoAppContext = computed( () => { const s = this.state(); return !!s?.folder && s.appContexts.length === 0; } );
        effect( () => {
            if( hasNoAppContext() ) untracked( () => this.partytecture.update( p => ( { ...p, isOpen: true } ) ) );
        } );
        // The value input follows the selection; the edit of the comment of a page is dropped when the page changes.
        effect( () => {
            const n = this.selected();
            untracked( () => this.valueText.set( n?.value ?? '' ) );
        } );
        effect( () => {
            this.selectedPath();
            this.view();
            untracked( () => this.commentEdit.set( null ) );
        } );
        // "Edit as JSON": the source text of the value with the comment above the property (an object node has no value,
        // a node's comment is not its source text), read again after each edit.
        effect( () => {
            const n = this.selected();
            const open = this.jsonOpen();
            untracked( () => {
                this.jsonSource.set( null );
                if( open && n && jsonKinds.has( n.kind ) ) void this.#readJsonSourceAsync( n );
            } );
        } );
        // The commands of the selected App (D1): read when it is selected, again when the view changes and
        // when its "Cris Handling" page opens (a build may have written them since).
        let commandsOf: string | undefined;
        effect( () => {
            const p = this.commandsReadPath();
            const view = this.view();
            this.crisHandlingApp();
            untracked( () => {
                const key = p ? `${view ?? ''}|${p}` : undefined;
                if( key !== commandsOf ) {
                    commandsOf = key;
                    this.appCommands.set( null );
                }
                if( p ) void this.#readAppCommandsAsync( p );
            } );
        } );
        // The items of the selected level (LF1) follow the selection, the state and the view.
        effect( () => {
            const n = this.selected();
            this.state();
            this.view();
            this.types();
            untracked( () => void this.#loadSelectedLevelItemsAsync( n ) );
            untracked( () => void this.#loadSelectedItemAsync( n ) );
        } );
        // While the builders check the saved configuration, the state is polled.
        effect( () => {
            const running = this.state()?.checkStatus === 'Running';
            clearTimeout( this.#pollTimer );
            if( running ) this.#pollTimer = setTimeout( () => void this.#pollAsync(), checkPollingMs );
        } );
        effect( () => {
            const next = this.#nextPath();
            if( next !== undefined && !this.modelForm()?.hasPending() ) untracked( () => this.select( next ) );
        } );
        inject( DestroyRef ).onDestroy( () => clearTimeout( this.#pollTimer ) );
    }

    async #pollAsync(): Promise<void> {
        if( this.busy() ) {
            this.#pollTimer = setTimeout( () => void this.#pollAsync(), checkPollingMs );
            return;
        }
        const c = new GetEditorStateQCommand();
        c.deployment = this.view() ?? undefined;
        try {
            const s = await this.#cris.sendOrThrowAsync( c ) as EditorState;
            // The view may have changed meanwhile: only a state of the current view is taken.
            if( s.view == this.view() ) this.#takeState( s );
        } catch {
            // The next command shows the error.
        }
    }

    typeOf( n: EditorNode | undefined ): ConfigurableTypeInfo | undefined {
        if( !n?.typeName ) return undefined;
        const kind = n.role === 'RealObject' ? 'ConfigurableRealObject'
                   : n.role === 'Singleton' ? 'ConfigurableSingleton'
                   : n.role === 'PartyFeature' ? 'PartyFeature'
                   : n.role === 'PartyFeatureOption' ? 'PartyFeatureOption'
                   : n.role === 'ClientFeature' ? 'PartyClientFeature'
                   : n.role === 'ClientFeatureOption' ? 'PartyClientFeatureOption'
                   : undefined;
        return this.types().find( t => t.name === n.typeName && t.kind === kind );
    }

    isObject( n: EditorNode ): boolean {
        return n.kind === 'Object';
    }

    /**
     * The properties that have children in the tree (an implicit one too: the structure of an "AppIdentity"). A child
     * folded into the page of its owner is not in the tree; the Apps of an AppContext are the children of the AppContext
     * (its "Apps" is hidden).
     */
    readonly #parents = computed<ReadonlySet<string>>( () => {
        const shapes = this.shapes();
        const s = new Set<string>();
        for( const n of this.state()?.nodes ?? [] ) {
            if( isHiddenNode( n ) || shapes.get( n.path.toLowerCase() )?.folded ) continue;
            const i = n.path.lastIndexOf( ':' );
            if( i <= 0 ) continue;
            const parent = n.path.substring( 0, i );
            s.add( parent );
            const p = parent.split( ':' );
            if( p.length === 3 && p[0] === 'AppContexts' && p[2].toLowerCase() === 'apps' ) s.add( p[0] + ':' + p[1] );
        }
        return s;
    } );

    /** Whether a property can be collapsed: it has children in the tree (the keys folded into its page are not). */
    canCollapse( n: EditorNode ): boolean {
        return this.#parents().has( n.path ) || this.#crisApps().has( n.path.toLowerCase() );
    }

    toggleCollapsed( n: EditorNode ): void {
        const c = new Set( this.collapsed() );
        if( !c.delete( n.path ) ) c.add( n.path );
        this.collapsed.set( c );
    }

    /**
     * Selects the page of a path: a property that is folded is edited in the page of its owner, which is selected and
     * scrolled to its row (D3).
     */
    select( path: string ): void {
        if( this.modelForm()?.hasPending() ) {
            this.#nextPath.set( path );
            return;
        }
        this.#nextPath.set( undefined );
        const page = this.#crisHandlingAppOf( path ) ? path : this.pageOf( path );
        this.selectedPath.set( page );
        if( page !== path ) this.#scrollToRow( path );
    }

    readonly devSecretsPath = devSecretsPath;

    /** Whether the "#Dev secrets" node is selected. */
    readonly devSecretsSelected = computed( () => this.selectedPath() === devSecretsPath && !this.isDeploymentView() );

    /**
     * The secrets of the "#Dev secrets" page (central view): every name that a handle of the configuration resolves to
     * (a name with a placeholder is the one of a fleet: no development secret), its status and the properties that use
     * it; then the names of #Dev/Secrets.json that no handle uses.
     */
    readonly devSecrets = computed( () => {
        const s = this.state();
        if( !s || this.isDeploymentView() ) return { used: [] as DevSecret[], unused: [] as string[], missing: 0 };
        const byName = new Map<string, { name: string, statuses: string[], usedBy: string[] }>();
        for( const n of s.nodes ) {
            if( !n.secretName || n.secretName.includes( '{' ) || n.origin === 'Removed' ) continue;
            const key = n.secretName.toLowerCase();
            let e = byName.get( key );
            if( !e ) byName.set( key, e = { name: n.secretName, statuses: [], usedBy: [] } );
            if( n.secretStatus ) e.statuses.push( n.secretStatus );
            e.usedBy.push( n.path );
        }
        const rank = ['Missing', 'Default', 'MissingOptional', 'Set'];
        const used = [...byName.values()]
                        .map( e => ( { name: e.name,
                                       // The worst status of its uses (a use may have a development default, another not).
                                       status: e.statuses.sort( ( a, b ) => rank.indexOf( a ) - rank.indexOf( b ) )[0] ?? '',
                                       usedBy: e.usedBy } ) )
                        .sort( ( a, b ) => a.name.localeCompare( b.name ) );
        const unused = s.devSecrets.filter( n => !byName.has( n.toLowerCase() ) );
        return { used, unused, missing: used.filter( e => e.status === 'Missing' ).length };
    } );

    /** The values of the development secrets that were asked to be shown, by name (lower case). */
    readonly revealedSecrets = signal<ReadonlyMap<string, string>>( new Map() );

    /** Shows the value of a development secret (or hides it). */
    async toggleRevealAsync( name: string ): Promise<void> {
        const key = name.toLowerCase();
        const m = new Map( this.revealedSecrets() );
        if( m.delete( key ) ) {
            this.revealedSecrets.set( m );
            return;
        }
        const c = new GetDevSecretQCommand();
        c.name = name;
        try {
            const v = await this.#cris.sendOrThrowAsync( c ) as string | undefined;
            m.set( key, v ?? '' );
            this.revealedSecrets.set( m );
        } catch( e ) {
            this.error.set( String( e ) );
        }
    }

    async setDevSecretAsync( name: string, value: string ): Promise<void> {
        const c = new SetDevSecretCommand();
        c.name = name;
        c.value = value;
        await this.runAsync( c );
        const key = name.toLowerCase();
        if( !this.error() && this.revealedSecrets().has( key ) ) {
            this.revealedSecrets.set( new Map( this.revealedSecrets() ).set( key, value ) );
        }
    }

    async removeDevSecretAsync( name: string ): Promise<void> {
        const c = new RemoveDevSecretCommand();
        c.name = name;
        await this.runAsync( c );
        const m = new Map( this.revealedSecrets() );
        if( m.delete( name.toLowerCase() ) ) this.revealedSecrets.set( m );
    }

    /** The splitter resized the panes (a drag or its collapse arrows): their sizes become percentages. */
    onPanesResize( px: number[] ): void {
        const total = px.reduce( ( a, v ) => a + v, 0 );
        if( total <= 0 || px.length !== 3 ) return;
        const before = this.#currentPanes();
        if( px[0] === 0 && before[0] > 0 ) this.#treeBeforeCollapse = before[0];
        this.paneSizes.set( px.map( v => `${v === 0 ? 0 : v * 100 / total}%` ) );
    }

    /** Collapses the tree (its width goes to the selected property) or restores it. */
    toggleTree(): void {
        const s = this.#currentPanes();
        if( s[0] > 0 ) {
            this.#treeBeforeCollapse = s[0];
            s[1] += s[0];
            s[0] = 0;
        } else {
            const t = Math.max( 5, Math.min( this.#treeBeforeCollapse, s[1] - 10 ) );
            s[0] = t;
            s[1] -= t;
        }
        this.paneSizes.set( s.map( v => `${v}%` ) );
        this.savePanes();
    }

    /** Shows or hides the "Partytecture" panel. */
    togglePartytecture(): void {
        this.partytectureMaximized.set( false );
        this.partytecture.update( p => ( { ...p, isOpen: !p.isOpen } ) );
        this.savePartytecture();
    }

    /** The splitter resized the "Partytecture" panel (a drag or its collapse arrow). */
    onPartytectureResize( px: number[] ): void {
        const total = px.reduce( ( a, v ) => a + v, 0 );
        if( total <= 0 || px.length !== 2 ) return;
        const height = px[0] * 100 / total;
        this.partytectureMaximized.set( false );
        this.partytecture.update( p => ( { isOpen: height > 0, height: height > 0 ? Math.max( 10, Math.min( 90, height ) ) : p.height } ) );
    }

    /** Remembers the "Partytecture" panel. */
    savePartytecture(): void {
        try { localStorage.setItem( partytectureKey, JSON.stringify( this.partytecture() ) ); } catch { }
    }

    /**
     * Selects what a click in the "Partytecture" designates: the party of an App is its "Local" (the nearest page above it
     * when the view doesn't have it: the catalog is not opened and it is not written).
     */
    selectInPartytecture( path: string ): void {
        this.partytectureMaximized.set( false );
        this.select( this.state()?.parties.some( p => p.appPath === path ) ? path + ':AppIdentity:Local' : path );
    }

    /** Connects two Apps drawn in the "Partytecture": each one gets the other as a remote (one undo). */
    async connectAsync( c: { readonly from: string, readonly to: string } ): Promise<void> {
        const to = this.state()?.parties.find( p => p.appPath === c.to );
        if( !to ) return;
        const a = new AddRemoteCommand();
        a.appPath = c.from;
        a.name = to.remoteKey;
        await this.runAsync( a );
        if( !this.error() ) this.select( `${c.from}:AppIdentity:Remotes:${a.name}` );
    }

    /** The Delete key of the "Partytecture" on a connection or a client: the confirmation of its removal. */
    removeInPartytecture( path: string ): void {
        const n = this.#nodesByPath().get( path.toLowerCase() );
        if( n && this.canDestroy( n ) ) this.startDestroy( n );
    }

    /** Opens the contextual menu of something in the "Partytecture" (the one of its row in the tree), or of its background. */
    openPartytectureMenu( m: { readonly event: MouseEvent, readonly path?: string }, rowMenu: NzDropdownMenuComponent, background: NzDropdownMenuComponent ): void {
        const n = m.path ? this.#allNodesByPath().get( m.path.toLowerCase() ) : undefined;
        if( n ) this.openMenu( m.event, n, rowMenu );
        else if( !m.path ) this.#contextMenu.create( m.event, background );
    }

    /** Selects the "Cris Handling" page of an App. */
    selectCrisHandling( appPath: string ): void {
        this.partytectureMaximized.set( false );
        this.select( `${appPath}:${crisHandlingKey}` );
    }

    /** Remembers the sizes of the panes. */
    savePanes(): void {
        const p: PanesState = { sizes: this.#currentPanes(), treeBeforeCollapse: this.#treeBeforeCollapse };
        try { localStorage.setItem( panesKey, JSON.stringify( p ) ); } catch { }
    }

    /** The sizes of the panes in percent (the default ones until they are resized). */
    #currentPanes(): number[] {
        return this.paneSizes()?.map( v => parseFloat( v ) ) ?? [30, 45, 25];
    }

    /** What the frontier editors offer in "Add..." (FE3): the candidates of the App of the selected page. */
    readonly frontierCandidates = signal<FrontierCandidates | undefined>( undefined );
    #frontierQuery = 0;

    // Not busy: the form stays usable while they load.
    async #loadFrontierCandidatesAsync( appPath: string | undefined ): Promise<void> {
        const query = ++this.#frontierQuery;
        if( !appPath ) {
            this.frontierCandidates.set( undefined );
            return;
        }
        const c = new GetFrontierCandidatesQCommand();
        c.appPath = appPath;
        try {
            const r = await this.#cris.sendOrThrowAsync( c ) as FrontierCandidates;
            if( query === this.#frontierQuery ) this.frontierCandidates.set( r );
        } catch {
            // Without the catalog (or the set of the App), "Add..." offers nothing: the entries are typed.
            if( query === this.#frontierQuery ) this.frontierCandidates.set( undefined );
        }
    }

    /** The types in a space of the App of the selected client (DS4), with the client features that cover them. */
    readonly clientTypeCandidates = signal<ReadonlyArray<ClientTypeCandidate> | undefined>( undefined );
    #clientTypeQuery = 0;

    // Not busy: the form stays usable while they load.
    async #loadClientTypeCandidatesAsync( appPath: string | undefined ): Promise<void> {
        const query = ++this.#clientTypeQuery;
        if( !appPath ) {
            this.clientTypeCandidates.set( undefined );
            return;
        }
        const c = new GetClientTypeCandidatesQCommand();
        c.appPath = appPath;
        try {
            const r = await this.#cris.sendOrThrowAsync( c ) as ClientTypeCandidate[];
            if( query === this.#clientTypeQuery ) this.clientTypeCandidates.set( r );
        } catch {
            // Without the catalog (or the set of the App), "Add..." offers nothing: the entries are typed.
            if( query === this.#clientTypeQuery ) this.clientTypeCandidates.set( undefined );
        }
    }

    /**
     * What the "Types" of the selected client offers (DS4): the candidates that one of its active client features covers
     * (written and not off, or active without being written), grouped by their least feature.
     */
    readonly selectedClientTypes = computed<ClientTypeOffer | undefined>( () => {
        const n = this.selected();
        const candidates = this.clientTypeCandidates();
        if( n?.role !== 'Client' || !candidates ) return undefined;
        const prefix = n.path.toLowerCase() + ':';
        const active = new Set<string>();
        for( const c of this.state()?.nodes ?? [] ) {
            const p = c.path.toLowerCase();
            if( !p.startsWith( prefix ) || p.indexOf( ':', prefix.length ) >= 0 || c.origin === 'Removed' ) continue;
            if( c.kind !== 'Absent' && c.kind !== 'Null' && !(c.kind === 'Boolean' && c.value === 'false') ) active.add( c.name.toLowerCase() );
        }
        const groups = new Map<string, { name: string, typeName: string }[]>();
        for( const c of candidates ) {
            // The select shows the written ones as selected (by their name).
            if( !c.features.some( f => active.has( f.toLowerCase() ) ) ) continue;
            const g = groups.get( c.features[0] ) ?? [];
            g.push( { name: c.name, typeName: c.typeName } );
            groups.set( c.features[0], g );
        }
        const missing = groups.size === 0 ? [...new Set( candidates.flatMap( c => c.features ) )] : [];
        return { groups: [...groups].map( ( [feature, types] ) => ( { feature, types } ) ), missing };
    } );

    async #sendAsync<T>( command: any ): Promise<T | undefined> {
        this.busy.set( true );
        this.error.set( null );
        try {
            return await this.#cris.sendOrThrowAsync( command ) as T;
        } catch( e ) {
            this.error.set( String( e ) );
            return undefined;
        } finally {
            this.busy.set( false );
        }
    }

    /**
     * Sends an editor command (on the current view when it has a view) and takes its state: its view becomes the current one.
     * The state is the standard result of the command: a refused command (it doesn't apply to the solution as it is)
     * changed nothing and its messages are the error.
     */
    async runAsync( command: any ): Promise<void> {
        if( 'deployment' in command ) command.deployment = this.view() ?? undefined;
        const s = await this.#sendAsync<EditorState>( command );
        if( s ) {
            this.#takeState( s );
            if( !s.success ) this.error.set( s.userMessages.map( m => m.message ).join( ' ' ) );
        }
    }

    #takeState( s: EditorState ): void {
        this.state.set( s );
        this.view.set( s.view ?? null );
        const selected = this.selectedPath();
        if( !selected ) return;
        const crisApp = this.#crisHandlingAppOf( selected );
        const exists = selected === devSecretsPath ? !s.view
                       : crisApp ? this.#crisApps().has( crisApp.toLowerCase() )
                       : s.nodes.some( n => n.path === selected );
        if( !exists ) this.selectedPath.set( undefined );
    }

    /** Shows another view (the central configuration: null). */
    selectViewAsync( deployment: string | null ): Promise<void> {
        this.view.set( deployment );
        return this.runAsync( new GetEditorStateQCommand() );
    }

    startNewDeployment(): void {
        this.newDeployment.set( { name: '#', base: null, writeValues: true } );
    }

    async createDeploymentAsync(): Promise<void> {
        const f = this.newDeployment();
        if( !f ) return;
        const c = new CreateDeploymentCommand();
        c.name = f.name.trim();
        c.base = f.base ?? undefined;
        c.writeValuesPerDeployment = f.writeValues;
        await this.runAsync( c );
        if( !this.error() ) this.newDeployment.set( null );
    }

    checkAsync(): Promise<void> { return this.runAsync( new CheckSolutionCommand() ); }

    /** Whether the selected property is a modeled section (true or a section of a type that has a model): its form is shown. */
    readonly selectedSchema = computed( () => {
        const n = this.selected();
        const schema = this.selectedType()?.configurationSchema;
        return n && schema && (n.kind === 'Object' || n.kind === 'Implicit' || n.value === 'true') ? schema : undefined;
    } );

    /** A write of the form: see {@link formWriting}. */
    writeFormAsync( w: Parameters<EditorPage['writeKeyAsync']>[0] ): Promise<void> {
        return this.#runFormAsync( () => this.writeKeyAsync( w ) );
    }

    /** A reset of the form: see {@link formWriting}. */
    resetFormAsync( n: EditorNode ): Promise<void> {
        return this.#runFormAsync( () => this.resetKeyAsync( n ) );
    }

    async #runFormAsync( edit: () => Promise<void> ): Promise<void> {
        // An edit that waited for another one doesn't hide its error.
        const previous = this.modelForm()?.flushing ? this.error() : null;
        this.formWriting.set( true );
        try {
            await edit();
            if( previous ) this.error.update( e => e ? `${previous} ${e}` : previous );
        } finally {
            this.formWriting.set( false );
        }
    }

    /** A key written by the form of a model: its section and the missing objects of its path are created. */
    writeKeyAsync( w: { path: string, json: string, also?: ReadonlyArray<{ path: string, json: string }> } ): Promise<void> {
        // With the required secrets that its section lacks (R2): one edit, one undo step.
        if( w.also?.length ) return this.#applyAsync( [w, ...w.also] );
        const c = new SetValueCommand();
        c.path = w.path;
        c.json = w.json;
        c.createPath = true;
        return this.runAsync( c );
    }

    /** A key reset by the form of a model: removed (in a deployment: back to the inherited value). */
    resetKeyAsync( n: EditorNode ): Promise<void> {
        return this.isDeploymentView() ? this.revertAsync( n.path ) : this.removeAsync( n.path );
    }

    /** The "Declare" fix (R2): the required feature is declared (true) at the path of the fix, with the missing objects. */
    declareAsync( p: EditorProblem ): Promise<void> {
        return p.fixArgument ? this.writeKeyAsync( { path: p.fixArgument, json: 'true' } ) : Promise.resolve();
    }

    /** The "ConfigureSecret" fix (R2): the handle of a missing required secret, with the automatic name. */
    configureSecretAsync( p: EditorProblem ): Promise<void> {
        return p.fixArgument ? this.writeKeyAsync( { path: p.fixArgument, json: '{"$SECRET":"(auto)"}' } ) : Promise.resolve();
    }

    /** The name of the feature that the "Declare" fix declares: the last key of its path. */
    declaredName( p: EditorProblem ): string {
        const a = p.fixArgument ?? '';
        return a.substring( a.lastIndexOf( ':' ) + 1 );
    }

    /** Writes the inherited value of a property in the overlay of the deployment of the view (the "WriteHere" fix). */
    writeHereAsync( path: string ): Promise<void> {
        const n = this.state()?.nodes.find( x => x.path === path );
        if( !n?.value ) return Promise.resolve();
        return this.setValueAsync( path, n.value );
    }

    revertAsync( path: string ): Promise<void> {
        const c = new RevertPropertyCommand();
        c.path = path;
        return this.runAsync( c );
    }

    /** Opens the contextual menu of a row (a right click): the row is selected. */
    openMenu( event: MouseEvent, n: EditorNode, menu: NzDropdownMenuComponent ): void {
        event.preventDefault();
        this.select( n.path );
        this.menuNode.set( n );
        this.menuKeep.set( false );
        this.menuReset.set( this.#resetOf( n ) );
        this.#contextMenu.create( event, menu );
    }

    /** The keyboard of the tree: the menu key or Shift+F10 opens the contextual menu of the selected row. */
    onTreeKeydown( event: KeyboardEvent, menu: NzDropdownMenuComponent ): void {
        if( event.key !== 'ContextMenu' && !(event.shiftKey && event.key === 'F10') ) return;
        const n = this.selected();
        const row = (event.currentTarget as HTMLElement).querySelector( '.ck-editor-selected' );
        if( !n || !row ) return;
        event.preventDefault();
        const r = row.getBoundingClientRect();
        this.menuNode.set( n );
        this.menuKeep.set( false );
        this.menuReset.set( this.#resetOf( n ) );
        this.#contextMenu.create( { x: r.left + 24, y: r.bottom }, menu );
    }

    closeMenu(): void { this.#contextMenu.close(); }

    /**
     * Whether a property is in an App ("AppContexts:{b}:App", "AppContexts:{b}:Apps:{app}", "Defaults:App") or a configurable
     * real object: it can be locked.
     */
    canLock( n: EditorNode ): boolean {
        if( this.isDeploymentView() ) return false;
        const s = n.path.split( ':' );
        for( let i = s.length - 1; i > 0; --i ) {
            const p = s.slice( 0, i );
            const isApp = (p.length === 3 && p[0] === 'AppContexts' && p[2].toLowerCase() === 'app')
                          || (p.length === 4 && p[0] === 'AppContexts' && p[2].toLowerCase() === 'apps')
                          || (p.length === 2 && p[0].toLowerCase() === 'defaults' && p[1].toLowerCase() === 'app');
            // A configurable real object is a root key of its AppContext that is not structural.
            const isRealObject = p.length === 3 && p[0] === 'AppContexts' && !p[2].startsWith( '$' )
                                 && !['app', 'apps', 'rootpath'].includes( p[2].toLowerCase() );
            if( isApp || isRealObject ) return true;
        }
        return false;
    }

    /**
     * The levels at which a property can be locked (EditorAnnotations.LockLevels, L1, L2): a lock lowers the level of a
     * value, never raises it. The levels below its capability (a value is "Init" by default, a section may hold "Run"
     * values), so never "Run"; below the level of its lock when it can't change it, and not the level of its own entry.
     */
    lockLevels( n: EditorNode ): string[] {
        const isSection = (n.kind === 'Object' && !n.secretName && !n.secretIsAuto) || n.kind === 'Implicit';
        let top = levels.indexOf( n.maxLevel ?? (isSection ? 'Run' : 'Init') );
        const locked = n.lockLevel ? levels.indexOf( n.lockLevel ) : -1;
        if( locked >= 0 && !n.canUnlock && locked < top ) top = locked;
        return levels.slice( 0, top ).filter( l => l !== n.lockLevel );
    }

    /** The tooltip of the lock mark: its level, and what locks it. */
    lockTitle( n: EditorNode ): string {
        return `${n.lockLevel}: ${n.lockSource ?? ''}`;
    }

    lockAsync( path: string, level: string ): Promise<void> {
        const c = new LockPropertyCommand();
        c.path = path;
        c.level = level;
        return this.runAsync( c );
    }

    unlockAsync( path: string ): Promise<void> {
        const c = new UnlockPropertyCommand();
        c.path = path;
        return this.runAsync( c );
    }

    removeLockEntryAsync( objectPath: string, pattern: string ): Promise<void> {
        const c = new RemoveLockEntryCommand();
        c.objectPath = objectPath;
        c.pattern = pattern;
        return this.runAsync( c );
    }

    async copyPathAsync( path: string ): Promise<void> {
        try { await navigator.clipboard.writeText( path ); } catch { this.error.set( path ); }
    }

    /** Whether a property of a deployment view is written by its overlay (it can be reverted to the inherited one). */
    isWrittenHere( n: EditorNode ): boolean {
        return n.origin === 'Deployment' || n.origin === 'Removed';
    }

    /** Whether a property of a deployment view is inherited (from the central configuration or a base). */
    isInherited( n: EditorNode ): boolean {
        return !!n.origin && !this.isWrittenHere( n );
    }

    async openCatalogAsync( world: string, version: string ): Promise<void> {
        await this.source.openSourceAsync( world, version );
        // The document is typed and checked with it now.
        await this.runAsync( new GetEditorStateQCommand() );
    }

    /** Chooses the folder of a solution with the folder browser (the folders of a solution are marked), then opens it. */
    async pickFolderAsync(): Promise<void> {
        const folder = await pickFolderAsync( this.#modal, {
            title: this.#translate.instant( 'CK.Configurator.Editor.BrowseTitle' ),
            folder: this.folder().trim() || null,
            markerPatterns: solutionMarkers,
            allowCreate: true,
            dottedNamesAreHidden: true,
            ignoreHiddenFolders: true
        } );
        if( folder ) {
            this.folder.set( folder );
            await this.openAsync();
        }
    }

    /** Chooses (or creates) the folder of a new solution with the folder browser. */
    async pickNewSolutionFolderAsync(): Promise<void> {
        const folder = await pickFolderAsync( this.#modal, {
            title: this.#translate.instant( 'CK.Configurator.Editor.Structure.SolutionFolder' ),
            folder: this.newSolution()?.folder.trim() || null,
            markerPatterns: solutionMarkers,
            allowCreate: true,
            dottedNamesAreHidden: true,
            ignoreHiddenFolders: true
        } );
        if( folder ) this.updateNewSolution( { folder } );
    }

    async openAsync(): Promise<void> {
        const c = new OpenSolutionCommand();
        c.folder = this.folder().trim();
        this.view.set( null );
        this.newDeployment.set( null );
        this.selectedPath.set( undefined );
        this.collapsed.set( new Set() );
        await this.runAsync( c );
        if( this.isOpened() ) {
            try { localStorage.setItem( lastFolderKey, c.folder ); } catch { }
        }
    }

    /** Shows the home: no property is selected. */
    goHome(): void {
        this.selectedPath.set( undefined );
    }

    /** Closes the solution: at once without unsaved edits, otherwise a dialog asks whether to save them first. */
    async closeAsync(): Promise<void> {
        if( this.state()?.isDirty ) {
            this.closeConfirm.set( true );
            return;
        }
        await this.confirmCloseAsync( false );
    }

    /**
     * Closes the solution (confirmed): its edits are saved first when save is true (a failed save doesn't close it).
     * The selector of the folder of a solution reappears.
     */
    async confirmCloseAsync( save: boolean ): Promise<void> {
        if( save ) {
            await this.saveAsync( false );
            if( this.state()?.isDirty ) return;
        }
        this.closeConfirm.set( false );
        this.selectedPath.set( undefined );
        await this.runAsync( new CloseSolutionCommand() );
    }
    undoAsync(): Promise<void> { return this.runAsync( new UndoCommand() ); }
    redoAsync(): Promise<void> { return this.runAsync( new RedoCommand() ); }
    reloadAsync(): Promise<void> { return this.runAsync( new ReloadCommand() ); }

    saveAsync( overwrite: boolean ): Promise<void> {
        const c = new SaveCommand();
        c.overwrite = overwrite;
        return this.runAsync( c );
    }

    /**
     * Saves the unsaved edits before an operation that writes the projects at once (Add an AppContext or an App, Rename,
     * Destroy: the server refuses it with unsaved edits; its dialog says so and its button is "Save and ..."). False when
     * the save failed (a file changed on disk): the dialog stays open, with what was typed and the error of the save.
     */
    async #saveFirstAsync(): Promise<boolean> {
        if( !this.state()?.isDirty ) return true;
        await this.saveAsync( false );
        return !this.error() && !this.state()?.isDirty;
    }

    /**
     * Opens the "Change the profile of the solution" dialog: the opened catalog becomes the one of the solution, what it
     * changes in the projects is computed first. It is also "Use the profile {version}" on a solution that names none
     * (UP11): its "$configurator" is written and the packages of the profile move to its versions.
     */
    startChangeProfileAsync(): Promise<void> {
        const o = this.source.opened();
        if( !o ) return Promise.resolve();
        this.profileChoices.set( null );
        this.profileBranches.set( null );
        return this.#showProfileImpactAsync( o.world, o.version );
    }

    /**
     * U1: opens the "Upgrade the profile" dialog: the published profiles of the branch of the solution's profile (U3: the
     * regular ones, the CI ones on demand or when the solution uses one), on a version (the fix "ChangeProfile") or on
     * the latest regular one. B1: the branches of the World can be chosen (the branch of the solution's profile first).
     */
    async startUpgradeProfileAsync( version?: string ): Promise<void> {
        const s = this.state();
        if( !s?.catalogWorld || !s.catalogVersion ) return;
        let profiles: ProfileInfo[];
        let branches: BranchInfo[];
        try {
            const b = new GetBranchesQCommand();
            b.world = s.catalogWorld;
            [profiles, branches] = await Promise.all( [
                this.#cris.sendOrThrowAsync( new GetSolutionProfilesQCommand() ) as Promise<ProfileInfo[]>,
                // Without the branches (offline), the branch of the solution is the only one.
                (this.#cris.sendOrThrowAsync( b ) as Promise<BranchInfo[]>).catch( () => [] as BranchInfo[] )
            ] );
        } catch( e ) {
            this.error.set( String( e ) );
            return;
        }
        const current = profiles.find( p => p.version === s.catalogVersion );
        const branch = current?.branch ?? profiles[0]?.branch ?? null;
        this.solutionBranch.set( branch );
        this.profileBranch.set( branch );
        this.profileBranches.set( branches.filter( x => x.latest.hasFeeds || x.name === branch ) );
        const ci = !!current?.isCI || !!profiles.find( p => p.version === version )?.isCI;
        this.showCIProfiles.set( ci );
        this.profileChoices.set( profiles );
        const target = version ?? profiles.find( p => ci || !p.isCI )?.version ?? s.catalogVersion;
        await this.#showProfileImpactAsync( s.catalogWorld, target );
    }

    /**
     * B1: lists the profiles of another branch of the World in the "Upgrade the profile" dialog and chooses its latest
     * regular one (its latest CI one when it has no regular one or when the CI profiles are shown).
     */
    async chooseProfileBranchAsync( branch: string ): Promise<void> {
        const s = this.state();
        if( !s?.catalogWorld || branch === this.profileBranch() ) return;
        const c = new GetSolutionProfilesQCommand();
        c.branch = branch;
        let profiles: ProfileInfo[];
        try {
            profiles = await this.#cris.sendOrThrowAsync( c ) as ProfileInfo[];
        } catch( e ) {
            this.error.set( String( e ) );
            return;
        }
        this.profileBranch.set( branch );
        this.profileChoices.set( profiles );
        const target = profiles.find( p => this.showCIProfiles() || !p.isCI ) ?? profiles[0];
        if( target && !this.showCIProfiles() && target.isCI ) this.showCIProfiles.set( true );
        await this.#showProfileImpactAsync( s.catalogWorld, target?.version ?? s.catalogVersion! );
    }

    /** Whether a profile of the choices is a CI one (its packages come from the CI feed: the nuget.config must list it). */
    isCIProfile( version: string | undefined ): boolean {
        return !!version && !!this.profileChoices()?.find( p => p.version === version )?.isCI;
    }

    /** Whether a retired reference of the impact has the description of its tombstone. */
    readonly hasRetiredReason = computed( () => !!this.profileImpact()?.changes.some( c => !!c.retiredReason ) );

    /** Chooses another profile in the "Upgrade the profile" dialog: its impact is computed. */
    chooseProfileAsync( version: string ): Promise<void> {
        const d = this.profileDialog();
        return d && d.version !== version ? this.#showProfileImpactAsync( d.world, version ) : Promise.resolve();
    }

    async #showProfileImpactAsync( world: string, version: string ): Promise<void> {
        const d = { world, version };
        this.profileImpact.set( null );
        this.profileDialog.set( d );
        const c = new GetProfileChangeImpactQCommand();
        c.world = d.world;
        c.version = d.version;
        try {
            const i = await this.#cris.sendOrThrowAsync( c ) as ProfileImpact;
            if( this.profileDialog() === d ) this.profileImpact.set( i );
        } catch( e ) {
            this.error.set( String( e ) );
        }
    }

    /** Changes the profile of the solution to the one of the dialog: its "$configurator" and its projects, one edit. */
    async changeProfileAsync(): Promise<void> {
        const d = this.profileDialog();
        if( !d ) return;
        const c = new ChangeProfileCommand();
        c.world = d.world;
        c.version = d.version;
        await this.runAsync( c );
        if( !this.error() ) this.profileDialog.set( null );
    }

    /** Aligns the versions of a project on the profile of the solution (the fix "AlignVersions"). */
    alignVersionsAsync( project: string ): Promise<void> {
        const c = new AlignPackageVersionsCommand();
        c.project = project;
        return this.runAsync( c );
    }

    /**
     * Names the profile whose versions the projects reference in the "$configurator" of the solution (the fix
     * "UseProfile": the catalog is already opened on it).
     */
    useProfileAsync( version: string ): Promise<void> {
        const world = this.state()?.catalogWorld;
        if( !world ) return Promise.resolve();
        const c = new SetCatalogSourceCommand();
        c.world = world;
        c.version = version;
        return this.runAsync( c );
    }

    #byProject( changes: ReadonlyArray<ProfileChange> | undefined ): ReadonlyArray<{ project: string, changes: ReadonlyArray<ProfileChange> }> {
        const groups = new Map<string, ProfileChange[]>();
        for( const c of changes ?? [] ) {
            const g = groups.get( c.project );
            if( g ) g.push( c ); else groups.set( c.project, [c] );
        }
        return [...groups].map( ( [project, changes] ) => ( { project, changes } ) );
    }

    /**
     * Sets the value of a property. With its leading comments (the text of "Edit as JSON"), the comments that start
     * the json replace the ones above the property.
     */
    setValueAsync( path: string, json: string, withLeadingComments = false ): Promise<void> {
        const c = new SetValueCommand();
        c.path = path;
        c.json = json;
        c.withLeadingComments = withLeadingComments;
        return this.runAsync( c );
    }

    /** A string input: its JSON text is a JSON string. */
    setStringAsync( path: string, text: string ): Promise<void> {
        return this.setValueAsync( path, JSON.stringify( text ) );
    }

    /** The paragraphs of a comment (see {@link commentParagraphs}). */
    commentParagraphs( comment: string ): string[] {
        return commentParagraphs( comment );
    }

    /** The text of a JSON string value, without its quotes. */
    stringValue( n: EditorNode ): string {
        try { return JSON.parse( n.value ?? '""' ); } catch { return n.value ?? ''; }
    }

    async addAsync( objectPath: string, name: string, json: string ): Promise<void> {
        const c = new AddPropertyCommand();
        c.objectPath = objectPath;
        c.name = name;
        c.json = json;
        await this.runAsync( c );
        if( !this.error() ) {
            this.collapsed.update( s => { const c = new Set( s ); c.delete( objectPath ); return c; } );
        }
    }

    removeAsync( path: string ): Promise<void> {
        const c = new RemovePropertyCommand();
        c.path = path;
        return this.runAsync( c );
    }

    /**
     * The fix "AddEntry" (a CKonf plugin): adds an entry to the list of type names at a path (a string is one entry, the
     * list is written when it is not there).
     */
    addEntryAsync( path: string, entry: string ): Promise<void> {
        return this.writeKeyAsync( { path, json: JSON.stringify( [...EditorPage.entriesOf( this.nodeAt( path )?.value ), entry] ) } );
    }

    /** The entries of a list of type names (its JSON text): a string is one entry. */
    static entriesOf( json: string | undefined | null ): ReadonlyArray<string> {
        if( !json ) return [];
        try {
            const v: unknown = JSON.parse( json );
            if( typeof v === 'string' ) return [v];
            return Array.isArray( v ) ? v.filter( ( e ): e is string => typeof e === 'string' ) : [];
        } catch {
            return [];
        }
    }

    /** What the CKonf plugins report on a section (its entries and previews), by its path. */
    readonly sectionReport = ( path: string ): EditorSectionReport | undefined => {
        const p = path.toLowerCase();
        return this.state()?.sectionReports.find( r => r.path.toLowerCase() === p );
    };

    /** Reads all the Poco types of a frontier. Not busy: the form stays usable while they load. */
    readonly loadFrontierTypes = async ( path: string ): Promise<ReadonlyArray<EditorReportPreview>> => {
        const c = new GetFrontierTypesQCommand();
        c.path = path;
        return await this.#cris.sendOrThrowAsync( c ) as EditorReportPreview[];
    };

    /** The problems of the CKonf plugins on a section and on its properties, by the path of the section. */
    readonly sectionProblems = ( path: string ): ReadonlyArray<EditorProblem> => {
        const p = path.toLowerCase();
        return this.problems().filter( x => x.layer === 'Plugin' && (x.path.toLowerCase() === p || x.path.toLowerCase().startsWith( p + ':' )) );
    };

    /** The fix "RemoveEntry": removes an entry (a type name or "*, Assembly") of the list of type names at a path. */
    removeEntryAsync( path: string, entry: string ): Promise<void> {
        const c = new RemoveEntryCommand();
        c.path = path;
        c.entry = entry;
        return this.runAsync( c );
    }

    async #readJsonSourceAsync( n: EditorNode ): Promise<void> {
        const request = ++this.#jsonSourceRequest;
        const c = new GetValueTextQCommand();
        c.path = n.path;
        c.deployment = this.view() ?? undefined;
        try {
            const text = await this.#cris.sendOrThrowAsync( c ) as string | undefined;
            if( request !== this.#jsonSourceRequest ) return;
            // In a deployment that doesn't write the property yet, its overlay starts with an empty object or the
            // inherited value.
            const t = text ?? (n.kind === 'Object' ? '{}' : n.value ?? '');
            this.jsonSource.set( t );
            this.jsonText.set( t );
        } catch( e ) {
            if( request === this.#jsonSourceRequest ) this.error.set( String( e ) );
        }
    }

    /** "Edit as JSON" from the contextual menu: selects the property and opens the section. */
    editAsJson( path: string ): void {
        this.partytectureMaximized.set( false );
        // A folded key (D3) is opened itself: its JSON, not the one of its owner.
        this.selectedPath.set( path );
        this.jsonOpen.set( true );
    }

    /**
     * The label of the removal of a property: "Destroy this AppContext...", "Destroy this option...", or "Remove here..." in
     * a deployment.
     */
    destroyKey( n: EditorNode ): string {
        if( this.isDeploymentView() ) return 'CK.Configurator.Editor.RemoveHere';
        if( this.isStructure( n ) ) return 'CK.Configurator.Editor.Destroy.' + n.role;
        // A remote that is an App is removed with its other side.
        if( n.role === 'Remote' && this.connection( n.path ) ) return 'CK.Configurator.Editor.RemoveThis.Connection';
        return 'CK.Configurator.Editor.RemoveThis.' + (n.role && removeRoles.has( n.role ) ? n.role : this.isDictionaryEntry( n ) ? 'Entry' : 'Property');
    }

    /**
     * Whether a property is a thing (U1-U3): an object, an entry of a dictionary, a party, a feature, an option... It is
     * removed once confirmed (from the bottom of its page and the "..." menus); any other property is a value: it is reset
     * (no confirmation, from the "..." menus).
     */
    isThing( n: EditorNode ): boolean {
        return n.kind === 'Object' || n.kind === 'Implicit' || (!!n.role && removeRoles.has( n.role )) || this.isDictionaryEntry( n );
    }

    // The removal of a property of the tree or of a page when it is a value (see menuReset): a secret has no default.
    #resetOf( n: EditorNode ): 'Reset' | 'Remove' | null {
        return this.isThing( n ) ? null : n.secretName || n.secretIsAuto ? 'Remove' : 'Reset';
    }

    /**
     * The level of a feature or an option (U4): the party, the remote, the "Defaults" or the client of a feature, the
     * feature of an option (written or implicit). Undefined for any other property.
     */
    levelNodeOf( n: EditorNode ): EditorNode | undefined {
        if( !n.role || !itemRoles.has( n.role ) || n.kind === 'Absent' ) return undefined;
        const p = n.path.substring( 0, n.path.lastIndexOf( ':' ) ).toLowerCase();
        const level = this.state()?.nodes.find( x => x.path.toLowerCase() === p && x.origin !== 'Removed' && x.kind !== 'Absent' );
        return level && this.levelKind( level ) ? level : undefined;
    }

    /**
     * What the "..." menu of a feature or an option offers (U4): "Plug" when it is written off, "Unplug..." otherwise;
     * nothing in a "Defaults" (its page declares it or not) or for any other property.
     */
    menuPlug( n: EditorNode ): 'Plug' | 'Unplug' | undefined {
        const level = this.levelNodeOf( n );
        if( !level || this.isDefaultsLevel( level ) ) return undefined;
        // A client feature that another one requires is not unplugged: it leaves with the one that requires it.
        if( n.kind === 'Implicit' && n.role === 'ClientFeature' ) return undefined;
        return n.kind === 'Boolean' && n.value === 'false' ? 'Plug' : 'Unplug';
    }

    /** Plugs or unplugs a feature or an option from its "..." menu: its item is read in its level (the impact follows). */
    async plugNodeAsync( n: EditorNode, plug: boolean ): Promise<void> {
        const level = this.levelNodeOf( n );
        const d = level ? this.#levelOf( level ) : undefined;
        if( !level || !d ) return;
        const items = await this.#queryLevelItemsAsync( d, () => true );
        if( !items ) return;
        const item = items.find( i => `${level.path}:${i.type.name}`.toLowerCase() === n.path.toLowerCase() );
        // An item that its level doesn't have (an unknown name) is removed.
        if( !item ) this.startDestroy( n );
        else await (plug ? this.plugAsync( level, item ) : this.unplugAsync( level, item ));
    }

    /**
     * What ends the selected thing at the bottom of its page (U2, U4): a feature or an option is its item in its level (its
     * state, its cause; plugged or unplugged, in a "Defaults" declared or not); any other thing is removed ("Remove"); a
     * value has none (it is reset from its menu).
     */
    readonly selectedEnd = computed<{ readonly level: EditorNode, readonly item: LevelItem } | 'Remove' | undefined>( () => {
        const n = this.selected();
        if( !n ) return undefined;
        if( !this.levelNodeOf( n ) ) return this.isThing( n ) ? 'Remove' : undefined;
        // While its item is read, nothing; an item that its level doesn't have (an unknown name) is removed.
        const si = this.#selectedItem();
        if( !si || si.path !== n.path ) return undefined;
        return si.item ? { level: si.level, item: si.item } : 'Remove';
    } );
    readonly #selectedItem = signal<{ readonly path: string, readonly level: EditorNode, readonly item: LevelItem | null } | undefined>( undefined );
    #selectedItemRequest = 0;

    async #loadSelectedItemAsync( n: EditorNode | undefined ): Promise<void> {
        const request = ++this.#selectedItemRequest;
        const level = n ? this.levelNodeOf( n ) : undefined;
        const d = level ? this.#levelOf( level ) : undefined;
        if( !n || !level || !d ) {
            this.#selectedItem.set( undefined );
            return;
        }
        const items = await this.#queryLevelItemsAsync( d, () => request === this.#selectedItemRequest );
        if( request !== this.#selectedItemRequest ) return;
        if( !items ) {
            this.#selectedItem.set( undefined );
            return;
        }
        const item = items.find( i => `${level.path}:${i.type.name}`.toLowerCase() === n.path.toLowerCase() );
        this.#selectedItem.set( { path: n.path, level, item: item ?? null } );
    }

    /** Whether an entry of a "$LOCK" is a pattern (a '*' or '[*]' segment): it names no property, it is removed from the list. */
    isLockPattern( pattern: string ): boolean {
        return pattern.split( ':' ).some( s => s === '*' || s === '[*]' );
    }

    /**
     * Whether a property is an AppContext or an App of the central view: its removal destroys its projects (git is the
     * undo). It is the only removal with a visible button on its page; it keeps the word "Destroy".
     */
    isStructure( n: EditorNode ): boolean {
        return !this.isDeploymentView() && (n.role === 'AppContext' || !!this.appNodeApp( n ));
    }

    /**
     * Whether a property can be removed: a written one, but "AppContexts" (an AppContext is destroyed on its own) and a
     * configurable real object or singleton of the central view (in a deployment, its overlay can be removed).
     */
    canDestroy( n: EditorNode ): boolean {
        return n.path !== 'AppContexts' && n.origin !== 'Removed' && n.kind !== 'Absent' && n.kind !== 'Implicit'
               && (this.isDeploymentView() || !isConfigurableObject( n ));
    }

    /**
     * "Destroy this...": the confirmation of the removal. An AppContext or an App of the central configuration is removed
     * with its projects (the structure confirmation); any other property is removed from the document (Undo restores it).
     */
    startDestroy( n: EditorNode ): void {
        if( !this.isDeploymentView() ) {
            if( n.role === 'AppContext' ) {
                this.removeStructure.set( { kind: 'AppContext', name: n.name } );
                return;
            }
            const a = this.appNodeApp( n );
            if( a ) {
                this.removeStructure.set( { kind: 'App', name: a.appName } );
                return;
            }
        }
        this.destroyConfirm.set( { path: n.path } );
    }

    async confirmDestroyAsync(): Promise<void> {
        const d = this.destroyConfirm();
        if( !d ) return;
        await this.removeAsync( d.path );
        if( !this.error() ) this.destroyConfirm.set( null );
    }

    /** Opens the "Add a package" panel of an App (inline in its page): its candidates, nothing selected. */
    async startAddPackageAsync( a: EditorApp ): Promise<void> {
        const c = new GetAppPackageCandidatesQCommand();
        c.appPath = a.appPath;
        const candidates = await this.#sendAsync<AppPackageCandidate[]>( c );
        if( !candidates ) return;
        this.candidates.set( candidates );
        this.candidateFilter.set( '' );
        this.#addQuery++;
        this.impact.set( null );
        this.impactLoading.set( false );
        this.addDialog.set( { appPath: a.appPath, appName: a.appName, selected: [] } );
    }

    /** A click on a package of the "Add a package" panel: a free one is selected, a selected one is not anymore. */
    toggleAddSelection( r: AddPackageRow ): void {
        const d = this.addDialog();
        if( !d || ( r.state !== 'free' && r.state !== 'selected' ) ) return;
        const id = r.packageId.toLowerCase();
        const selected = r.state === 'selected' ? d.selected.filter( s => s.toLowerCase() !== id ) : [...d.selected, r.packageId];
        this.addDialog.set( { ...d, selected } );
        void this.#loadAddImpactAsync( d.appPath, selected );
    }

    /** Computes the impact of the selection of the "Add a package" panel: the previous one stays until it is known. */
    async #loadAddImpactAsync( appPath: string, ids: ReadonlyArray<string> ): Promise<void> {
        const query = ++this.#addQuery;
        if( ids.length === 0 ) {
            this.impact.set( null );
            this.impactLoading.set( false );
            return;
        }
        this.impactLoading.set( true );
        const c = new GetAppPackagesImpactQCommand();
        c.appPath = appPath;
        c.packageIds.push( ...ids );
        try {
            const impact = await this.#cris.sendOrThrowAsync( c ) as AppPackageImpact;
            if( query === this.#addQuery ) this.impact.set( impact );
        } catch( e ) {
            if( query === this.#addQuery ) this.error.set( String( e ) );
        } finally {
            if( query === this.#addQuery ) this.impactLoading.set( false );
        }
    }

    /** Adds the selection of the "Add a package" panel in one edit (J5): the ones that no other brings become heads. */
    async addSelectedPackagesAsync(): Promise<void> {
        const d = this.addDialog();
        if( !d || d.selected.length === 0 ) return;
        const c = new AddAppPackagesCommand();
        c.appPath = d.appPath;
        c.packageIds.push( ...d.selected );
        await this.runAsync( c );
        if( !this.error() ) this.closeAddPanel();
    }

    /**
     * A click outside the "Add a package" panel closes it (Cancel). An overlay (a tooltip, a modal) is outside the panel
     * in the document but not a click outside it.
     */
    @HostListener( 'document:mousedown', ['$event'] )
    onDocumentMouseDown( e: MouseEvent ): void {
        const panel = this.addPanel()?.nativeElement;
        const target = e.target;
        if( !this.addDialog() || !panel || !( target instanceof Element ) ) return;
        if( panel.contains( target ) || target.closest( '.cdk-overlay-container' ) ) return;
        this.closeAddPanel();
    }

    /** Closes the "Add a package" panel. */
    closeAddPanel(): void {
        this.#addQuery++;
        this.addDialog.set( null );
        this.impact.set( null );
        this.impactLoading.set( false );
    }

    /**
     * Adds a package (or the package of a Model assembly) to an App: its PackageReference, unless the App references it
     * already; the heads that it brings are optimized out.
     */
    addPackageAsync( appPath: string, packageId: string ): Promise<void> {
        const c = new AddAppPackageCommand();
        c.appPath = appPath;
        c.packageId = packageId;
        return this.runAsync( c );
    }

    /** Opens the "Remove a head" dialog of an App: what leaves its set is computed. */
    async startRemovePackageAsync( a: EditorApp, packageId: string ): Promise<void> {
        const d = { appPath: a.appPath, appName: a.appName, packageId, headCount: a.heads.length };
        this.removeImpact.set( null );
        this.removeDialog.set( d );
        const c = new GetAppPackageImpactQCommand();
        c.appPath = a.appPath;
        c.packageId = packageId;
        c.removal = true;
        try {
            const impact = await this.#cris.sendOrThrowAsync( c ) as AppPackageImpact;
            if( this.removeDialog() === d ) this.removeImpact.set( impact );
        } catch( e ) {
            this.error.set( String( e ) );
        }
    }

    /** Removes the head of the "Remove a head" dialog. */
    async removeSelectedPackageAsync(): Promise<void> {
        const d = this.removeDialog();
        if( !d ) return;
        await this.removePackageAsync( d.appPath, d.packageId );
        if( !this.error() ) this.removeDialog.set( null );
    }

    /** Removes a head of an App: the PackageReference of its App project. */
    removePackageAsync( appPath: string, packageId: string ): Promise<void> {
        const c = new RemoveAppPackageCommand();
        c.appPath = appPath;
        c.packageId = packageId;
        return this.runAsync( c );
    }

    /** Synchronizes the engines of the Builder of an AppContext with the packages of its Apps (the fix "SyncEngines"). */
    syncEnginesAsync( appContext: string ): Promise<void> {
        const c = new SyncBuilderEnginesCommand();
        c.appContext = appContext;
        return this.runAsync( c );
    }

    /** Removes an entry of the "Types" of an App. */
    removeTypeAsync( appPath: string, entry: string ): Promise<void> {
        const c = new RemoveAppTypeCommand();
        c.appPath = appPath;
        c.entry = entry;
        return this.runAsync( c );
    }

    /**
     * Opens the "New solution" dialog: in a CKli stack when CKli is available (the stack of the folder input, otherwise the
     * first one), otherwise in an independent folder (the folder input).
     */
    async startNewSolution(): Promise<void> {
        const folder = this.folder().trim();
        this.newSolution.set( { mode: 'folder', folder, domain: '', globalDomainPrefix: '', stackPath: null, worldFolder: '', repositoryUrl: '', confirmed: false } );
        this.ckliStacks.set( null );
        this.ckliWorld.set( null );
        this.ckliLoading.set( true );
        try {
            const stacks = await this.#cris.sendOrThrowAsync( new GetCKliStacksQCommand() ) as CKliStacks;
            this.ckliStacks.set( stacks );
            if( stacks.problem || stacks.stacks.length === 0 ) return;
            const f = folder.replace( /\\/g, '/' ).toLowerCase();
            const stack = stacks.stacks.find( s => f.startsWith( s.path.replace( /\\/g, '/' ).toLowerCase() + '/' ) ) ?? stacks.stacks[0];
            this.updateNewSolution( { mode: 'ckli' } );
            await this.selectStackAsync( stack.path );
        } catch( e ) {
            this.ckliStacks.set( null );
        } finally {
            this.ckliLoading.set( false );
        }
    }

    /** Updates the "New solution" dialog. */
    updateNewSolution( patch: Partial<NewSolutionDialog> ): void {
        const d = this.newSolution();
        if( d ) this.newSolution.set( { ...d, ...patch } );
    }

    /** Selects the stack of the "New solution" dialog: its World is read (its folders, the names of its repositories). */
    async selectStackAsync( stackPath: string ): Promise<void> {
        this.updateNewSolution( { stackPath, confirmed: false } );
        this.ckliWorld.set( null );
        this.ckliLoading.set( true );
        try {
            const c = new GetCKliWorldQCommand();
            c.stackPath = stackPath;
            const w = await this.#cris.sendOrThrowAsync( c ) as CKliWorld;
            if( this.newSolution()?.stackPath !== stackPath ) return;
            this.ckliWorld.set( w );
            const d = this.newSolution();
            // The URL starts with the owner of the Stack repository: the name follows.
            if( d && w.repositoryUrlPrefix && !repositoryName( d.repositoryUrl ) ) this.updateNewSolution( { repositoryUrl: w.repositoryUrlPrefix } );
        } finally {
            this.ckliLoading.set( false );
        }
    }

    /** Creates the solution of the dialog with the opened catalog, and opens it. */
    async createSolutionAsync(): Promise<void> {
        const d = this.newSolution();
        const o = this.source.opened();
        if( !d || !o || !this.canCreateSolution() ) return;
        let c: CreateSolutionCommand | CreateCKliSolutionCommand;
        if( d.mode === 'ckli' ) {
            const k = new CreateCKliSolutionCommand();
            k.stackPath = d.stackPath!;
            k.worldFolder = d.worldFolder.trim();
            k.repositoryUrl = d.repositoryUrl.trim();
            c = k;
        } else {
            const f = new CreateSolutionCommand();
            f.folder = d.folder.trim();
            c = f;
        }
        c.domain = d.domain.trim();
        c.globalDomainPrefix = d.globalDomainPrefix.trim() || undefined;
        c.world = o.world;
        c.version = o.version;
        this.view.set( null );
        this.selectedPath.set( undefined );
        this.collapsed.set( new Set() );
        await this.runAsync( c );
        const folder = this.state()?.folder;
        if( !this.error() && folder ) {
            this.newSolution.set( null );
            this.folder.set( folder );
            try { localStorage.setItem( lastFolderKey, folder ); } catch { }
        }
    }

    /** Opens the "Add an AppContext" dialog (its first App is "$Name"). */
    startAddAppContext(): void {
        this.#startAddStructure( 'AppContext' );
    }

    /** Opens the "Add a party" dialog of the "Partytecture": in a new AppContext, or in the one whose (+) is clicked. */
    startAddParty( appContext?: string ): void {
        this.#startAddStructure( 'Party', appContext );
    }

    #startAddStructure( kind: StructureDialog['kind'], appContext?: string ): void {
        this.structureDialog.set( { kind, appContext, name: '', hasCrisChannel: this.canHaveCrisChannel(), acceptAll: false } );
    }

    /** Whether the catalog has the package of the "CrisChannel". */
    readonly canHaveCrisChannel = computed( () => this.#packagesById().has( crisChannelPackage.toLowerCase() ) );

    /** Whether the Apps have a default frontier for their remotes. */
    readonly hasDefaultFrontier = computed( () => this.hasProperty( defaultFrontierPath ) );

    /** The names of the AppContexts. */
    readonly appContextNames = computed( () => ( this.state()?.appContexts ?? [] ).map( c => c.path.substring( c.path.indexOf( ':' ) + 1 ) ) );

    /** Opens the "Add an App" dialog of an AppContext: its other packages are added once it exists. */
    startAddApp( appContext: string ): void {
        this.#startAddStructure( 'App', appContext );
    }

    /** Updates the dialog of an AppContext or of an App. */
    updateStructure( change: Partial<StructureDialog> ): void {
        const d = this.structureDialog();
        if( d ) this.structureDialog.set( { ...d, ...change } );
    }

    /** Adds the AppContext or the App of the dialog: its projects are written at once, then its Builder checks the configuration. */
    async addStructureAsync(): Promise<void> {
        const d = this.structureDialog();
        if( !d || !await this.#saveFirstAsync() ) return;
        const name = d.name.trim().replace( /^\$/, '' );
        const c = d.appContext ? new AddAppCommand() : new AddAppContextCommand();
        if( c instanceof AddAppCommand ) {
            c.appContext = d.appContext!;
            c.party = name;
        } else {
            c.name = name;
        }
        c.packages.push( d.hasCrisChannel ? crisChannelPackage : defaultAppPackage );
        c.acceptAllExchangeable = d.hasCrisChannel && d.acceptAll;
        await this.runAsync( c );
        if( this.error() ) return;
        this.structureDialog.set( null );
        // AP3: the new party is selected (the "Partytecture" scrolls to it).
        const party = this.state()?.parties.find( p => p.appPath.toLowerCase() === `appcontexts:${d.appContext ?? name}:apps:$${name}`.toLowerCase()
                                                       || ( !d.appContext && p.appPath.toLowerCase() === `appcontexts:${name}:app`.toLowerCase() ) );
        if( party ) this.select( party.appPath + ':AppIdentity:Local' );
    }

    /**
     * The page of the selected "AppIdentity" of an App or of a part of its structure (written or implicit: the structure
     * is always there).
     */
    readonly identityPage = computed<IdentityPage | undefined>( () => {
        const n = this.selected();
        const s = this.state();
        if( !n || !s || n.origin === 'Removed' ) return undefined;
        const lower = n.path.toLowerCase();
        const party = s.parties.find( p => {
            const id = (p.appPath + ':AppIdentity').toLowerCase();
            return lower === id || lower.startsWith( id + ':' );
        } );
        if( !party ) return undefined;
        const identityPath = n.path.substring( 0, party.appPath.length + ':AppIdentity'.length );
        const identity = { path: identityPath, party };
        const rest = n.path.substring( identityPath.length );
        const page = ( kind: IdentityPage['kind'], inTenant: boolean, submodel?: ReadonlyArray<string>, hidden: ReadonlyArray<string> = [] ): IdentityPage =>
            ( { kind, identity, inTenant, submodel, hidden: hidden.map( k => n.path + ':' + k ) } );
        const isEntry = ( name: string ) => name.toLowerCase() !== 'defaults';
        let m: RegExpExecArray | null;
        if( rest === '' ) return page( 'Identity', false, [], identityHiddenKeys );
        if( /^:Local$/i.test( rest ) ) return page( 'Local', false, ['Local'] );
        if( /^:Remotes$/i.test( rest ) ) return page( 'Remotes', false );
        if( /^:Tenants$/i.test( rest ) ) return page( 'Tenants', false );
        if( (m = /^:Remotes:([^:]+)$/i.exec( rest )) && isEntry( m[1] ) ) return page( 'Remote', false, ['Remotes'] );
        if( (m = /^:Tenants:([^:]+)$/i.exec( rest )) && isEntry( m[1] ) ) return page( 'Tenant', false, ['Tenants'], ['Local', 'Remotes'] );
        if( /^:Tenants:[^:]+:Local$/i.test( rest ) ) return page( 'Local', true, ['Tenants', 'Local'] );
        if( /^:Tenants:[^:]+:Remotes$/i.test( rest ) ) return page( 'Remotes', true );
        if( (m = /^:Tenants:[^:]+:Remotes:([^:]+)$/i.exec( rest )) && isEntry( m[1] ) ) return page( 'Remote', true, ['Tenants', 'Remotes'] );
        return undefined;
    } );

    /**
     * The entries of the selected list: the clients of a "PartyClient" feature, the remotes (a remote that is an App of
     * the solution is tagged), the tenants. Undefined when the selected property is not a list.
     */
    readonly selectedEntries = computed( () => {
        const n = this.selected();
        const s = this.state();
        if( !n || !s ) return undefined;
        const page = this.identityPage();
        if( page?.kind === 'Remotes' ) {
            return {
                kind: 'Remote' as const,
                entries: this.#identityEntries( n.path ).map( e => {
                    const lower = e.path.toLowerCase();
                    return { ...e, app: s.parties.find( p => p.remotePaths.some( r => r.toLowerCase() === lower ) ) };
                } )
            };
        }
        if( page?.kind === 'Tenants' ) return { kind: 'Tenant' as const, entries: this.#identityEntries( n.path ) };
        // The "PartyClient" feature of a local party, written or implicit (an opt-out feature has its page before
        // anything is written), when it is not turned off.
        if( this.#isClientList( n ) ) {
            return { kind: 'Client' as const, entries: this.#identityEntries( n.path ) };
        }
        // A dictionary that is a page (D5): its entries, its "Defaults".
        const shape = this.shapes().get( n.path.toLowerCase() );
        if( shape?.dictionary && !shape.folded ) {
            return { kind: 'Entry' as const, label: shape.dictionary.name, entries: this.#identityEntries( n.path ) };
        }
        return undefined;
    } );

    #isClientList( n: EditorNode ): boolean {
        return n.role === 'PartyFeature' && n.typeName === 'PartyClient' && /:AppIdentity(:Tenants:[^:]+)?:Local:PartyClient$/i.test( n.path )
               && n.kind !== 'Null' && n.kind !== 'Absent' && !(n.kind === 'Boolean' && n.value === 'false');
    }

    /** Opens the "Add a client" dialog of an App (AP10): its first client is "App". */
    startAddClient( appPath: string ): void {
        this.newClientDialog.set( { appPath, name: this.hasProperty( appPath + ':AppIdentity:Local:PartyClient:App' ) ? '' : 'App', kind: 'Angular', isHosted: false } );
    }

    /** Updates the "Add a client" dialog. */
    updateNewClient( change: Partial<NewClientDialog> ): void {
        const d = this.newClientDialog();
        if( d ) this.newClientDialog.set( { ...d, ...change } );
    }

    /** What the client of the dialog needs. */
    readonly newClient = computed( () => {
        const d = this.newClientDialog();
        return d ? newClient( d.kind, d.isHosted, this.state()?.nodes ?? [] ) : undefined;
    } );

    /** The packages of the client of the dialog that its App lacks. */
    readonly newClientPackages = computed( () => {
        const app = this.state()?.apps.find( a => a.appPath === this.newClientDialog()?.appPath );
        const has = new Set( app?.references.map( p => p.toLowerCase() ) );
        return ( this.newClient()?.packageIds ?? [] ).filter( p => !has.has( p.toLowerCase() ) );
    } );

    /** The packages of the client of the dialog that the catalog lacks: it can't be added. */
    readonly newClientUnknownPackages = computed( () => this.newClientPackages().filter( p => !this.#packagesById().has( p.toLowerCase() ) ) );

    /** The name of the client of the dialog is free and valid, and the catalog has its packages. */
    readonly newClientValid = computed( () => {
        const d = this.newClientDialog();
        const name = d?.name.trim();
        return !!name && !name.includes( ':' ) && !name.startsWith( '$' ) && name.toLowerCase() !== 'defaults'
               && this.newClientUnknownPackages().length === 0
               && !this.hasProperty( `${d!.appPath}:AppIdentity:Local:PartyClient:${name}` );
    } );

    /** Adds the client of the dialog with its packages (one undo) and selects it. */
    async addClientAsync(): Promise<void> {
        const d = this.newClientDialog();
        const needs = this.newClient();
        if( !d || !needs || !this.newClientValid() ) return;
        const c = new AddClientCommand();
        c.appPath = d.appPath;
        c.name = d.name.trim();
        c.packageIds.push( ...this.newClientPackages() );
        c.json = needs.json;
        // An inherited "HttpEndpoint" is one too.
        if( !this.hasProperty( d.appPath + ':AppIdentity:Local:HttpEndpoint' ) ) c.httpEndpointJson = needs.httpEndpointJson;
        await this.runAsync( c );
        if( this.error() ) return;
        this.newClientDialog.set( null );
        this.select( `${d.appPath}:AppIdentity:Local:PartyClient:${c.name}` );
    }

    /** The "AppIdentity" of an App. */
    identityOf( appPath: string ): SelectedIdentity | undefined {
        const party = this.state()?.parties.find( p => p.appPath === appPath );
        return party && { path: appPath + ':AppIdentity', party };
    }

    /** The "Defaults" of the selected dictionary (D5): its path, and whether it is written. */
    readonly selectedDictionaryDefaults = computed( () => {
        const n = this.selected();
        if( !n || !this.selectedEntries() ) return undefined;
        const path = n.path + ':Defaults';
        return { path, exists: this.#allNodesByPath().has( path.toLowerCase() ) };
    } );

    /** Writes the "Defaults" of the selected dictionary (an empty section) and selects it. */
    async addDictionaryDefaultsAsync( path: string ): Promise<void> {
        await this.writeKeyAsync( { path, json: '{}' } );
        if( !this.error() ) this.select( path );
    }

    /** The keys of an entry that are pages (its typed properties, its non-flat ones): the list links them. */
    pageKeys( keys: ReadonlyArray<{ name: string, path: string }> ): ReadonlyArray<{ name: string, path: string }> {
        const pages = this.pagePaths();
        return keys.filter( k => pages.has( k.path.toLowerCase() ) );
    }

    /** Whether an entry of a dictionary can be renamed: written, in a deployment only by its overlay. */
    canRenameEntry( path: string ): boolean {
        const n = this.#nodesByPath().get( path.toLowerCase() );
        return !!n && (!this.isDeploymentView() || n.origin === 'Deployment');
    }

    /**
     * Opens the "Add..." dialog of the selected list: the remotes of an App have their own dialog (a remote that is an
     * App of the solution can get its reverse).
     */
    startAddEntry( kind: AddEntryDialog['kind'] ): void {
        const n = this.selected();
        const page = this.identityPage();
        if( !n ) return;
        if( kind === 'Remote' && page && !page.inTenant ) this.startAddRemote( page.identity );
        else if( kind === 'Client' && page && !page.inTenant && !this.isDeploymentView() && this.state()?.catalogVersion ) this.startAddClient( page.identity.party.appPath );
        else this.addEntryDialog.set( { path: n.path, kind, name: '' } );
    }

    /** The name of the entry of the "Add..." dialog is free and valid. */
    readonly addEntryValid = computed( () => {
        const d = this.addEntryDialog();
        const name = d?.name.trim();
        return !!name && !name.includes( ':' ) && !name.startsWith( '$' ) && name.toLowerCase() !== 'defaults'
               && !this.hasProperty( `${d!.path}:${name}` );
    } );

    /**
     * Adds the entry of the "Add..." dialog ("{Name}": {}, the sections above it are written when they are implicit) and
     * selects it.
     */
    async confirmAddEntryAsync(): Promise<void> {
        const d = this.addEntryDialog();
        if( !d || !this.addEntryValid() ) return;
        const path = `${d.path}:${d.name.trim()}`;
        const shape = this.shapes().get( d.path.toLowerCase() );
        const dictionary = shape?.dictionary;
        const json = d.kind !== 'Entry' || !dictionary || dictionary.model ? ModelSchema.newSection( shape?.schema, dictionary?.model ) : '""';
        await this.writeKeyAsync( { path, json } );
        if( !this.error() ) {
            this.addEntryDialog.set( null );
            this.select( path );
        }
    }

    /**
     * The form of the selected property: the model of its configurable type, or of a part of the "AppIdentity" (its
     * submodel in the schema of the "AppIdentity"), the keys that it doesn't show, and whether its owner is a client
     * feature (its frontiers are the ones of a client application).
     */
    readonly selectedForm = computed( () => {
        const page = this.identityPage();
        const hidden = page?.kind === 'Identity' ? page.hidden : [];
        const n = this.selected();
        const shape = n ? this.shapes().get( n.path.toLowerCase() ) : undefined;
        if( shape && !shape.folded && shape.submodel.length > 0 ) {
            // A nested model or an entry of a dictionary of models (its submodel is the one of its dictionary): a
            // dictionary lists its entries (selectedEntries), it has no form.
            if( shape.dictionary || !shape.childModel ) return undefined;
            const owner = this.#allNodesByPath().get( shape.owner.toLowerCase() );
            const schema = this.typeOf( owner )?.configurationSchema;
            return schema ? { schema, submodel: shape.submodel, hidden, clientApplication: isClientFeature( owner ) } : undefined;
        }
        const schema = this.selectedSchema();
        return schema ? { schema, submodel: [] as ReadonlyArray<string>, hidden, clientApplication: isClientFeature( n ) } : undefined;
    } );

    /** The entries of a dictionary of an "AppIdentity" (its "Defaults" entry is not one) and their keys. */
    #identityEntries( path: string ): IdentityEntry[] {
        const nodes = this.#nodesByPath();
        const childrenOf = ( p: string ) => {
            const prefix = p.toLowerCase() + ':';
            const children: { name: string, path: string }[] = [];
            for( const [k, n] of nodes ) {
                if( k.startsWith( prefix ) && k.indexOf( ':', prefix.length ) < 0 ) children.push( { name: n.name, path: n.path } );
            }
            return children;
        };
        return childrenOf( path ).filter( e => e.name.toLowerCase() !== 'defaults' )
                                 .map( e => ( { ...e, keys: childrenOf( e.path ) } ) );
    }

    /** Opens the "Names..." dialog of the "AppIdentity" of an App (on the page of its "Local"). */
    startNames( identity: SelectedIdentity ): void {
        this.namesDialog.set( { identity, fullName: this.#stringValue( identity.path + ':FullName' ) ?? '' } );
    }

    /** Whether the full name of an App is written (no domain, or a fleet: the pattern of its party name). */
    isFullNameEditable( party: EditorParty ): boolean {
        return !party.domain || party.isFleet;
    }

    /** Where the domain of the party of an App comes from: the key of its explanation and its parameters. */
    domainSource( party: EditorParty ): { key: string, segments?: string } {
        if( !party.domain ) return { key: 'CK.Configurator.Editor.Names.DomainNone' };
        if( this.view()?.includes( '/' ) ) return { key: 'CK.Configurator.Editor.Names.DomainFromDeployment' };
        const segments = this.#segmentsOf( party.appPath );
        if( !segments ) return { key: 'CK.Configurator.Editor.Names.DomainFromSolution' };
        return { key: this.domainInfo() ? 'CK.Configurator.Editor.Names.DomainFromSolutionAndSegments' : 'CK.Configurator.Editor.Names.DomainFromSegments', segments };
    }

    /** Whether the party of an App is the name of its AppContext: its single App ("App" without a "Name"). */
    isSingleApp( appPath: string ): boolean {
        return /:app$/i.test( appPath ) && !this.hasProperty( appPath + ':Name' );
    }

    /** Where the environment of the view comes from: the key of its explanation. */
    environmentSource(): string {
        return this.isDeploymentView() ? 'CK.Configurator.Editor.Names.EnvironmentFromDeployment'
             : this.hasProperty( 'Environment' ) ? 'CK.Configurator.Editor.Names.EnvironmentFromSolution'
             : 'CK.Configurator.Editor.Names.EnvironmentDefault';
    }

    /** The segments of the name of an App ("Customers" for "Customers.$Acme"), with '/' between them. */
    #segmentsOf( appPath: string ): string | undefined {
        const iApps = appPath.toLowerCase().indexOf( ':apps:' );
        const name = iApps >= 0 ? appPath.substring( iApps + 6 ) : this.#stringValue( appPath + ':Name' ) ?? '';
        const parts = name.split( '.' );
        return parts.length > 1 ? parts.slice( 0, -1 ).join( '/' ) : undefined;
    }

    /** The "Rename..." of the party of the "Names..." dialog: the App, or the AppContext of a single App. */
    renamePartyFromNames(): void {
        const d = this.namesDialog();
        if( !d ) return;
        this.namesDialog.set( null );
        this.startRename( d.identity.party.appPath );
    }

    /** The "Rename the domain..." of the "Names..." dialog. */
    renameDomainFromNames(): void {
        this.namesDialog.set( null );
        this.startRenameDomain();
    }

    /** Writes the full name of the "Names..." dialog (no domain, a fleet); an empty one removes it. */
    async applyFullNameAsync(): Promise<void> {
        const d = this.namesDialog();
        if( !d ) return;
        const path = d.identity.path + ':FullName';
        const fullName = d.fullName.trim();
        if( fullName ) {
            await this.writeKeyAsync( { path, json: JSON.stringify( fullName ) } );
        } else if( this.hasProperty( path ) ) {
            await this.removeAsync( path );
        }
        if( !this.error() ) this.namesDialog.set( null );
    }

    /** Selects the App of a party: its "AppIdentity" when it has one, the App otherwise. */
    selectParty( party: EditorParty ): void {
        const identity = party.appPath + ':AppIdentity';
        this.select( this.hasProperty( identity ) ? identity : party.appPath );
    }

    /** Opens the "Add a remote..." dialog of the selected "AppIdentity" of an App. */
    startAddRemote( identity: SelectedIdentity ): void {
        this.addRemoteDialog.set( { identity, name: '' } );
    }

    /** The Apps that the App of the "Add a remote..." dialog can add as remotes: the other ones, that it doesn't have yet. */
    readonly addRemoteApps = computed( () => {
        const d = this.addRemoteDialog();
        const s = this.state();
        if( !d || !s ) return [];
        const remotes = (d.identity.path + ':Remotes:').toLowerCase();
        return s.parties.filter( p => p.appPath !== d.identity.party.appPath
                                      && !p.remotePaths.some( r => r.toLowerCase().startsWith( remotes ) ) );
    } );

    /** The App that the remote of the "Add a remote..." dialog is: its name is the remote key of another App. */
    readonly addRemoteTarget = computed( () => {
        const d = this.addRemoteDialog();
        const name = d?.name.trim().toLowerCase();
        return name ? this.state()?.parties.find( p => p.appPath !== d!.identity.party.appPath && p.remoteKey.toLowerCase() === name ) : undefined;
    } );

    /** Whether the App that the remote of the "Add a remote..." dialog is has the App of the dialog as a remote already. */
    readonly addRemoteHasReverse = computed( () => {
        const t = this.addRemoteTarget();
        const d = this.addRemoteDialog();
        if( !t || !d ) return false;
        const remotes = (t.appPath + ':AppIdentity:Remotes:').toLowerCase();
        const self = this.state()?.parties.find( p => p.appPath === d.identity.party.appPath );
        return !!self?.remotePaths.some( r => r.toLowerCase().startsWith( remotes ) );
    } );

    /** The name of the remote of the "Add a remote..." dialog is free and valid (and not the App itself). */
    readonly addRemoteValid = computed( () => {
        const d = this.addRemoteDialog();
        const name = d?.name.trim();
        return !!name && !name.includes( ':' ) && !name.startsWith( '$' ) && name.toLowerCase() !== 'defaults'
               && name.toLowerCase() !== d!.identity.party.remoteKey.toLowerCase()
               && !this.hasProperty( `${d!.identity.path}:Remotes:${name}` );
    } );

    /**
     * Adds the remote of the "Add a remote..." dialog ("AppIdentity:Remotes:{Name}": {}) and selects it. A remote that is
     * an App gets its reverse: the App of the dialog becomes a remote of this App (one undo).
     */
    async confirmAddRemoteAsync(): Promise<void> {
        const d = this.addRemoteDialog();
        if( !d || !this.addRemoteValid() ) return;
        const c = new AddRemoteCommand();
        c.appPath = d.identity.party.appPath;
        c.name = d.name.trim();
        await this.runAsync( c );
        if( !this.error() ) {
            this.addRemoteDialog.set( null );
            this.select( `${d.identity.path}:Remotes:${c.name}` );
        }
    }

    /** The App of a property of the tree when it is the App itself (its contextual menu removes it). */
    appNodeApp( n: EditorNode ): EditorApp | undefined {
        return n.role === 'App' ? this.state()?.apps.find( a => a.appPath === n.path ) : undefined;
    }

    /** Removes the AppContext or the App of the confirmation: their projects are deleted (git is the undo). */
    async removeStructureAsync(): Promise<void> {
        const d = this.removeStructure();
        if( !d || !await this.#saveFirstAsync() ) return;
        if( d.kind === 'AppContext' ) {
            const c = new RemoveAppContextCommand();
            c.name = d.name;
            await this.runAsync( c );
        } else {
            const c = new RemoveAppCommand();
            c.appName = d.name;
            await this.runAsync( c );
        }
        if( !this.error() ) this.removeStructure.set( null );
    }

    /** Whether a problem has a fix of the set of an App. */
    isAppFix( p: EditorProblem ): boolean {
        return !!p.fix && !!p.fixArgument && appFixes.includes( p.fix );
    }

    /** Adds the missing side of the connection of a remote that is an App. */
    addReverseRemoteAsync( path: string ): Promise<void> {
        const c = new AddReverseRemoteCommand();
        c.path = path;
        return this.runAsync( c );
    }

    /** The connection of a remote that is an App, undefined for any other property. */
    connection( path: string ): EditorConnection | undefined {
        const lower = path.toLowerCase();
        return this.state()?.connections.find( c => c.path.toLowerCase() === lower );
    }

    /** The party name of the App that a remote is ("$Auth3"), empty when it is not an App. */
    connectedParty( path: string ): string {
        const c = this.connection( path );
        return (c && this.state()?.parties.find( p => p.appPath === c.appPath )?.party) ?? '';
    }

    /** Applies the fix of a problem of the set of an App: the path of the problem designates the App. */
    applyFixAsync( p: EditorProblem ): Promise<void> {
        const arg = p.fixArgument!;
        switch( p.fix ) {
            case 'AddPackage': return this.addPackageAsync( p.path, arg );
            case 'MakeReference': return this.addPackageAsync( p.path, arg );
            case 'OptimizeOut': return this.removePackageAsync( p.path, arg );
            case 'RemoveReference': return this.removePackageAsync( p.path, arg );
            case 'RemoveTypesEntry': return this.removeTypeAsync( p.path, arg );
            case 'SyncEngines': return this.syncEnginesAsync( arg );
            case 'AlignVersions': return this.alignVersionsAsync( arg );
            case 'UseProfile': return this.useProfileAsync( arg );
            case 'ChangeProfile': return this.startUpgradeProfileAsync( arg );
            case 'AddEntry': return this.addEntryAsync( p.path, arg );
            case 'SetValue': return this.writeKeyAsync( { path: p.path, json: arg } );
            case 'AddReverseRemote': return this.addReverseRemoteAsync( p.path );
        }
        return Promise.resolve();
    }

    /**
     * The path of a property as it is shown: without "AppContexts:" ("Auth3:App:Local:HttpEndpoint"). The keys of the
     * document don't change.
     */
    shortPath( path: string ): string {
        return path.startsWith( 'AppContexts:' ) ? path.substring( 'AppContexts:'.length ) : path;
    }

    /**
     * The name of a property as it is shown (the tree, the path, the structure of the home): its key, but the name of the
     * single "App" of an AppContext ("$Front": its "Name", or the name of the AppContext with a '$'), as the Apps of
     * "Apps" show their name (their key).
     */
    displayName( n: EditorNode ): string {
        if( n.kind === 'Object' && /^appcontexts:[^:]+:app$/i.test( n.path ) ) {
            return this.state()?.apps.find( a => a.appPath === n.path )?.appName ?? n.name;
        }
        return n.name;
    }
}
