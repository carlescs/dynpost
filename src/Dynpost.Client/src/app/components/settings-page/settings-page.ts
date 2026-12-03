import { Component, inject } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  IconDefinition,
  faClockRotateLeft,
  faGear,
  faKey,
  faRobot,
  faSliders,
  faXmark,
} from '@fortawesome/free-solid-svg-icons';
import { GeneralSettings } from '../general-settings/general-settings';
import { HistorySettings } from '../history-settings/history-settings';
import { McpSettings } from '../mcp-settings/mcp-settings';
import { SecretSettings } from '../secret-settings/secret-settings';
import { SettingsPageStore, SettingsSection } from '../../services/settings-page-store';

interface SectionLink {
  id: SettingsSection;
  label: string;
  icon: IconDefinition;
}

/**
 * The app's settings, all per user, shown in the main area (`SettingsPageStore`): a list of
 * sections and the selected one.
 */
@Component({
  selector: 'app-settings-page',
  imports: [FaIconComponent, GeneralSettings, HistorySettings, SecretSettings, McpSettings],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  templateUrl: './settings-page.html',
})
export class SettingsPage {
  protected readonly store = inject(SettingsPageStore);
  protected readonly faGear = faGear;
  protected readonly faXmark = faXmark;
  protected readonly sections: readonly SectionLink[] = [
    { id: 'general', label: 'General', icon: faSliders },
    { id: 'history', label: 'Response history', icon: faClockRotateLeft },
    { id: 'secrets', label: 'Secrets', icon: faKey },
    { id: 'mcp', label: 'AI assistants (MCP)', icon: faRobot },
  ];
}
