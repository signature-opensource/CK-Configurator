import { newClient } from '@local/ck-gen';

// What "Add a client" writes for each kind of client.
describe( 'a new client', () => {
    it( 'is an NgApp with the TypeScript that it requires', () => {
        const c = newClient( 'Angular', false, [] );
        expect( c.packageIds ).toEqual( ['CK.TS.Angular'] );
        expect( JSON.parse( c.json ) ).toEqual( { TypeScript: true, NgApp: { DevServerPort: 4200 } } );
        expect( c.httpEndpointJson ).toBeUndefined();
    } );

    it( 'has an endpoint only when its party serves it, on free ports', () => {
        const nodes = [
            { path: 'A:App:AppIdentity:Local:PartyClient:App:NgApp:DevServerPort', value: '4200' },
            { path: 'A:App:AppIdentity:Local:HttpEndpoint:Urls', value: 'http://localhost:5000;https://localhost:5001' },
            { path: 'A:App:Other', value: null }
        ];
        const c = newClient( 'Angular', true, nodes );
        expect( c.packageIds ).toEqual( ['CK.TS.Angular', 'CK.TS.AspNet.Clients'] );
        expect( JSON.parse( c.json ) ).toEqual( { TypeScript: true, NgApp: { DevServerPort: 4201 }, Hosting: true } );
        expect( JSON.parse( c.httpEndpointJson! ) ).toEqual( { Urls: 'http://localhost:5002' } );
    } );

    it( 'can be a plain TypeScript project or have no feature', () => {
        expect( newClient( 'TypeScript', true, [] ) ).toEqual( { packageIds: ['CK.TypeScript'], json: '{ "TypeScript": true }' } );
        expect( newClient( 'Empty', true, [] ) ).toEqual( { packageIds: ['CK.AppIdentity.PartyClient'], json: '{}' } );
    } );
} );
