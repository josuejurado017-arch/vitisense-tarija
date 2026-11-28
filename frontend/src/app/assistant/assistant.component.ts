import { Component, computed, effect, inject, signal } from '@angular/core';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { VitiStore } from '../core/store';
import { PrediccionParcelaIa } from '../core/models';

export const QUESTIONS = ['¿Cómo está mi parcela?', '¿Qué recomienda la IA?', '¿Por qué lo recomienda?', '¿Qué datos faltan?'] as const;

/** Respuestas guiadas: solo reproduce datos y factores del motor existente. */
export function answer(question: number, p: PrediccionParcelaIa | null): string {
  if (!p || !(p.nodosAnalizados > 0)) return 'No hay datos suficientes';
  const number = (value: number | undefined, unit: string) =>
    typeof value === 'number' && Number.isFinite(value) ? `${value} ${unit}` : 'No hay datos suficientes';
  switch (question) {
    case 0: return `Humedad: ${number(p.humedadActualPct, '%')}. Temperatura de suelo: ${number(p.temperaturaSueloC, '°C')}. Riesgo: ${p.nivelRiesgo || 'No hay datos suficientes'}. Calidad del sensor: ${p.calidadSensor || 'No hay datos suficientes'}.`;
    case 1:
      return `Propuesta de riego del análisis: ${number(p.dosisRecomendadaM3, 'm³')}; duración: ${number(p.horasRiegoRecomendadas, 'h')}. Estado: ${p.estadoAprobacion || 'No hay datos suficientes'}.${p.riegoPospuestoPorLluvia ? ' El motor indica riego pospuesto por lluvia.' : ''} Factores: ${p.explicacionFactores?.trim() || 'No hay datos suficientes'}`;
    case 2: return p.explicacionFactores?.trim() || 'No hay datos suficientes';
    default: {
      const missing = [
        ['humedad', p.humedadActualPct], ['temperatura de suelo', p.temperaturaSueloC],
        ['lluvia', p.lluviaMm], ['proyección a 24 h', p.humedadProyectada24hPct],
      ].filter(([, value]) => typeof value !== 'number' || !Number.isFinite(value)).map(([label]) => label);
      return `${missing.length ? `No hay datos suficientes: falta ${missing.join(', ')}.` : 'El análisis no informa ausencias en humedad, temperatura, lluvia y proyección a 24 h; esto no garantiza que todas las mediciones estén completas o vigentes.'} Calidad informada: ${p.calidadSensor || 'No hay datos suficientes'}.${p.anomaliaDetectada ? ' El motor detectó una anomalía.' : ''}`;
    }
  }
}

@Component({
  selector: 'app-assistant',
  standalone: true,
  templateUrl: './assistant.component.html',
  styleUrl: './assistant.component.css',
})
export class AssistantComponent {
  readonly store = inject(VitiStore);
  readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  readonly open = signal(false);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly prediction = signal<PrediccionParcelaIa | null>(null);
  readonly timestamp = signal('');
  readonly messages = signal<{ role: 'Tú' | 'Asistente'; text: string }[]>([]);
  readonly questions = QUESTIONS;
  readonly parcel = computed(() => this.store.parcelaSeleccionada() ??
    this.store.parcelas().find(p => p.id === this.store.nodoSeleccionado()?.parcelaId) ?? null);
  private requestId = 0;
  private lastQuestion = -1;

  constructor() {
    effect(onCleanup => {
      const isOpen = this.open();
      const parcelId = this.parcel()?.id;
      const fincaId = this.store.fincaActivaId();
      const allowed = this.auth.canApproveIa();
      onCleanup(() => { this.requestId++; });
      this.prediction.set(null);
      this.timestamp.set('');
      this.messages.set([]);
      this.error.set('');
      this.loading.set(false);
      this.lastQuestion = -1;
      if (isOpen && parcelId && fincaId && allowed) void this.load(parcelId, fincaId);
    });
  }

  private async load(parcelId: number, fincaId: number): Promise<void> {
    const id = ++this.requestId;
    this.loading.set(true);
    this.error.set('');
    try {
      const result = await this.api.analisisIa('es', fincaId);
      if (id !== this.requestId) return;
      this.prediction.set(result.predicciones.find(p => p.parcelaId === parcelId) ?? null);
      this.timestamp.set(result.timestampUtc);
    } catch (e) {
      if (id !== this.requestId) return;
      const status = (e as { status?: number }).status;
      this.error.set(status === 403 ? 'No tienes permiso para consultar este análisis.' : 'No se pudo consultar el análisis. Reintenta.');
    } finally {
      if (id === this.requestId) this.loading.set(false);
    }
  }

  retry(): void {
    const p = this.parcel();
    const finca = this.store.fincaActivaId();
    if (this.loading() || !p || !finca || !this.auth.canApproveIa()) return;
    void this.load(p.id, finca);
  }

  ask(index: number): void {
    if (this.loading() || this.error() || !this.parcel() || !this.auth.canApproveIa() || index === this.lastQuestion) return;
    this.lastQuestion = index;
    this.messages.update(messages => [...messages, { role: 'Tú' as const, text: this.questions[index] },
      { role: 'Asistente' as const, text: answer(index, this.prediction()) }].slice(-16));
  }

  selectParcel(event: Event): void {
    const id = Number((event.target as HTMLSelectElement).value);
    if (this.store.parcelas().some(p => p.id === id)) this.store.seleccionarParcela(id);
  }

  readonly answer = answer;
}
