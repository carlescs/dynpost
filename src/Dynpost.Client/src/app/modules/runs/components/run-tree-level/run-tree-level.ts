import { Component, inject, input } from '@angular/core';
import { CdkDrag, CdkDragPlaceholder, CdkDragPreview, CdkDragStart } from '@angular/cdk/drag-drop';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  faChevronDown,
  faChevronRight,
  faCircleExclamation,
  faFolder,
  faFolderOpen,
  faFolderPlus,
  faClock,
  faGaugeHigh,
  faPen,
  faPlus,
  faTrash,
} from '@fortawesome/free-solid-svg-icons';
import { DragChip } from '../../../../components/drag-chip/drag-chip';
import { FolderDrop } from '../../../../components/folder-drop/folder-drop';
import { NameInput } from '../../../../components/name-input/name-input';
import { RootDropZone } from '../../../../components/root-drop-zone/root-drop-zone';
import { SharingToggle } from '../../../../components/sharing-toggle/sharing-toggle';
import { RunTreeNode } from '../../models/run-tree';
import { RunTreeState } from '../../services/run-tree-state';

/**
 * One level of the Load runs tree: the folders and plans of a folder. Folders render their own
 * level recursively. Every entry can be dragged onto a folder (or the top level) to move it
 * there; like the explorer's tree, this is a component so each `cdkDrag` finds its folder's drop
 * list through dependency injection.
 */
@Component({
  selector: 'ul[app-run-tree-level]',
  imports: [
    CdkDrag,
    CdkDragPlaceholder,
    CdkDragPreview,
    DragChip,
    FaIconComponent,
    FolderDrop,
    NameInput,
    RootDropZone,
    SharingToggle,
    RunTreeLevel,
  ],
  templateUrl: './run-tree-level.html',
})
export class RunTreeLevel {
  readonly nodes = input.required<RunTreeNode[]>();
  readonly depth = input(0);
  /** Path of the folder these entries are in; the tree's `root` for the top level. */
  readonly parent = input('');

  protected readonly state = inject(RunTreeState);

  protected readonly faCircleExclamation = faCircleExclamation;
  protected readonly faFolder = faFolder;
  protected readonly faFolderOpen = faFolderOpen;
  protected readonly faFolderPlus = faFolderPlus;
  protected readonly faGaugeHigh = faGaugeHigh;
  protected readonly faClock = faClock;
  protected readonly faPen = faPen;
  protected readonly faPlus = faPlus;
  protected readonly faTrash = faTrash;

  protected readonly rowButton =
    'flex size-5 items-center justify-center rounded text-xs text-slate-500 hover:bg-slate-300 hover:text-slate-800';

  protected indent(): number {
    return 12 + this.depth() * 16;
  }

  protected chevron(node: RunTreeNode) {
    return this.state.isExpanded(node) ? faChevronDown : faChevronRight;
  }

  protected isDropTarget(node: { path: string }): boolean {
    return this.state.dropTarget() === node.path;
  }

  /** A plain click opens or closes the folder; Ctrl and Shift only change the selection. */
  protected onFolderClick(node: RunTreeNode, event: MouseEvent): void {
    if (this.state.select(node, event)) this.state.toggle(node);
  }

  /** A plain click opens the entry; Ctrl and Shift only change the selection. */
  protected onPlanClick(node: RunTreeNode, event: MouseEvent): void {
    if (this.state.select(node, event)) void this.state.store.open(node.path);
  }

  protected dragStarted(node: RunTreeNode, event: CdkDragStart<RunTreeNode>): void {
    this.state.startDrag(node, event.event);
  }

  protected onPlanKeydown(event: KeyboardEvent, node: RunTreeNode): void {
    if (event.key === 'Escape') {
      this.state.clearSelection();
    } else if (event.key === 'Delete') {
      event.preventDefault();
      void this.state.store.delete(node.path);
    }
  }

  protected onFolderKeydown(event: KeyboardEvent, node: RunTreeNode): void {
    if (event.key === 'Escape') {
      this.state.clearSelection();
    } else if (event.key === 'F2') {
      event.preventDefault();
      this.state.startRename(node);
    } else if (event.key === 'Delete') {
      event.preventDefault();
      void this.state.store.deleteFolder(node.path);
    }
  }
}
