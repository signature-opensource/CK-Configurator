import { TestBed } from '@angular/core/testing';
import { compareWithBuild, EditorProblem, EditorReportPreview, EditorSectionReport, firstSentenceOf, FrontierCandidates, FrontierEditor, frontierTypes, FrontierValue, previewGroups, shortNameOf } from '@local/ck-gen';
import { appConfig } from './app.config';

// KW7: what the frontier editor shows comes from the report of the CKonf plugins on its section.
const path = 'AppContexts:A:App:AppIdentity:Local:PartyClient:Web:Cris:Frontier';

function report(): EditorSectionReport {
    return {
        path,
        entries: [
            { path: `${path}:Types:0`, kind: 'Glob', detail: '3 exchangeable types.', state: 'Known' },
            { path: `${path}:Types:1`, kind: 'Type', detail: 'Command (Internal).', state: 'Refused' },
            { path: `${path}:Types:2`, kind: 'Name', detail: null, state: 'Unknown' }
        ],
        previews: [
            { group: 'Commands', text: 'IOneCommand', detail: 'Acme.IOneCommand, Acme (Public)' },
            { group: 'Commands', text: 'INestedCommand', detail: 'Acme.Outer.INestedCommand, Acme (Public)' },
            { group: 'Commands', text: 'IOtherCommand', detail: 'Other.IOtherCommand, Other (Public)' },
            { group: 'Needed by its packages', text: 'IThing', detail: 'Registered by Acme.TS.', path: `${path}:Types`, fix: 'AddEntry', fixArgument: 'Acme.IThing, Acme' }
        ]
    } as unknown as EditorSectionReport;
}

const problems = [
    { path: `${path}:Types`, severity: 'Error', message: "'Acme.ITwoCommand, Acme' is [Internal].", layer: 'Plugin', fix: 'RemoveEntry', fixArgument: 'Acme.ITwoCommand, Acme' },
    { path: `${path}:Types`, severity: 'Error', message: "'IThing' is needed.", layer: 'Plugin', fix: 'AddEntry', fixArgument: 'Acme.IThing, Acme' },
    { path, severity: 'Warning', message: 'Something.', layer: 'Plugin' }
] as unknown as EditorProblem[];

const value: FrontierValue = { written: true, types: ['*, Acme', 'Acme.ITwoCommand, Acme', 'Workers'], excluded: [] };

describe( 'previewGroups and compareWithBuild', () => {
    it( 'the commands are by assembly, the other groups as they are', () => {
        const g = previewGroups( report() );
        expect( g.map( x => [x.group, x.count] ) ).toEqual( [['Commands', 3], ['Needed by its packages', 1]] );
        expect( g[0].parts.map( p => [p.assembly, p.items.map( i => i.text )] ) ).toEqual( [['Acme', ['IOneCommand', 'INestedCommand']], ['Other', ['IOtherCommand']]] );
        expect( g[1].parts.map( p => p.assembly ) ).toEqual( [undefined] );
        expect( previewGroups( undefined ) ).toEqual( [] );
    } );

    it( 'the commands of the preview are compared with the build by their full name', () => {
        const c = compareWithBuild( report(), { builtAt: '2026-12-23', changedSince: true, commands: ['Acme.IOneCommand', 'Acme.Outer+INestedCommand', 'Acme.IGoneCommand'] } )!;
        expect( c.count ).toBe( 3 );
        expect( c.notInBuild ).toEqual( ['Other.IOtherCommand'] );
        expect( c.notNamed ).toEqual( ['Acme.IGoneCommand'] );
        expect( c.changedSince ).toBe( true );
        expect( compareWithBuild( report(), { changedSince: false } ) ).toEqual( { builtAt: undefined, changedSince: false, notInBuild: [], notNamed: [] } );
        expect( compareWithBuild( undefined, { builtAt: '2026-12-23', changedSince: false, commands: [] } ) ).toBeUndefined();
    } );
} );

describe( 'FrontierEditor', () => {
    beforeEach( async () => {
        await TestBed.configureTestingModule( { providers: appConfig.providers, imports: [FrontierEditor] } ).compileComponents();
    } );

    function create( withReport: boolean ) {
        const fixture = TestBed.createComponent( FrontierEditor );
        fixture.componentRef.setInput( 'value', value );
        if( withReport ) {
            fixture.componentRef.setInput( 'report', report() );
            fixture.componentRef.setInput( 'problems', problems );
        }
        const written: Array<string | null> = [];
        fixture.componentInstance.write.subscribe( w => written.push( w ) );
        fixture.detectChanges();
        return { editor: fixture.componentInstance, written, element: fixture.nativeElement as HTMLElement };
    }

    it( 'the rows are what the plugins say of the entries, a refused one with the message of its problem', () => {
        const { editor, element } = create( true );
        expect( editor.entries( 'Types' ) ).toEqual( [
            { entry: '*, Acme', kind: 'Assembly', detail: '3 exchangeable types.', unknown: false, refused: false, message: undefined },
            { entry: 'Acme.ITwoCommand, Acme', kind: 'Type', detail: 'Command (Internal).', unknown: false, refused: true, message: "'Acme.ITwoCommand, Acme' is [Internal]." },
            { entry: 'Workers', kind: 'Name', detail: undefined, unknown: true, refused: false, message: undefined }
        ] );
        // The problem of a row is not repeated under the rows.
        expect( editor.otherProblems().map( p => p.message ) ).toEqual( ["'IThing' is needed.", 'Something.'] );
        expect( element.textContent ).toContain( "'Acme.ITwoCommand, Acme' is [Internal]." );
    } );

    it( 'the fixes of the plugins on the lists are applied here', () => {
        const { editor, written } = create( true );
        expect( editor.canFix( 'AddEntry', `${path}:Types`, 'Acme.IThing, Acme' ) ).toBe( true );
        expect( editor.canFix( 'SetValue', `${path}:Types`, '[]' ) ).toBe( false );
        expect( editor.canFix( 'AddEntry', path, 'X, Y' ) ).toBe( false );
        editor.applyFix( 'AddEntry', `${path}:Types`, 'Acme.IThing, Acme' );
        editor.applyFix( 'RemoveEntry', `${path}:Types`, 'Acme.ITwoCommand, Acme' );
        expect( written.map( w => JSON.parse( w! ) ) ).toEqual( [
            { Types: ['*, Acme', 'Acme.ITwoCommand, Acme', 'Workers', 'Acme.IThing, Acme'] },
            { Types: ['*, Acme', 'Workers'] }
        ] );
    } );

    it( 'a type shows its summary, an assembly unfolds to its commands and says which ones the client gets', () => {
        const command = ( name: string, exposure: string, summary?: string ) => ( { name, typeName: `Acme.${name}, Acme`, assembly: 'Acme', exposure, summary } );
        const candidates = { namedFrontiers: [], commands: [
            command( 'IOneCommand', 'Public', 'Does one thing. And more.' ),
            command( 'IDroppedCommand', 'Public' ),
            command( 'IHiddenCommand', 'Public' ),
            command( 'ITwoCommand', 'Internal', 'Completes it.\n\nA client never sends it.' )
        ] } as unknown as FrontierCandidates;
        const fixture = TestBed.createComponent( FrontierEditor );
        fixture.componentRef.setInput( 'value', { ...value, excluded: ['Acme.IHiddenCommand,Acme'] } );
        fixture.componentRef.setInput( 'candidates', candidates );
        fixture.componentRef.setInput( 'clientApplication', true );
        fixture.detectChanges();
        const editor = fixture.componentInstance;
        const element = fixture.nativeElement as HTMLElement;
        const states = () => editor.assemblyCommands( 'Types', '*, Acme' ).map( c => [c.name, c.state] );
        // Without the plugins, nothing is said to be dropped.
        expect( states() ).toEqual( [['IOneCommand', 'Included'], ['IDroppedCommand', 'Included'], ['IHiddenCommand', 'Excluded'], ['ITwoCommand', 'Internal']] );
        expect( element.textContent ).toContain( 'Completes it.' );
        expect( element.textContent ).not.toContain( 'A client never sends it.' );
        expect( element.textContent ).not.toContain( 'Does one thing.' );
        editor.toggle( 'Types', '*, Acme' );
        editor.toggle( 'Types', 'Acme.ITwoCommand, Acme' );
        fixture.detectChanges();
        expect( element.textContent ).toContain( 'Does one thing.' );
        expect( element.textContent ).toContain( 'Acme.ITwoCommand, Acme' );
        expect( editor.options( 'Types' ).find( g => g.group === 'Commands' )!.options.map( o => [o.label, o.summary] ) )
            .toEqual( [['IOneCommand', 'Does one thing.'], ['IDroppedCommand', undefined]] );
        // The plugins compiled the frontier: IDroppedCommand is not in it.
        fixture.componentRef.setInput( 'report', report() );
        expect( states()[1] ).toEqual( ['IDroppedCommand', 'Dropped'] );
        expect( states()[0] ).toEqual( ['IOneCommand', 'Included'] );
    } );

    it( 'all the types are read once opened, and again by an edit, with the protocol tag and a filter', async () => {
        const all = [
            { group: 'All types', text: 'Acme.IOneCommand', detail: 'Command' },
            { group: 'All types', text: 'CK.Cris.ICrisCallResult', detail: 'PrimaryPoco (protocol)' },
            { group: 'All types', text: 'List<string>', detail: 'List' }
        ] as unknown as EditorReportPreview[];
        const names = ( filter?: string ) => frontierTypes( all, filter ).map( t => t.name );
        expect( names() ).toEqual( ['Acme.IOneCommand', 'CK.Cris.ICrisCallResult', 'List<string>'] );
        expect( names( ' protocol ' ) ).toEqual( ['CK.Cris.ICrisCallResult'] );
        expect( names( 'COMMAND acme' ) ).toEqual( ['Acme.IOneCommand'] );
        expect( frontierTypes( all )[1] ).toEqual( { name: 'CK.Cris.ICrisCallResult', kind: 'PrimaryPoco', protocol: true } );

        const newReport = () => ( { ...report(), typeCount: 3 } as unknown as EditorSectionReport );
        const read: string[] = [];
        let answer: () => Promise<EditorReportPreview[]> = () => Promise.resolve( all );
        const fixture = TestBed.createComponent( FrontierEditor );
        fixture.componentRef.setInput( 'value', value );
        fixture.componentRef.setInput( 'report', newReport() );
        fixture.componentRef.setInput( 'loadTypes', ( p: string ) => { read.push( p ); return answer(); } );
        const settle = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
        await settle();
        const element = fixture.nativeElement as HTMLElement;
        const rows = () => element.querySelectorAll( '.ck-frontier-editor-types .ck-frontier-editor-command' ).length;
        // Closed: an edit reads nothing.
        fixture.componentRef.setInput( 'report', newReport() );
        await settle();
        expect( [read.length, rows()] ).toEqual( [0, 0] );
        const details = [...element.querySelectorAll( 'details' )].pop()!;
        details.open = true;
        details.dispatchEvent( new Event( 'toggle' ) );
        await settle();
        expect( read ).toEqual( [path] );
        expect( rows() ).toBe( 3 );
        expect( element.querySelectorAll( '.ck-frontier-editor-types nz-tag' ).length ).toBe( 1 );
        const box = element.querySelector( '.ck-frontier-editor-types-filter input' ) as HTMLInputElement;
        box.value = 'list<';
        box.dispatchEvent( new Event( 'input' ) );
        await settle();
        expect( rows() ).toBe( 1 );
        // An edit reads the list again, the filter stays; a failure is said.
        answer = () => Promise.resolve( [...all, { ...all[2], text: 'List<int>' } as EditorReportPreview] );
        fixture.componentRef.setInput( 'report', newReport() );
        await settle();
        expect( [read.length, rows()] ).toEqual( [2, 2] );
        answer = () => Promise.reject( new Error( 'No.' ) );
        fixture.componentRef.setInput( 'report', newReport() );
        await settle();
        expect( [fixture.componentInstance.types(), rows()] ).toEqual( ['Failed', 0] );
        // The frontier of plugins that don't list the types has no "All types".
        fixture.componentRef.setInput( 'report', { ...report(), typeCount: 0 } );
        await settle();
        expect( element.querySelector( '.ck-frontier-editor-types-filter' ) ).toBeNull();
    } );

    it( 'the short name of an entry and the first sentence of a summary', () => {
        expect( shortNameOf( 'Acme.Outer+INested, Acme' ) ).toBe( 'INested' );
        expect( firstSentenceOf( 'Completes a login (OAuth...) started\r\nby an `IStart`: it ends, e.g. here. Then it stops.' ) )
            .toBe( 'Completes a login (OAuth...) started by an IStart: it ends, e.g. here.' );
        expect( firstSentenceOf( ' ' ) ).toBeUndefined();
        expect( firstSentenceOf( null ) ).toBeUndefined();
    } );

    it( 'without the plugins, the rows say what the candidates know and there is no preview', () => {
        const { editor } = create( false );
        expect( editor.entries( 'Types' ).map( e => [e.kind, e.unknown, e.refused] ) ).toEqual( [['Assembly', false, false], ['Type', false, false], ['Name', false, false]] );
        expect( editor.previews() ).toEqual( [] );
        expect( editor.otherProblems() ).toEqual( [] );
    } );
} );
