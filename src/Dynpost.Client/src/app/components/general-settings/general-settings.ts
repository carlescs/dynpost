import { Component, inject } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import { IconDefinition, faDesktop, faMoon, faSun } from '@fortawesome/free-solid-svg-icons';
import { Theme } from '../../models/messages';
import { ThemeStore } from '../../services/theme-store';
import { WindowFrame } from '../../services/window-frame';

/**
 * The general settings: the color theme and the window (title bar, instances, system tray). Each is saved
 * as soon as it is changed. A section of the settings page.
 */
@Component({
  selector: 'app-general-settings',
  imports: [FaIconComponent],
  templateUrl: './general-settings.html',
})
export class GeneralSettings {
  protected readonly theme = inject(ThemeStore);
  protected readonly frame = inject(WindowFrame);
  protected readonly themeOptions: readonly {
    value: Theme;
    label: string;
    icon: IconDefinition;
  }[] = [
    { value: 'light', label: 'Light', icon: faSun },
    { value: 'dark', label: 'Dark', icon: faMoon },
    { value: 'system', label: 'System', icon: faDesktop },
  ];
}
