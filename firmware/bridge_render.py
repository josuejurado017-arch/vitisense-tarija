#!/usr/bin/env python3
"""
VitiSense Tarija - Puente de hardware a produccion (Render).

Lee el historial reciente de los nodos fisicos expuesto en la red local y reenvia a
POST /api/telemetria/nodo-live cada lectura nueva de cada nodo (clave nodo + fecha_hora),
en orden cronologico. Acepta los nombres del historial local (nodo, temp_aire, hum_aire,
suelo_pct, suelo_raw) y los nombres oficiales del endpoint.

Requisitos: Python 3.8+ y `requests` (pip install requests).

Uso:
    python bridge_render.py
    python bridge_render.py --origen http://172.16.3.77:8000/api/historial?n=20 --intervalo 2

Variables de entorno opcionales (los argumentos tienen prioridad):
    VITISENSE_ORIGEN_URL   URL del historial local del nodo
    VITISENSE_DESTINO_URL  Endpoint de produccion
    VITISENSE_NODO_ID      Codigo del nodo si la lectura no lo trae (por defecto V-01)
    VITISENSE_FINCA        Finca si la lectura no la trae (por defecto Santa Ana)
    GATEWAY_API_KEY        Si esta definida se envia en el header X-Gateway-ApiKey
"""
import argparse
import json
import os
import sys
import threading
import time
from collections import deque
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime

import requests

ORIGEN_POR_DEFECTO = "http://172.16.3.77:8000/api/historial?n=20"
DESTINO_POR_DEFECTO = "https://vitisense-api.onrender.com/api/telemetria/nodo-live"
CAMPOS = ("nodo_id", "finca", "temperatura_aire", "humedad_aire", "humedad_suelo", "suelo_raw", "fecha_hora")
# Nombre en el historial local del nodo -> nombre oficial del endpoint
ALIAS = {"nodo": "nodo_id", "temp_aire": "temperatura_aire", "hum_aire": "humedad_aire", "suelo_pct": "humedad_suelo"}
MAX_PENDIENTES_POR_NODO = 5  # ante atraso se envian solo las mas recientes (las que usa el promedio movil)
CLAVES_LISTA = ("historial", "datos", "data", "lecturas", "items", "resultados", "results")


def log(mensaje):
    print(f"[{datetime.now():%H:%M:%S}] {mensaje}", flush=True)


def extraer_lecturas(cuerpo):
    """Acepta una lista, un objeto con la lista dentro o un objeto lectura; devuelve lecturas con fecha_hora."""
    registros = cuerpo
    if isinstance(cuerpo, dict):
        registros = next((cuerpo[k] for k in CLAVES_LISTA if isinstance(cuerpo.get(k), list)), [cuerpo])
    if not isinstance(registros, list):
        return []
    lecturas = []
    for r in registros:
        if not isinstance(r, dict):
            continue
        normal = {ALIAS.get(k, k): v for k, v in r.items()}
        if normal.get("fecha_hora"):
            lecturas.append(normal)
    return lecturas


def construir_payload(lectura, nodo_por_defecto, finca_por_defecto):
    payload = {campo: lectura.get(campo) for campo in CAMPOS if lectura.get(campo) is not None}
    payload.setdefault("nodo_id", nodo_por_defecto)
    payload.setdefault("finca", finca_por_defecto)
    return payload


def resumir_respuesta(respuesta):
    try:
        datos = respuesta.json()
    except ValueError:
        return respuesta.text[:160]
    if datos.get("duplicado"):
        return "duplicado omitido"
    if "humedadSueloSuavizadaPct" in datos:
        alertas = ", ".join(datos.get("alertasDisparadas") or []) or "sin alertas"
        texto = (f"suelo {datos.get('humedadSueloCrudaPct')}% -> suavizado {datos['humedadSueloSuavizadaPct']}% | "
                 f"Mildiu {datos.get('riesgoMildiuPct')}% ({datos.get('nivelRiesgoMildiu')}) | {alertas}")
        return texto + (f" | AVISO: {datos['aviso']}" if datos.get("aviso") else "")
    return datos.get("mensaje", json.dumps(datos)[:160])


def main():
    parser = argparse.ArgumentParser(description="Puente VitiSense: nodo local -> Render")
    parser.add_argument("--origen", default=os.getenv("VITISENSE_ORIGEN_URL", ORIGEN_POR_DEFECTO))
    parser.add_argument("--destino", default=os.getenv("VITISENSE_DESTINO_URL", DESTINO_POR_DEFECTO))
    parser.add_argument("--nodo", default=os.getenv("VITISENSE_NODO_ID", "V-01"))
    parser.add_argument("--finca", default=os.getenv("VITISENSE_FINCA", "Santa Ana"))
    parser.add_argument("--intervalo", type=float, default=2.0, help="segundos entre consultas al origen (por defecto 2)")
    args = parser.parse_args()

    cabeceras = {"Content-Type": "application/json"}
    clave = os.getenv("GATEWAY_API_KEY", "").strip()
    if clave:
        cabeceras["X-Gateway-ApiKey"] = clave

    log(f"Origen : {args.origen}")
    log(f"Destino: {args.destino}")
    log(f"Clave X-Gateway-ApiKey: {'configurada' if clave else 'no configurada'}")

    sesion_origen = requests.Session()
    sesiones = {}                        # una sesion HTTP por nodo (cada nodo envia en su propio hilo)
    ultima_por_nodo = {}                 # nodo -> fecha_hora mas reciente enviada
    enviadas = deque(maxlen=2000)        # claves (nodo, fecha_hora) ya procesadas
    enviadas_set = set()
    candado = threading.Lock()
    pool = ThreadPoolExecutor(max_workers=8)

    def marcar(clave):
        with candado:
            if len(enviadas) == enviadas.maxlen:
                enviadas_set.discard(enviadas[0])
            enviadas.append(clave)
            enviadas_set.add(clave)
            ultima_por_nodo[clave[0]] = max(clave[1], ultima_por_nodo.get(clave[0], ""))

    def enviar_nodo(nodo, cola):
        """Envia en orden cronologico las lecturas de un nodo; se detiene ante 5xx para reintentar."""
        sesion = sesiones.setdefault(nodo, requests.Session())
        for clave, payload in cola:
            try:
                # Timeout amplio: el plan gratuito de Render puede tardar ~1 min en despertar
                resp = sesion.post(args.destino, json=payload, headers=cabeceras, timeout=90)
            except requests.exceptions.RequestException as error:
                log(f"Error de red enviando {nodo}: {error.__class__.__name__}: {error}")
                return
            log(f"POST {clave[0]} {clave[1]} -> HTTP {resp.status_code} | {resumir_respuesta(resp)}")
            if resp.status_code >= 500 or resp.status_code in (408, 429):
                return  # se reintenta en el siguiente ciclo, sin perder el orden
            # 2xx y 4xx definitivos (datos o clave invalidos) no se reintentan
            marcar(clave)

    while True:
        inicio = time.monotonic()
        try:
            r = sesion_origen.get(args.origen, timeout=5)
            r.raise_for_status()
            lecturas = extraer_lecturas(r.json())
            if not lecturas:
                log("Origen sin lecturas con fecha_hora; reintentando.")
            por_nodo = {}
            with candado:
                for lectura in lecturas:
                    payload = construir_payload(lectura, args.nodo, args.finca)
                    clave = (str(payload["nodo_id"]), str(payload["fecha_hora"]))
                    if clave in enviadas_set or clave[1] < ultima_por_nodo.get(clave[0], ""):
                        continue
                    por_nodo.setdefault(clave[0], []).append((clave, payload))
            tareas = []
            for nodo, cola in por_nodo.items():
                cola.sort(key=lambda x: x[0][1])  # orden cronologico para el promedio movil del servidor
                if len(cola) > MAX_PENDIENTES_POR_NODO:
                    omitidas = cola[:-MAX_PENDIENTES_POR_NODO]
                    log(f"{nodo}: atraso de {len(cola)} lecturas, se envian las {MAX_PENDIENTES_POR_NODO} mas recientes")
                    for clave, _ in omitidas:
                        marcar(clave)
                    cola = cola[-MAX_PENDIENTES_POR_NODO:]
                tareas.append(pool.submit(enviar_nodo, nodo, cola))
            for t in tareas:
                t.result()
        except requests.exceptions.RequestException as error:
            log(f"Error de red leyendo el origen: {error.__class__.__name__}: {error}")
        except ValueError as error:
            log(f"Respuesta del origen no es JSON valido: {error}")

        time.sleep(max(0.0, args.intervalo - (time.monotonic() - inicio)))


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        log("Puente detenido por el usuario.")
        sys.exit(0)
