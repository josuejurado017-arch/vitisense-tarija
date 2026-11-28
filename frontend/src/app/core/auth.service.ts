import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { LoginRequest, LoginResponse, RolUsuario, UsuarioSistema } from './models';
import { API_BASE } from './api-base';

const TOKEN_KEY = 'vitisense_jwt_token';
const USER_KEY = 'vitisense_user_data';

export interface DemoUserOption {
  rol: RolUsuario;
  email: string;
  nombre: string;
  badgeEs: string;
  badgeEn: string;
  color: string;
  descEs: string;
  descEn: string;
}

export const DEMO_USERS: DemoUserOption[] = [
  {
    rol: 'OperarioCampo',
    email: 'campo@vitisense.bo',
    nombre: 'Ramiro Farfan',
    badgeEs: 'OPERARIO CAMPO',
    badgeEn: 'FIELD WORKER',
    color: '#94A3B8',
    descEs: 'Trabajador de vinedo: ordenes asignadas en 2 toques (sin costos ni hardware)',
    descEn: 'Vineyard worker: assigned work orders in 2 taps (no costs or hardware)',
  },
  {
    rol: 'AdminEnologoBodega',
    email: 'bodega@vitisense.bo',
    nombre: 'Ing. Marcelo Barrenechea',
    badgeEs: 'ADMIN / ENOLOGO BODEGA',
    badgeEn: 'WINERY ADMIN / ENOLOGIST',
    color: '#10B981',
    descEs:
      'Bodegas Kohlberg — Finca Santa Ana (ENOL-TJ-402): cuarteles, IA, Brix, operarios y soporte',
    descEn:
      'Bodegas Kohlberg — Santa Ana Estate (ENOL-TJ-402): blocks, AI sign-off, Brix, staff & support',
  },
  {
    rol: 'SoporteIoTVitiSense',
    email: 'soporte@vitisense.bo',
    nombre: 'Edgar, Cesar y Alejandro',
    badgeEs: 'SOPORTE IOT VITISENSE',
    badgeEn: 'VITISENSE IOT SUPPORT',
    color: '#D97706',
    descEs: 'Proveedor Tecnico: Gateways/IPs, ApiKeys, nodos ESP32, buffer SD y tickets',
    descEn: 'Tech Provider: Gateways/IPs, ApiKeys, ESP32 nodes, SD buffer & support tickets',
  },
];

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  readonly token = signal<string | null>(this.readInitialToken());
  readonly currentUser = signal<UsuarioSistema | null>(this.readInitialUser());

  readonly isAuthenticated = computed(() => !!this.token() && !!this.currentUser());
  readonly isOperario = computed(() => this.currentUser()?.rol === 'OperarioCampo');
  readonly isBodega = computed(() => this.currentUser()?.rol === 'AdminEnologoBodega');
  readonly isSoporte = computed(() => this.currentUser()?.rol === 'SoporteIoTVitiSense');

  // Matriz comercial B2B estricta
  readonly canViewCosts = computed(() => this.isBodega() || this.isSoporte());
  readonly canViewRawHex = computed(() => this.isSoporte());
  readonly canAccessInfra = computed(() => this.isSoporte());
  readonly canSimulate = computed(() => this.isSoporte());
  readonly canManageInfra = computed(() => this.isSoporte());
  readonly canResolveSupport = computed(() => this.isSoporte());
  readonly canReportSupport = computed(() => this.isBodega() || this.isSoporte());
  readonly canApproveIa = computed(() => this.isBodega() || this.isSoporte());
  readonly canAssignOrders = computed(() => this.isBodega() || this.isSoporte());
  readonly canManageInsumos = computed(() => this.isBodega() || this.isSoporte());
  readonly canAttendAlerts = computed(() => this.isBodega() || this.isSoporte());
  readonly canRegisterLabor = computed(
    () => this.isOperario() || this.isBodega() || this.isSoporte(),
  );

  constructor() {
    // La validacion contra /api/auth/perfil se ejecuta en App.ngOnInit()
    // para evitar dependencia circular DI con authInterceptor durante la construccion.
  }

  async login(credenciales: LoginRequest): Promise<LoginResponse> {
    const res = await firstValueFrom(
      this.http.post<LoginResponse>(`${API_BASE}/auth/login`, credenciales),
    );

    this.token.set(res.token);
    this.currentUser.set(res.usuario);

    try {
      localStorage.setItem(TOKEN_KEY, res.token);
      localStorage.setItem(USER_KEY, JSON.stringify(res.usuario));
    } catch {
      // ignore storage restrictions
    }

    return res;
  }

  async quickLogin(rol: RolUsuario): Promise<LoginResponse> {
    const demo = DEMO_USERS.find((u) => u.rol === rol);
    if (!demo) {
      throw new Error(`Rol desconocido: ${rol}`);
    }

    return this.login({
      email: demo.email,
      password: 'Tarija2026!',
    });
  }

  async refreshPerfil(): Promise<UsuarioSistema | null> {
    try {
      const usuario = await firstValueFrom(this.http.get<UsuarioSistema>(`${API_BASE}/auth/perfil`));
      this.currentUser.set(usuario);
      try {
        localStorage.setItem(USER_KEY, JSON.stringify(usuario));
      } catch {
        // ignore
      }
      return usuario;
    } catch {
      this.logout();
      return null;
    }
  }

  logout(): void {
    this.token.set(null);
    this.currentUser.set(null);
    try {
      localStorage.removeItem(TOKEN_KEY);
      localStorage.removeItem(USER_KEY);
    } catch {
      // ignore
    }
  }

  private readInitialToken(): string | null {
    try {
      const token = localStorage.getItem(TOKEN_KEY);
      if (!token) return null;
      const parts = token.split('.');
      if (parts.length !== 3) {
        localStorage.removeItem(TOKEN_KEY);
        localStorage.removeItem(USER_KEY);
        return null;
      }
      const payload = JSON.parse(atob(parts[1].replace(/-/g, '+').replace(/_/g, '/')));
      if (typeof payload.exp === 'number' && payload.exp * 1000 <= Date.now() + 30_000) {
        localStorage.removeItem(TOKEN_KEY);
        localStorage.removeItem(USER_KEY);
        return null;
      }
      return token;
    } catch {
      return null;
    }
  }

  private readInitialUser(): UsuarioSistema | null {
    try {
      const raw = localStorage.getItem(USER_KEY);
      if (!raw) return null;
      const u = JSON.parse(raw) as UsuarioSistema;
      // Invalidar sesion cacheada si pertenecia al esquema antiguo de 4 roles
      if (
        u.rol !== 'OperarioCampo' &&
        u.rol !== 'AdminEnologoBodega' &&
        u.rol !== 'SoporteIoTVitiSense'
      ) {
        localStorage.removeItem(TOKEN_KEY);
        localStorage.removeItem(USER_KEY);
        return null;
      }
      return u;
    } catch {
      return null;
    }
  }
}
