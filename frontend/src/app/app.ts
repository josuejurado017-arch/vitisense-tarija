import { Component, OnDestroy, OnInit, effect, inject } from '@angular/core';
import { SceneComponent } from './scene/scene.component';
import { HudComponent } from './hud/hud.component';
import { LoginComponent } from './auth/login.component';
import { VitiStore } from './core/store';
import { AuthService } from './core/auth.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [SceneComponent, HudComponent, LoginComponent],
  template: `
    <main class="vitisense-viewport">
      <app-scene></app-scene>
      @if (auth.isAuthenticated()) {
        <app-hud></app-hud>
      } @else {
        <app-login></app-login>
      }
    </main>
  `,
  styles: [`
    :host {
      display: block;
      width: 100vw;
      height: 100vh;
      overflow: hidden;
      background-color: #0F1419;
    }
    .vitisense-viewport {
      width: 100vw;
      height: 100vh;
      position: relative;
      overflow: hidden;
    }
  `]
})
export class App implements OnInit, OnDestroy {
  readonly store = inject(VitiStore);
  readonly auth = inject(AuthService);

  constructor() {
    effect(() => {
      const isAuth = this.auth.isAuthenticated();
      if (!isAuth) {
        this.store.detenerPolling();
      }
    });
  }

  async ngOnInit(): Promise<void> {
    if (this.auth.isAuthenticated()) {
      const perfil = await this.auth.refreshPerfil();
      if (!perfil) return;
      await this.store.cargarTodo();
      this.store.iniciarPolling(15000);
    }
  }

  ngOnDestroy(): void {
    this.store.detenerPolling();
  }
}
