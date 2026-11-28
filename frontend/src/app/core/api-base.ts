/**
 * Resuelve la URL base de la API segun el host del navegador.
 * - Despliegue hibrido: frontend en *.vercel.app consume el backend .NET 8 en Render.
 * - Cualquier otro host (monolito local o Render sirviendo /public): ruta relativa /api.
 */
const RENDER_API_BASE = 'https://vitisense-api.onrender.com/api';

function resolverApiBase(): string {
  if (typeof window === 'undefined') return '/api';
  return window.location.hostname.endsWith('.vercel.app') ? RENDER_API_BASE : '/api';
}

export const API_BASE: string = resolverApiBase();

/** Indica si una URL de peticion apunta a la API de VitiSense (relativa o remota). */
export function esUrlApi(url: string): boolean {
  return url.startsWith(API_BASE) || url.startsWith('/api');
}
