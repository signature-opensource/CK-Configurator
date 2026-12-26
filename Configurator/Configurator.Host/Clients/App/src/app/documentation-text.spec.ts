import { TestBed } from '@angular/core/testing';
import { DocumentationText } from '@local/ck-gen';
import { appConfig } from './app.config';

describe( 'the documentation of a key', () => {
    async function create( text: string ) {
        await TestBed.configureTestingModule( { imports: [DocumentationText], providers: [...appConfig.providers] } ).compileComponents();
        const f = TestBed.createComponent( DocumentationText );
        const e = f.nativeElement as HTMLElement;
        const set = ( t: string ) => { f.componentRef.setInput( 'text', t ); f.detectChanges(); };
        const texts = ( selector: string ) => Array.from( e.querySelectorAll( selector ) ).map( x => x.textContent );
        const more = () => e.querySelector( 'button' );
        set( text );
        return { set, texts, more, toggle: () => { more()!.click(); f.detectChanges(); } };
    }

    it( 'shows the first paragraph, "More" opens the paragraphs and the lists', async () => {
        const d = await create( 'First.\n\nOne of:\n\n- Off: nothing.\n- On:\n  1. A.\n  2. B.\n\nLast - 1. one.' );
        expect( [d.texts( 'p' ), d.texts( '[role=listitem]' ), d.more()!.getAttribute( 'aria-expanded' )] ).toEqual( [['First.'], [], 'false'] );
        d.toggle();
        expect( d.texts( 'p' ) ).toEqual( ['First.', 'One of:', 'Last - 1. one.'] );
        expect( d.texts( '[role=listitem]' ) ).toEqual( ['\u2022Off: nothing.', '\u2022On:', '1.A.', '2.B.'] );
        d.toggle();
        expect( d.texts( 'p' ) ).toEqual( ['First.'] );
        // Another text: closed again.
        d.toggle();
        d.set( 'Other.\n\nMore of it.' );
        expect( d.texts( 'p' ) ).toEqual( ['Other.'] );
    } );

    it( 'has no "More" for a single paragraph', async () => {
        const d = await create( 'Only one.' );
        expect( [d.texts( 'p' ), d.more()] ).toEqual( [['Only one.'], null] );
    } );
} );
