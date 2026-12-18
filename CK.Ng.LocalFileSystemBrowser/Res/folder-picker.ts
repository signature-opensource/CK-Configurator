import { Component, inject, signal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NZ_MODAL_DATA, NzModalFooterDirective, NzModalRef, NzModalService, NzModalTitleDirective } from 'ng-zorro-antd/modal';
import { FolderMarkPredicate, markedWhenMatched } from './folder-mark';
import { FolderBrowser } from './folder-browser/folder-browser';

/** The options of pickFolderAsync. */
export interface FolderPickerOptions {
    /** The title of the dialog (by default, "Choose a folder"). */
    readonly title?: string;
    /** The folder that the dialog shows first (by default, or when it doesn't exist, the home folder). */
    readonly folder?: string | null;
    /** The file name patterns that mark a folder ("ckonf.jsonc", "*.slnx"). */
    readonly markerPatterns?: ReadonlyArray<string>;
    /** What decides the mark of a folder (by default, a file matches a marker pattern). */
    readonly isMarked?: FolderMarkPredicate;
    /** Whether a folder can be created. */
    readonly allowCreate?: boolean;
    /** Whether a folder whose name starts with a dot is hidden (a folder with the hidden or system attribute always is). */
    readonly dottedNamesAreHidden?: boolean;
    /** Whether the hidden folders are ignored at first ("Show hidden folders" starts unchecked). */
    readonly ignoreHiddenFolders?: boolean;
}

/**
 * The content of the dialog: a FolderBrowser; a double click on a folder chooses it. It brings its title and its footer
 * (nzModalTitle, nzModalFooter): it is created in an injection context, pickFolderAsync is not.
 */
@Component( {
    selector: 'ck-folder-picker-dialog',
    imports: [FolderBrowser, NzButtonModule, NzModalFooterDirective, NzModalTitleDirective, TranslatePipe],
    template: `<ng-container *nzModalTitle>{{ options.title ?? ('CK.LocalFileSystem.Browser.Title' | translate) }}</ng-container>
               <ck-folder-browser [(folder)]="folder" [markerPatterns]="options.markerPatterns ?? []" [isMarked]="options.isMarked ?? markedWhenMatched"
                                  [allowCreate]="!!options.allowCreate" [dottedNamesAreHidden]="!!options.dottedNamesAreHidden"
                                  [ignoreHiddenFolders]="!!options.ignoreHiddenFolders" (chosen)="ref.close( $event )" />
               <ng-container *nzModalFooter>
                   <button nz-button (click)="ref.close( null )">{{ 'CK.LocalFileSystem.Browser.Cancel' | translate }}</button>
                   <button nz-button nzType="primary" [disabled]="!folder()" (click)="ref.close( folder() )">{{ 'CK.LocalFileSystem.Browser.Select' | translate }}</button>
               </ng-container>`
} )
class FolderPickerDialog {
    readonly options = inject<FolderPickerOptions>( NZ_MODAL_DATA );
    readonly ref = inject<NzModalRef<FolderPickerDialog, string | null>>( NzModalRef );
    readonly folder = signal<string | null>( this.options.folder ?? null );
    readonly markedWhenMatched = markedWhenMatched;
}

/**
 * Opens the folder browser (FolderBrowser) of the machine of the backend in a modal. Resolves with the chosen folder
 * (its full path), or null when the dialog is cancelled. A double click on a folder chooses it; "Select this folder"
 * chooses the current one.
 *
 * The modal service is the caller's: NzModalModule provides it to the component that imports it (it is not a root
 * service), so the component injects it and gives it.
 *
 * The App must reference CK.LocalFileSystem (the handlers of the commands), and the page must be served to a local caller.
 */
export function pickFolderAsync( modal: NzModalService, options: FolderPickerOptions = {} ): Promise<string | null> {
    return new Promise( resolve => {
        const ref: NzModalRef<FolderPickerDialog, string | null> = modal.create( {
            nzContent: FolderPickerDialog,
            nzData: options,
            nzWidth: 720
        } );
        ref.afterClose.subscribe( r => resolve( r ?? null ) );
    } );
}
