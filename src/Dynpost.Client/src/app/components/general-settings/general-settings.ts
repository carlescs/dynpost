import { Component, computed, inject } from '@angular/core';
import { FaIconComponent } from '@fortawesome/angular-fontawesome';
import {
  IconDefinition,
  faCircleArrowUp,
  faDesktop,
  faMoon,
  faRotate,
  faSun,
} from '@fortawesome/free-solid-svg-icons';
import { Theme } from '../../models/messages';
import { ThemeStore } from '../../services/theme-store';
import { UpdateStore } from '../../services/update-store';
import { WindowFrame } from '../../services/window-frame';

/**
 * The general settings: the color theme, the window (title bar, system tray) and updates. Each
 * applies as soon as it is changed. A section of the settings page.
 */
@Component({
  selector: 'app-general-settings',
  imports: [FaIconComponent],
  templateUrl: './general-settings.html',
})
export class GeneralSettings {
  protected readonly theme = inject(ThemeStore);
  protected readonly frame = inject(WindowFrame);
  protected readonly updates = inject(UpdateStore);
  protected readonly faRotate = faRotate;
  protected readonly faCircleArrowUp = faCircleArrowUp;
  protected readonly themeOptions: readonly {
    value: Theme;
    label: string;
    icon: IconDefinition;
  }[] = [
    { value: 'light', label: 'Light', icon: faSun },
    { value: 'dark', label: 'Dark', icon: faMoon },
    { value: 'system', label: 'System', icon: faDesktop },
  ];

  /** The note under "Check for updates": why it is disabled, or what the last check found. */
  protected readonly updateNote = computed(() =>
    this.updates.supported() === false
      ? { ok: true, message: 'Only installed copies can update themselves' }
      : this.updates.checking()
        ? null
        : this.updates.lastCheck(),
  );
}
