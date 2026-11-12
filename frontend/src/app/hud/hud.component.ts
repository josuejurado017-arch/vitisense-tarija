import { CommonModule } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CapaCalor, Insumo, LaborCreate, Nodo, Parcela, Vista } from '../core/models';
import { VitiStore } from '../core/store';
import { codificarTrama } from '../core/trama';
import { LEYENDAS } from '../core/layout';

@Component({
  selector: 'app-hud',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './hud.component.html',
  styleUrls: ['./hud.component.css']
})
export class HudComponent {
  readonly store = inject(VitiStore);
  readonly Math = Math;

  // Formulario de nueva labor
  nuevaLaborParcelaId = 1;
  nuevaLaborOperarioId = 1;
  nuevaLaborTipo = 'Fertirriego';
  nuevaLaborHoras = 3.5;
  nuevaLaborInsumoId: number | null = 1;
  nuevaLaborCantidad = 15.0;
  nuevaLaborNotas = '';

  // Formulario de nuevo insumo
  mostrarModalInsumo = signal(false);
  nuevoInsumoNombre = '';
  nuevoInsumoCategoria = 'Fertilizante';
  nuevoInsumoStock = 100.0;
  nuevoInsumoUnidad = 'Kg';
  nuevoInsumoMinimo = 40.0;
  nuevoInsumoCosto = 25.0;

  readonly tramaNodoSeleccionado = computed(() => {
    const n = this.store.nodoSeleccionado();
    if (!n || !n.ultimaLectura) return null;
    return codificarTrama(n, n.ultimaLectura);
  });

  readonly leyendaActual = computed(() => LEYENDAS[this.store.capa()]);

  // Cálculo de costo estimado en vivo para el formulario de labores
  readonly costoLaborEstimadoBob = computed(() => {
    const id = this.nuevaLaborInsumoId;
    const cant = this.nuevaLaborCantidad || 0;
    if (!id) return 0;
    const insumo = this.store.insumos().find(i => i.id === Number(id));
    return insumo ? cant * insumo.costoUnitarioBob : 0;
  });

  readonly insumoSeleccionadoStock = computed(() => {
    const id = this.nuevaLaborInsumoId;
    if (!id) return null;
    return this.store.insumos().find(i => i.id === Number(id)) ?? null;
  });

  cambiarCapa(capa: CapaCalor): void {
    this.store.capa.set(capa);
  }

  alternarVista(vista: Vista): void {
    this.store.alternarVista(vista);
  }

  centrarVistaGeneral(): void {
    this.store.vistaGeneral();
  }

  cerrarModalNodo(): void {
    this.store.cerrarSeleccion();
  }

  async simularCiclo(): Promise<void> {
    await this.store.simularCiclo();
  }

  async dispararIncendio(codigo: string): Promise<void> {
    await this.store.probarAlertaPerimetral(codigo);
  }

  async registrarLabor(): Promise<void> {
    const dto: LaborCreate = {
      parcelaId: Number(this.nuevaLaborParcelaId),
      operarioId: Number(this.nuevaLaborOperarioId),
      tipoLabor: this.nuevaLaborTipo,
      horas: Number(this.nuevaLaborHoras),
      insumoId: this.nuevaLaborInsumoId ? Number(this.nuevaLaborInsumoId) : null,
      cantidadUsada: Number(this.nuevaLaborCantidad),
      notas: this.nuevaLaborNotas
    };
    const ok = await this.store.registrarLabor(dto);
    if (ok) {
      this.nuevaLaborNotas = '';
      this.nuevaLaborCantidad = 10;
    }
  }

  abrirModalInsumo(): void {
    this.nuevoInsumoNombre = '';
    this.nuevoInsumoStock = 100;
    this.nuevoInsumoMinimo = 30;
    this.nuevoInsumoCosto = 20;
    this.mostrarModalInsumo.set(true);
  }

  async guardarNuevoInsumo(): Promise<void> {
    if (!this.nuevoInsumoNombre.trim()) {
      this.store.toast('warn', 'Nombre requerido', 'Ingresa el nombre del insumo agrícola.');
      return;
    }
    const ok = await this.store.guardarInsumo({
      nombre: this.nuevoInsumoNombre.trim(),
      categoria: this.nuevoInsumoCategoria,
      stockActual: Number(this.nuevoInsumoStock),
      unidad: this.nuevoInsumoUnidad,
      stockMinimo: Number(this.nuevoInsumoMinimo),
      costoUnitarioBob: Number(this.nuevoInsumoCosto)
    });
    if (ok) {
      this.mostrarModalInsumo.set(false);
    }
  }

  formatearFecha(utc: string): string {
    if (!utc) return '';
    try {
      const d = new Date(utc);
      return d.toLocaleTimeString('es-BO', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
    } catch {
      return utc;
    }
  }
}
