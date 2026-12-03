import { Component, inject } from '@angular/core';
import { ThemeStore } from '../../services/theme-store';
import { WindowFrame } from '../../services/window-frame';

/**
 * The general settings: the color theme and the window (title bar, system tray). Each applies
 * as soon as it is changed. A section of the settings page.
 */
@Component({
  selector: 'app-general-settings',
  templateUrl: './general-settings.html',
})
export class GeneralSettings {
  protected readonly theme = inject(ThemeStore);
  protected readonly frame = inject(WindowFrame);
}
