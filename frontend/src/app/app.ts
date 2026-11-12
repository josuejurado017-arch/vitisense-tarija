import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { SceneComponent } from './scene/scene.component';
import { HudComponent } from './hud/hud.component';
import { VitiStore } from './core/store';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [SceneComponent, HudComponent],
  template: `
    <main class="vitisense-viewport">
      <app-scene></app-scene>
      <app-hud></app-hud>
    </main>
  `,
  styles: [`
    :host {
      display: block;
      width: 100vw;
      height: 100vh;
      overflow: hidden;
      background-color: #070c10;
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

  ngOnInit(): void {
    void this.store.cargarTodo();
    this.store.iniciarPolling(15000);
  }

  ngOnDestroy(): void {
    this.store.detenerPolling();
  }
}
