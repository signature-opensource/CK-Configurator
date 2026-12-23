import { TestBed } from '@angular/core/testing';
import { compareWithBuild, EditorProblem, EditorSectionReport, FrontierEditor, FrontierValue, previewGroups } from '@local/ck-gen';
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

    it( 'without the plugins, the rows say what the candidates know and there is no preview', () => {
        const { editor } = create( false );
        expect( editor.entries( 'Types' ).map( e => [e.kind, e.unknown, e.refused] ) ).toEqual( [['Assembly', false, false], ['Type', false, false], ['Name', false, false]] );
        expect( editor.previews() ).toEqual( [] );
        expect( editor.otherProblems() ).toEqual( [] );
    } );
} );
