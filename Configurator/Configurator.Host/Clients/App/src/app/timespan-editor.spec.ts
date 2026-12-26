import { TestBed } from '@angular/core/testing';
import { describeTimeSpan, formatTimeSpan, parseTimeSpan, TimeSpanEditor } from '@local/ck-gen';
import { appConfig } from './app.config';

// TS1-TS7: the editor of a duration.
describe( 'the duration editor', () => {
    it( 'reads a duration as .NET does and writes it in full', () => {
        const read = ( t: string ) => { const x = parseTimeSpan( t ); return x === undefined ? undefined : formatTimeSpan( x ); };
        const expected: Array<[string, string | undefined]> = [
            ['1.00:00:00', '1.00:00:00'], ['00:05:00', '00:05:00'], ['7', '7.00:00:00'], ['24:00:00', '24.00:00:00'], ['99:10:00', '99.10:00:00'],
            ['1:30', '01:30:00'], ['1:2:3:4', '1.02:03:04'], ['1.02:03', '1.02:03:00'], ['00:00:00.5', '00:00:00.5'], ['00:00:59.1234567', '00:00:59.1234567'],
            ['0', '00:00:00'], [' 7 ', '7.00:00:00'], ['10675199.02:48:05.4775807', '10675199.02:48:05.4775807'],
            ['10675200', undefined], ['24:00', undefined], ['36:00:00.5', undefined], ['00:90:00', undefined], ['00:00:60', undefined], ['1:24:00:00', undefined],
            ['-00:01:00', undefined], ['soon', undefined], ['', undefined]
        ];
        expect( expected.map( ( [t] ) => [t, read( t )] ) ).toEqual( expected );
    } );

    it( 'describes a duration', () => {
        const describe = ( t: string, day?: string ) => describeTimeSpan( parseTimeSpan( t )!, day );
        expect( [describe( '00:05:00' ), describe( '1.12:00:00' ), describe( '1.00:00:00', 'j' ), describe( '00:00:00.5' ), describe( '0' )] )
            .toEqual( ['5 min', '1 d 12 h', '1 j', '0.5 s', '0 s'] );
    } );

    async function create( value: unknown, effective?: string ) {
        await TestBed.configureTestingModule( { imports: [TimeSpanEditor], providers: [...appConfig.providers] } ).compileComponents();
        const f = TestBed.createComponent( TimeSpanEditor );
        const written: string[] = [];
        f.componentInstance.write.subscribe( t => written.push( t ) );
        const set = ( v: unknown, path = 'A' ) => { f.componentRef.setInput( 'path', path ); f.componentRef.setInput( 'value', v ); f.detectChanges(); };
        f.componentRef.setInput( 'effective', effective );
        set( value );
        const inputs = () => Array.from( ( f.nativeElement as HTMLElement ).querySelectorAll( 'input' ) );
        const type = ( i: number, text: string ) => { inputs()[i].value = text; inputs()[i].dispatchEvent( new Event( 'input' ) ); f.detectChanges(); };
        const leave = ( to: Element | null = null ) => { inputs()[0].dispatchEvent( new FocusEvent( 'focusout', { bubbles: true, relatedTarget: to } ) ); f.detectChanges(); };
        return { f, written, set, inputs, type, leave, values: () => inputs().map( i => i.value ), greys: () => inputs().map( i => i.placeholder ) };
    }

    it( 'writes the whole value once, when the focus leaves the four fields', async () => {
        const e = await create( '1.00:00:00' );
        expect( e.values() ).toEqual( ['1', '0', '0', '0'] );
        e.leave();
        e.type( 0, '0' );
        e.leave( e.inputs()[1] );
        e.type( 2, '90' );
        expect( e.written ).toEqual( [] );
        e.leave();
        expect( e.written ).toEqual( ['01:30:00'] );
        e.set( '01:30:00' );
        expect( e.values() ).toEqual( ['0', '1', '30', '0'] );
        // The same duration, typed otherwise: nothing is written.
        e.type( 1, '' );
        e.type( 2, '90' );
        e.leave();
        expect( e.written.length ).toBe( 1 );
        expect( e.values() ).toEqual( ['0', '1', '30', '0'] );
        // The four fields emptied: nothing either.
        [0, 1, 2, 3].forEach( i => e.type( i, '' ) );
        e.leave();
        expect( e.written.length ).toBe( 1 );
        expect( e.values() ).toEqual( ['0', '1', '30', '0'] );
        // An invalid field is not written and stays.
        e.type( 1, '2x' );
        e.leave();
        expect( [e.written.length, e.values()[1]] ).toEqual( [1, '2x'] );
        // What is being typed is dropped with another path, even with the same value.
        e.set( '01:30:00', 'B' );
        expect( e.values()[1] ).toBe( '1' );
    } );

    it( 'shows the value that applies in grey and completes it', async () => {
        const e = await create( undefined, '"00:05:00"' );
        expect( [e.values(), e.greys()] ).toEqual( [['', '', '', ''], ['0', '0', '5', '0']] );
        e.type( 3, '0,5' );
        e.inputs()[3].dispatchEvent( new KeyboardEvent( 'keydown', { key: 'Enter', bubbles: true } ) );
        expect( e.written ).toEqual( ['00:05:00.5'] );
        e.set( undefined, 'B' );
        e.inputs()[2].dispatchEvent( new KeyboardEvent( 'keydown', { key: 'ArrowUp', bubbles: true } ) );
        e.f.detectChanges();
        expect( e.values() ).toEqual( ['', '', '6', ''] );
    } );

    it( 'keeps as a text what the fields cannot show', async () => {
        const e = await create( '-00:01:00' );
        expect( e.values() ).toEqual( ['-00:01:00'] );
        e.inputs()[0].dispatchEvent( new FocusEvent( 'blur' ) );
        expect( e.written ).toEqual( [] );
        e.inputs()[0].value = '00:01:00';
        e.inputs()[0].dispatchEvent( new FocusEvent( 'blur' ) );
        expect( e.written ).toEqual( ['00:01:00'] );
        e.set( '00:01:00' );
        expect( e.values() ).toEqual( ['0', '0', '1', '0'] );
        // A value that is no string.
        e.set( 7 );
        expect( e.values() ).toEqual( ['7'] );
    } );
} );
