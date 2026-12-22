import { FrontierCandidates, previewFrontier } from '@local/ck-gen';

// FE4-e: the preview of a frontier is a pure function of the candidates of its App.
function candidates(): FrontierCandidates {
    return {
        namedFrontiers: [
            { name: 'Workers', types: ['*, Acme', 'Shared'], excludedTypes: ['Acme.ITwoCommand, Acme'] },
            { name: 'Shared', types: ['Other.ISharedCommand, Other', 'Workers'], excludedTypes: [] }
        ],
        commands: [
            { name: 'IOneCommand', typeName: 'Acme.IOneCommand, Acme', assembly: 'Acme', exposure: 'Public' },
            { name: 'ITwoCommand', typeName: 'Acme.ITwoCommand, Acme', assembly: 'Acme', exposure: 'Public' },
            { name: 'IInternalCommand', typeName: 'Acme.IInternalCommand, Acme', assembly: 'Acme', exposure: 'Internal' },
            { name: 'IPrivateCommand', typeName: 'Acme.IPrivateCommand, Acme', assembly: 'Acme', exposure: 'Private' },
            { name: 'INestedCommand', typeName: 'Acme.Outer+INestedCommand, Acme', assembly: 'Acme', exposure: 'Public' },
            { name: 'ISharedCommand', typeName: 'Other.ISharedCommand, Other', assembly: 'Other', exposure: 'Public' }
        ]
    } as unknown as FrontierCandidates;
}

const names = ( p: ReturnType<typeof previewFrontier> ) => p.commands.map( c => c.name );

describe( 'previewFrontier', () => {
    it( 'a glob is the commands of the assembly but the private ones, an exclusion removes its commands', () => {
        const p = previewFrontier( ['*, Acme'], ['Acme.ITwoCommand, Acme'], candidates(), false );
        expect( names( p ) ).toEqual( ['IInternalCommand', 'INestedCommand', 'IOneCommand'] );
        expect( p.assemblies.map( a => a.assembly ) ).toEqual( ['Acme'] );
        expect( p.commands.find( c => c.name === 'INestedCommand' )!.fullName ).toBe( 'Acme.Outer.INestedCommand' );
        expect( previewFrontier( ['*, Acme'], ['*, Acme'], candidates(), false ).commands ).toEqual( [] );
    } );

    it( 'AllExchangeable is every non-private command, None is nothing', () => {
        expect( previewFrontier( ['AllExchangeable'], [], candidates(), false ).commands.length ).toBe( 5 );
        expect( previewFrontier( ['none'], [], candidates(), false ).commands ).toEqual( [] );
    } );

    it( 'a named frontier is expanded with its own exclusions, a cycle once', () => {
        const p = previewFrontier( ['Workers'], [], candidates(), false );
        expect( names( p ) ).toEqual( ['IInternalCommand', 'INestedCommand', 'IOneCommand', 'ISharedCommand'] );
        expect( p.assemblies.map( a => a.assembly ) ).toEqual( ['Acme', 'Other'] );
        expect( p.unknown ).toEqual( [] );
    } );

    it( 'an unknown name, a type that is not a command and a name in ExcludedTypes are listed as unknown', () => {
        const p = previewFrontier( ['Nope', 'Acme.IThing, Acme', 'Acme.IOneCommand, Acme'], ['Workers'], candidates(), false );
        expect( names( p ) ).toEqual( ['IOneCommand'] );
        expect( p.unknown ).toEqual( ['Nope', 'Acme.IThing, Acme', 'Workers'] );
    } );

    it( 'a client application does not count the internal commands', () => {
        const p = previewFrontier( ['*, Acme', 'Acme.IInternalCommand, Acme'], [], candidates(), true );
        expect( names( p ) ).toEqual( ['INestedCommand', 'IOneCommand', 'ITwoCommand'] );
        expect( p.internals ).toBe( 1 );
    } );

    it( 'compares the commands with the build list of the owner', () => {
        const build = { builtAt: '2026-12-22', changedSince: true, commands: ['Acme.IOneCommand', 'Acme.Outer+INestedCommand', 'CK.Cris.IAmbientValuesCollectCommand'] };
        const p = previewFrontier( ['*, Acme'], [], candidates(), true, build );
        expect( p.build ).toEqual( {
            builtAt: '2026-12-22',
            changedSince: true,
            count: 3,
            notInBuild: ['Acme.ITwoCommand'],
            notNamed: ['CK.Cris.IAmbientValuesCollectCommand']
        } );
        // Never built, or an owner that the build doesn't know: no comparison.
        expect( previewFrontier( ['*, Acme'], [], candidates(), true, { changedSince: false } ).build )
            .toEqual( { builtAt: undefined, changedSince: false, notInBuild: [], notNamed: [] } );
        expect( previewFrontier( ['*, Acme'], [], candidates(), true, { builtAt: 'd', changedSince: false } ).build!.count ).toBeUndefined();
        expect( previewFrontier( ['*, Acme'], [], candidates(), true ).build ).toBeUndefined();
    } );
} );
