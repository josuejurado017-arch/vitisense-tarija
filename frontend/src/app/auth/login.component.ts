import { CommonModule } from '@angular/common';
import { Component, EventEmitter, Output, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService, DEMO_USERS } from '../core/auth.service';
import { I18nService } from '../core/i18n.service';
import { RolUsuario } from '../core/models';
import { VitiStore } from '../core/store';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="login-overlay">
      <div class="login-card">
        <!-- Encabezado Industrial -->
        <header class="card-header">
          <div class="emblem-core" aria-hidden="true">
            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
              <circle cx="12" cy="12" r="2.5"></circle>
              <path d="M12 2v5"></path>
              <path d="M12 17v5"></path>
              <path d="M4.93 4.93l3.54 3.54"></path>
              <path d="M15.54 15.54l3.53 3.53"></path>
              <path d="M2 12h5"></path>
              <path d="M17 12h5"></path>
              <path d="M4.93 19.07l3.54-3.54"></path>
              <path d="M15.54 8.46l3.53-3.53"></path>
            </svg>
          </div>
          <div class="brand-info">
            <div class="brand-title">VITISENSE <span class="brand-highlight">TARIJA</span></div>
            <div class="brand-subtitle">{{ i18n.t('brand.subtitle') }}</div>
          </div>
          <div class="header-right">
            <div class="lang-switch" role="group" aria-label="Language">
              <button type="button" [class.active]="i18n.lang() === 'es'" (click)="i18n.setLang('es')">ES</button>
              <button type="button" [class.active]="i18n.lang() === 'en'" (click)="i18n.setLang('en')">EN</button>
            </div>
            <div class="security-chip">
              <span class="chip-dot"></span>
              {{ i18n.t('login.securityChip') }}
            </div>
          </div>
        </header>

        <!-- Formulario Manual -->
        <form class="login-form" (ngSubmit)="onSubmit()">
          <div class="input-group">
            <label class="input-label" for="email">{{ i18n.t('login.emailLabel') }}</label>
            <input
              id="email"
              type="email"
              name="email"
              [(ngModel)]="email"
              placeholder="operador@vitisense.bo"
              required
              autocomplete="username"
              class="tactical-input"
            />
          </div>

          <div class="input-group">
            <label class="input-label" for="password">{{ i18n.t('login.passLabel') }}</label>
            <input
              id="password"
              type="password"
              name="password"
              [(ngModel)]="password"
              placeholder="••••••••••••"
              required
              autocomplete="current-password"
              class="tactical-input"
            />
          </div>

          @if (errorMensaje()) {
            <div class="error-banner" role="alert">
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                <circle cx="12" cy="12" r="10"></circle>
                <line x1="12" y1="8" x2="12" y2="12"></line>
                <line x1="12" y1="16" x2="12.01" y2="16"></line>
              </svg>
              <span>{{ errorMensaje() }}</span>
            </div>
          }

          <button
            type="submit"
            class="submit-btn"
            [disabled]="cargando() || !email || !password"
          >
            @if (cargando()) {
              <span class="spinner"></span>
              <span>{{ i18n.t('login.verifying') }}</span>
            } @else {
              <span>{{ i18n.t('login.submit') }}</span>
              <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                <line x1="5" y1="12" x2="19" y2="12"></line>
                <polyline points="12 5 19 12 12 19"></polyline>
              </svg>
            }
          </button>
        </form>

        <!-- Divisor -->
        <div class="tactical-divider">
          <span class="line"></span>
          <span class="divider-text">{{ i18n.t('login.quickTitle') }}</span>
          <span class="line"></span>
        </div>

        <!-- Botones de Acceso Rapido por Rol -->
        <div class="quick-roles-grid">
          @for (user of demoUsers; track user.rol) {
            <button
              type="button"
              class="role-card"
              [class.active]="selectedQuickRole === user.rol"
              (click)="onQuickLogin(user.rol)"
              [disabled]="cargando()"
            >
              <div class="role-badge" [style.color]="user.color" [style.border-color]="user.color + '55'">
                <span class="role-indicator" [style.background]="user.color"></span>
                {{ i18n.lang() === 'en' ? user.badgeEn : user.badgeEs }}
              </div>
              <div class="role-name">{{ user.nombre }}</div>
              <div class="role-desc">{{ i18n.lang() === 'en' ? user.descEn : user.descEs }}</div>
            </button>
          }
        </div>

        <!-- Footer -->
        <footer class="card-footer">
          <span class="footer-meta">{{ i18n.t('login.footerMeta') }}</span>
          <span class="footer-version">v3.0-IND</span>
        </footer>
      </div>
    </div>
  `,
  styles: [`
    :host {
      display: block;
      width: 100%;
      height: 100%;
      position: absolute;
      inset: 0;
      z-index: 50;
      pointer-events: auto;
    }

    .login-overlay {
      width: 100%;
      height: 100%;
      display: flex;
      align-items: center;
      justify-content: center;
      background: rgba(15, 20, 25, 0.72);
      padding: 16px;
      overflow-y: auto;
    }

    .login-card {
      width: 100%;
      max-width: 520px;
      background: rgba(22, 29, 36, 0.94);
      backdrop-filter: blur(18px);
      -webkit-backdrop-filter: blur(18px);
      border: 1px solid #26303A;
      border-radius: 12px;
      padding: 24px;
      box-shadow: 0 24px 60px rgba(0, 0, 0, 0.55);
      color: #E8EDF2;
      font-family: 'Plus Jakarta Sans', system-ui, sans-serif;
    }

    .card-header {
      display: flex;
      align-items: center;
      gap: 12px;
      border-bottom: 1px solid #26303A;
      padding-bottom: 16px;
      margin-bottom: 18px;
      flex-wrap: wrap;
    }

    .emblem-core {
      width: 40px;
      height: 40px;
      border-radius: 8px;
      background: #1C252E;
      border: 1px solid #2D3B48;
      display: flex;
      align-items: center;
      justify-content: center;
      color: #10B981;
      flex-shrink: 0;
    }

    .brand-info {
      flex: 1;
      min-width: 160px;
    }

    .brand-title {
      font-size: 1.15rem;
      font-weight: 800;
      letter-spacing: 0.06em;
      color: #F3F6F9;
    }

    .brand-highlight {
      color: #10B981;
    }

    .brand-subtitle {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.66rem;
      color: #8E9BA8;
      letter-spacing: 0.05em;
      margin-top: 2px;
    }

    .header-right {
      display: flex;
      align-items: center;
      gap: 8px;
    }

    .lang-switch {
      display: flex;
      background: #0F1419;
      border: 1px solid #26303A;
      border-radius: 6px;
      padding: 2px;
    }

    .lang-switch button {
      background: transparent;
      border: none;
      color: #8E9BA8;
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.66rem;
      font-weight: 700;
      padding: 4px 7px;
      border-radius: 4px;
      cursor: pointer;
    }

    .lang-switch button.active {
      background: #26303A;
      color: #E8EDF2;
    }

    .security-chip {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.64rem;
      font-weight: 700;
      padding: 4px 8px;
      background: rgba(16, 185, 129, 0.1);
      border: 1px solid rgba(16, 185, 129, 0.35);
      border-radius: 5px;
      color: #10B981;
      display: flex;
      align-items: center;
      gap: 5px;
    }

    .chip-dot {
      width: 6px;
      height: 6px;
      border-radius: 50%;
      background: #10B981;
    }

    .login-form {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }

    .input-group {
      display: flex;
      flex-direction: column;
      gap: 5px;
    }

    .input-label {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.68rem;
      font-weight: 600;
      color: #8E9BA8;
      letter-spacing: 0.05em;
    }

    .tactical-input {
      width: 100%;
      background: #0F1419;
      border: 1px solid #26303A;
      border-radius: 6px;
      padding: 10px 12px;
      color: #E8EDF2;
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.84rem;
      outline: none;
      transition: border-color 0.18s ease;
    }

    .tactical-input:focus {
      border-color: #10B981;
    }

    .tactical-input::placeholder {
      color: #4E5B68;
    }

    .error-banner {
      display: flex;
      align-items: center;
      gap: 8px;
      background: rgba(220, 38, 38, 0.12);
      border: 1px solid rgba(220, 38, 38, 0.45);
      border-radius: 6px;
      padding: 9px 12px;
      color: #FCA5A5;
      font-size: 0.78rem;
      font-family: 'JetBrains Mono', monospace;
    }

    .submit-btn {
      margin-top: 4px;
      background: #10B981;
      border: 1px solid #059669;
      border-radius: 6px;
      padding: 11px 14px;
      color: #09120E;
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.78rem;
      font-weight: 800;
      letter-spacing: 0.06em;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 8px;
      transition: background 0.18s ease;
    }

    .submit-btn:hover:not(:disabled) {
      background: #059669;
      color: #F3F6F9;
    }

    .submit-btn:disabled {
      opacity: 0.5;
      cursor: not-allowed;
    }

    .spinner {
      width: 14px;
      height: 14px;
      border: 2px solid rgba(9, 18, 14, 0.25);
      border-top-color: #09120E;
      border-radius: 50%;
      animation: spin 0.8s linear infinite;
    }

    @keyframes spin {
      to { transform: rotate(360deg); }
    }

    .tactical-divider {
      display: flex;
      align-items: center;
      gap: 10px;
      margin: 18px 0 12px 0;
    }

    .tactical-divider .line {
      flex: 1;
      height: 1px;
      background: #26303A;
    }

    .divider-text {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.62rem;
      color: #8E9BA8;
      letter-spacing: 0.06em;
      font-weight: 600;
    }

    .quick-roles-grid {
      display: grid;
      grid-template-columns: 1fr;
      gap: 8px;
    }

    .role-card {
      background: #1C252E;
      border: 1px solid #26303A;
      border-radius: 8px;
      padding: 10px 11px;
      text-align: left;
      cursor: pointer;
      transition: border-color 0.18s ease, background 0.18s ease;
      display: flex;
      flex-direction: column;
      gap: 4px;
    }

    .role-card:hover:not(:disabled) {
      background: #222D38;
      border-color: #3D4E5E;
    }

    .role-card:disabled {
      opacity: 0.5;
      cursor: not-allowed;
    }

    .role-badge {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.6rem;
      font-weight: 800;
      letter-spacing: 0.05em;
      display: inline-flex;
      align-items: center;
      gap: 5px;
      padding: 2px 6px;
      border: 1px solid;
      border-radius: 4px;
      background: #0F1419;
      width: fit-content;
    }

    .role-indicator {
      width: 5px;
      height: 5px;
      border-radius: 50%;
    }

    .role-name {
      font-size: 0.78rem;
      font-weight: 700;
      color: #E8EDF2;
    }

    .role-desc {
      font-size: 0.67rem;
      color: #8E9BA8;
      line-height: 1.3;
    }

    .card-footer {
      margin-top: 16px;
      padding-top: 12px;
      border-top: 1px solid #26303A;
      display: flex;
      justify-content: space-between;
      align-items: center;
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.62rem;
      color: #6B7885;
      gap: 8px;
      flex-wrap: wrap;
    }

    .footer-version {
      color: #10B981;
      font-weight: 700;
    }

    @media (max-width: 540px) {
      .login-overlay {
        align-items: flex-start;
        padding: 12px;
      }
      .login-card {
        padding: 16px;
      }
      .quick-roles-grid {
        grid-template-columns: 1fr;
      }
      .security-chip {
        display: none;
      }
    }
  `]
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly store = inject(VitiStore);
  readonly i18n = inject(I18nService);

  @Output() loggedIn = new EventEmitter<void>();

  email = '';
  password = '';
  cargando = signal(false);
  errorMensaje = signal<string | null>(null);
  selectedQuickRole: RolUsuario | null = null;

  readonly demoUsers = DEMO_USERS;

  async onSubmit(): Promise<void> {
    if (!this.email || !this.password || this.cargando()) return;
    this.cargando.set(true);
    this.errorMensaje.set(null);

    try {
      await this.auth.login({ email: this.email, password: this.password });
      await this.store.cargarTodo();
      this.store.iniciarPolling(15000);
      this.loggedIn.emit();
    } catch (err: any) {
      const msg = err?.error?.message || err?.message || this.i18n.t('login.errorDefault');
      this.errorMensaje.set(msg);
    } finally {
      this.cargando.set(false);
    }
  }

  async onQuickLogin(rol: RolUsuario): Promise<void> {
    if (this.cargando()) return;
    this.selectedQuickRole = rol;
    this.cargando.set(true);
    this.errorMensaje.set(null);

    try {
      await this.auth.quickLogin(rol);
      await this.store.cargarTodo();
      this.store.iniciarPolling(15000);
      this.loggedIn.emit();
    } catch (err: any) {
      const msg = err?.error?.message || err?.message || this.i18n.t('login.errorDefault');
      this.errorMensaje.set(msg);
    } finally {
      this.cargando.set(false);
      this.selectedQuickRole = null;
    }
  }
}
