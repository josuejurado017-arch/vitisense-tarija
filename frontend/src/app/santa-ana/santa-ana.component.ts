import { ChangeDetectorRef, Component, Input, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { API_BASE } from '../core/api-base';
import { AuthService } from '../core/auth.service';
import { CampoEstado } from '../core/models';

interface Parcela { id: number; nombre: string; variedadUva: string }
interface Agua { id: number; parcelaId: number; parcela: string; nombre: string; tipo: string; unidad: string; valor: number|null; fechaUtc: string|null; origen: string; estado: string; volumenLitros: number|null; capacidadLitros: number|null; historial: {valor:number; fechaUtc:string; origen:string}[] }
interface Cargo { id:number; nombre:string; activo:boolean }
interface Operario { id:number; nombre:string; ci:string; cargo:string; fincaId:number; parcelaId:number|null; parcelaIds:number[]; cuenta:string|null; telefono:string|null; activo:boolean; telegram:string }
interface Destino { id:number; loteId:number; codigo:string; destino:string; variedad:string; campania:string; cantidadKg:number }
interface Perfil { id:number; destino:string; variedad:string; campania:string; version:number; aprobadorId:number|null; reglasJson:string }
interface Regla {parametro:string; unidad:string; metodo:string; min:number|null; max:number|null; esperado:string|null; vigenciaHoras:number; frecuenciaHoras:number; critico:boolean; referencia:string}
@Component({ selector:'app-santa-ana', standalone:true, imports:[CommonModule,FormsModule], templateUrl:'./santa-ana.component.html', styleUrl:'./santa-ana.component.css', host:{'[class.embedded-water]':'soloAgua || soloCalidad'}, styles:[`:host(.embedded-water){height:auto;overflow:visible;background:transparent}:host(.embedded-water) main{padding:0 0 24px}`] })
export class SantaAnaComponent implements OnInit {
  @Input() soloAgua = false;
  @Input() soloCalidad = false;
  private http = inject(HttpClient);
  private cdr = inject(ChangeDetectorRef);
  readonly auth = inject(AuthService);
  get admin() { return this.auth.canManageInsumos(); }
  get enologo() { return this.auth.currentUser()?.rol === 'AdminEnologoBodega'; }
  tab = 'trabajo'; mensaje = ''; error = ''; ocupado = false; dias = 7;
  ordenes:{id:number;parcelaId:number;tipoLabor:string;descripcionTarea:string;estado:string}[]=[];
  resumen:{incidencias:{id:number;parcelaId:number;codigo:string;descripcion:string;estado:string}[];insumos:{id:number;nombre:string;unidad:string}[]; trabajos:{id:number;parcelaId:number;actividad:string;resultado:string;verificacion:string}[]}={incidencias:[],insumos:[],trabajos:[]};
  tareaId=0; hecho=''; resultado=''; materiales:{insumoId:number;cantidad:string;unidad:string}[]=[]; trabajoKey=crypto.randomUUID();
  reporte={parcelaId:0,categoria:'Fuga',descripcion:'',prioridad:'Normal',operarioId:null as number|null}; reporteKey=crypto.randomUUID(); archivo:File|null=null;
  contexto: { finca:{id:number; nombre:string; codigo:string}|null; parcelas:Parcela[]; lotes:{id:number; codigoLote:string; parcelaId:number}[]; diagnostico:string; lluvia:string } = {finca:null,parcelas:[],lotes:[],diagnostico:'',lluvia:''};
  agua:Agua[]=[]; cargos:Cargo[]=[]; equipo:Operario[]=[];
  calidad:{destinos:Destino[]; perfiles:Perfil[]; evaluaciones:{id:number;destinoId:number;resultado:string;fechaUtc:string;perfilSnapshot:string;detalleJson:string}[];aviso:string}={destinos:[],perfiles:[],evaluaciones:[],aviso:''};
  punto={parcelaId:0,nodoId:null as number|null,nombre:'',tipo:'Nivel',unidad:'m',bajo:null as number|null,critico:null as number|null,vigenciaMin:120,capacidadLitros:null as number|null,areaM2:null as number|null,metodoVolumen:null as string|null};
  puntoId=0; registroId=0; lectura={valor:null as number|null, metodo:'', demo:false};
  busqueda=''; nuevoCargo=''; cargoDescripcion=''; invitacion='';
  telegram:CampoEstado|null=null;
  etiquetaTelegram(): string {return ({DesactivadoConfiguracion:'Falta configuración: Telegram desactivado',FaltaToken:'Falta configuración: token del bot',CredencialesRechazadas:'Credencial inválida',ErrorConexion:'Error de conexión',Detenido:'Receptor detenido',Conectado:'Conectado y recibiendo mensajes',Simulado:'Simulado: sin Telegram real',ConflictoWebhook:'Conflicto con webhook externo',ConflictoReceptor:'Otro receptor activo',Iniciando:'Comprobando conexión',ErrorConfiguracion:'Revisar configuración',EsperandoWebhook:'Entrega webhook pendiente de comprobar'} as Record<string,string>)[this.telegram?.estado??'']??'Comprobando estado';}
  persona={id:0,nombre:'',ci:'',cargo:'',telefono:'',email:'',password:'',parcelaIds:[] as number[]};
  loteId=0; produccion={cantidadKg:null as number|null,evidencia:''};
  sublote={codigo:'',destino:'Mesa',variedad:'',campania:'',cantidadKg:null as number|null};
  perfil={destino:'Mesa',variedad:'',campania:'',reglas:[] as Regla[]};
  controlDestino=0; control={parametro:'',valor:null as number|null,texto:null as string|null,unidad:'',metodo:'',evidencia:''}; perfilId=0;
  get cargosFiltrados() { return this.cargos.filter(c=>c.activo && c.nombre.toLocaleLowerCase().includes(this.busqueda.toLocaleLowerCase())); }
  private get<T>(path:string) { return firstValueFrom(this.http.get<T>(`${API_BASE}${path}`)); }
  private send<T>(path:string, body:unknown={}, method='POST') { return firstValueFrom(this.http.request<T>(method,`${API_BASE}${path}`,{body})); }
  async ngOnInit() {
    if(this.soloAgua) this.tab='agua';
    else if(this.soloCalidad) this.tab='calidad';
    await this.cargar();
  }
  async cargar() {
    this.error='';
    try {
      this.contexto=await this.get('/santa-ana/contexto');
      if(this.soloAgua) {
        this.agua=await this.get<Agua[]>(`/santa-ana/agua?dias=${this.dias}`);
        return;
      }
      if(this.soloCalidad) {
        this.calidad=await this.get<typeof this.calidad>('/santa-ana/calidad');
        return;
      }
      [this.agua,this.calidad,this.cargos]=await Promise.all([this.get<Agua[]>(`/santa-ana/agua?dias=${this.dias}`),this.get<typeof this.calidad>('/santa-ana/calidad'),this.get<Cargo[]>('/santa-ana/cargos?todos=true')]);
      const ids=this.contexto.parcelas.map(p=>p.id);
      this.ordenes=(await this.get<typeof this.ordenes>('/ordenes')).filter(o=>ids.includes(o.parcelaId));
      this.resumen=await this.get('/campo/resumen');
      this.resumen.incidencias=this.resumen.incidencias.filter(i=>ids.includes(i.parcelaId));
      this.resumen.trabajos=this.resumen.trabajos.filter(w=>ids.includes(w.parcelaId));
      if(this.admin) {
        this.equipo=(await this.get<Operario[]>('/campo/admin/operarios')).filter(o=>o.fincaId===this.contexto.finca?.id);
        this.telegram=await this.get<CampoEstado>('/campo/admin/estado');
      }
    } catch(e) { this.fallo(e); } finally { this.cdr.markForCheck(); }
  }
  private fallo(e:unknown) { this.error=(e as {error?:{mensaje?:string}})?.error?.mensaje ?? 'No se pudo completar. Consulta al encargado. Puede faltar aplicar la migración autorizada.'; }
  async accion(fn:()=>Promise<unknown>, texto='Guardado correctamente') {
    if(this.ocupado) return; this.ocupado=true; this.error=''; this.mensaje='';
    try { await fn(); this.mensaje=texto; await this.cargar(); } catch(e) { this.fallo(e); } finally { this.ocupado=false; this.cdr.markForCheck(); }
  }
  tipoCambio() { this.punto.unidad=({Humedad:'%',Nivel:'m',Precipitacion:'mm',CaudalDrenaje:'L/h',VolumenDrenaje:'L',AguaAportada:'L'} as Record<string,string>)[this.punto.tipo]; }
  guardarPunto() { return this.accion(()=>this.send(`/santa-ana/agua/puntos${this.puntoId?'/'+this.puntoId:''}`,this.punto,this.puntoId?'PUT':'POST')); }
  async guardarLectura() {
    const p=this.agua.find(p=>p.id===Number(this.registroId)); if(!p || this.lectura.valor===null) {this.error='Selecciona un punto e indica el valor.';return;}
    if(!confirm(`Registrar ${this.lectura.valor} ${p.unidad} en ${p.nombre}. Origen: ${this.lectura.demo?'Simulada':'Manual'}. ¿Confirmas?`)) return;
    await this.accion(()=>this.send(`/santa-ana/agua/puntos/${p.id}/lecturas`,{...this.lectura,unidad:p.unidad,idempotencia:crypto.randomUUID(),fechaUtc:new Date().toISOString()}));
  }
  agregarCargo() { return this.accion(()=>this.send('/santa-ana/cargos',{nombre:this.nuevoCargo,descripcion:this.cargoDescripcion})); }
  estadoCargo(c:Cargo) { return this.accion(()=>this.send(`/santa-ana/cargos/${c.id}/estado`,{activo:!c.activo},'PUT')); }
  editar(o:Operario) { this.persona={id:o.id,nombre:o.nombre,ci:o.ci,cargo:o.cargo,telefono:o.telefono??'',email:o.cuenta??'',password:'',parcelaIds:o.parcelaIds.length?o.parcelaIds:o.parcelaId?[o.parcelaId]:[]}; }
  alternar(id:number) { this.persona.parcelaIds=this.persona.parcelaIds.includes(id)?this.persona.parcelaIds.filter(p=>p!==id):[...this.persona.parcelaIds,id]; }
  guardarPersona() { return this.accion(async()=>{
    const p=this.persona;
    if(!p.parcelaIds.length) throw {error:{mensaje:'Asigna al menos una parcela.'}};
    const result=await this.send<{id:number}>(`/operarios${p.id?'/'+p.id:''}`,{...p,fincaId:this.contexto.finca?.id,parcelaId:p.parcelaIds[0],crearCuenta:!!p.email},p.id?'PUT':'POST');
    p.id=result.id;
  }); }
  vincular(o:Operario) { return this.accion(async()=>{ const i=await this.send<{enlace:string}>(`/campo/admin/operarios/${o.id}/invitacion`);this.invitacion=i.enlace; },'Invitación creada. Entrega el enlace personalmente; vence y sirve una vez.'); }
  revocar(o:Operario) { return this.accion(()=>this.send(`/campo/admin/operarios/${o.id}/revocar`)); }
  estado(o:Operario) { return this.accion(()=>this.send(`/campo/admin/operarios/${o.id}/estado`,{activo:!o.activo},'PUT')); }
  prueba(o:Operario) { return this.accion(()=>this.send(`/campo/admin/operarios/${o.id}/prueba`),'Prueba en cola; aún no implica recepción.'); }
  declarar() { return this.accion(()=>this.send(`/santa-ana/calidad/lotes/${this.loteId}/produccion`,this.produccion)); }
  dividir() { return this.accion(()=>this.send(`/santa-ana/calidad/lotes/${this.loteId}/destinos`,this.sublote)); }
  regla() { this.perfil.reglas.push({parametro:'',unidad:'',metodo:'',min:null,max:null,esperado:null,vigenciaHoras:24,frecuenciaHoras:24,critico:false,referencia:''}); }
  crearPerfil() { return this.accion(()=>this.send('/santa-ana/calidad/perfiles',this.perfil),'Versión guardada pendiente de aprobación enológica.'); }
  aprobar(p:Perfil) { return this.accion(()=>this.send(`/santa-ana/calidad/perfiles/${p.id}/aprobar`)); }
  registrarControl() { return this.accion(()=>this.send(`/santa-ana/calidad/destinos/${this.controlDestino}/controles`,{...this.control,fechaUtc:new Date().toISOString()})); }
  evaluar() { return this.accion(()=>this.send(`/santa-ana/calidad/destinos/${this.controlDestino}/evaluar/${this.perfilId}`),'Evaluación registrada. Consulta su resultado; no implica conformidad.'); }
  empezar(id:number) { return this.accion(()=>this.send(`/campo/ordenes/${id}/empezar`),'Trabajo empezado.'); }
  elegirTarea(id:number) {this.tareaId=id;this.hecho='';this.resultado='';this.materiales=[];this.trabajoKey=crypto.randomUUID();}
  material() {this.materiales.push({insumoId:0,cantidad:'',unidad:''});}
  unidad(m:{insumoId:number;unidad:string}) {m.unidad=this.resumen.insumos.find(i=>i.id===Number(m.insumoId))?.unidad??'';}
  cancelar() {this.tareaId=0;this.materiales=[];this.mensaje='Cancelado. No se modificó el inventario.';}
  terminar() {
    if(!confirm(`Trabajo: ${this.hecho}\nResultado: ${this.resultado}\nMateriales: ${this.materiales.map(m=>`${this.resumen.insumos.find(i=>i.id===m.insumoId)?.nombre}: ${m.cantidad} ${m.unidad}`).join(', ')||'Ninguno'}\n¿Confirmas el trabajo realizado y estos consumos?`)) return;
    return this.accion(async()=>{await this.send('/campo/trabajos',{idempotencia:this.trabajoKey,ordenId:this.tareaId,actividad:'Trabajo asignado',observaciones:this.hecho,resultado:this.resultado,horas:1,materiales:this.materiales});this.tareaId=0;this.trabajoKey=crypto.randomUUID();});
  }
  foto(e:Event) {this.archivo=(e.target as HTMLInputElement).files?.[0]??null;}
  reportar() {return this.accion(async()=>{
    const r=await this.send<{id:number}>('/campo/incidencias',{...this.reporte,idempotencia:this.reporteKey});
    if(this.archivo) {const form=new FormData();form.append('archivo',this.archivo);form.append('incidenciaId',String(r.id));await this.send('/campo/adjuntos',form);}
    this.reporteKey=crypto.randomUUID();this.reporte.descripcion='';this.archivo=null;
  });}
}
