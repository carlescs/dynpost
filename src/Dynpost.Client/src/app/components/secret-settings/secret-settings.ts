import { Component, OnInit, inject, signal } from '@angular/core';
import { Bridge, BridgeError } from '../../services/bridge';
import { SecretStorage } from '../../models/messages';

/**
 * Where secret variable values are kept — the workspace's `.dynpost/secrets.yaml` or the
 * operating system's credential store — and whether secrets without a value take one from the
 * workspace's `.env` file. Per user (the host's settings file). A section of the settings page.
 */
@Component({
  selector: 'app-secret-settings',
  templateUrl: './secret-settings.html',
})
export class SecretSettings implements OnInit {
  private readonly bridge = inject(Bridge);

  protected readonly loaded = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Whether the settings shown were just saved; cleared by the next change. */
  protected readonly saved = signal(false);
  protected readonly storage = signal<SecretStorage>('file');
  protected readonly useDotEnv = signal(false);
  protected readonly keychainAvailable = signal(false);
  protected readonly keychainName = signal('the system keychain');

  async ngOnInit(): Promise<void> {
    try {
      const settings = await this.bridge.send('secrets.getSettings');
      this.storage.set(settings.storage);
      this.useDotEnv.set(settings.useDotEnv);
      this.keychainAvailable.set(settings.keychainAvailable);
      this.keychainName.set(settings.keychainName);
      this.loaded.set(true);
    } catch (error) {
      this.error.set(error instanceof BridgeError ? error.message : String(error));
    }
  }

  protected async save(): Promise<void> {
    this.saving.set(true);
    this.error.set(null);
    this.saved.set(false);
    try {
      await this.bridge.send('secrets.setSettings', {
        storage: this.storage(),
        useDotEnv: this.useDotEnv(),
      });
      this.saved.set(true);
    } catch (error) {
      this.error.set(error instanceof BridgeError ? error.message : String(error));
    } finally {
      this.saving.set(false);
    }
  }
}
