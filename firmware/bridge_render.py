#!/usr/bin/env python3
"""
VitiSense Tarija - Puente de hardware a produccion (Render).

Lee la ultima lectura del nodo fisico expuesta en la red local y la reenvia a
POST /api/telemetria/nodo-live cada vez que cambia su `fecha_hora`.

Requisitos: Python 3.8+ y `requests` (pip install requests).

Uso:
    python bridge_render.py
    python bridge_render.py --origen http://172.16.3.77:8000/api/historial?n=1 --intervalo 3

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
import time
from datetime import datetime

import requests

ORIGEN_POR_DEFECTO = "http://172.16.3.77:8000/api/historial?n=1"
DESTINO_POR_DEFECTO = "https://vitisense-api.onrender.com/api/telemetria/nodo-live"
CAMPOS = ("nodo_id", "finca", "temperatura_aire", "humedad_aire", "humedad_suelo", "suelo_raw", "fecha_hora")
CLAVES_LISTA = ("historial", "datos", "data", "lecturas", "items", "resultados", "results")


def log(mensaje):
    print(f"[{datetime.now():%H:%M:%S}] {mensaje}", flush=True)


def extraer_ultima_lectura(cuerpo):
    """Acepta una lista, un objeto con la lista dentro o un objeto lectura; devuelve la mas reciente."""
    registros = cuerpo
    if isinstance(cuerpo, dict):
        registros = next((cuerpo[k] for k in CLAVES_LISTA if isinstance(cuerpo.get(k), list)), [cuerpo])
    if not isinstance(registros, list):
        return None
    registros = [r for r in registros if isinstance(r, dict) and r.get("fecha_hora")]
    if not registros:
        return None
    return max(registros, key=lambda r: str(r["fecha_hora"]))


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
    parser.add_argument("--intervalo", type=float, default=3.0, help="segundos entre lecturas (por defecto 3)")
    args = parser.parse_args()

    cabeceras = {"Content-Type": "application/json"}
    clave = os.getenv("GATEWAY_API_KEY", "").strip()
    if clave:
        cabeceras["X-Gateway-ApiKey"] = clave

    log(f"Origen : {args.origen}")
    log(f"Destino: {args.destino}")
    log(f"Clave X-Gateway-ApiKey: {'configurada' if clave else 'no configurada'}")

    sesion = requests.Session()
    ultima_enviada = None

    while True:
        inicio = time.monotonic()
        try:
            r = sesion.get(args.origen, timeout=5)
            r.raise_for_status()
            lectura = extraer_ultima_lectura(r.json())
            if lectura is None:
                log("Origen sin lecturas con fecha_hora; reintentando.")
            elif str(lectura["fecha_hora"]) != ultima_enviada:
                payload = construir_payload(lectura, args.nodo, args.finca)
                # Timeout amplio: el plan gratuito de Render puede tardar ~1 min en despertar
                resp = sesion.post(args.destino, json=payload, headers=cabeceras, timeout=90)
                log(f"POST {payload['nodo_id']} {payload['fecha_hora']} -> HTTP {resp.status_code} | {resumir_respuesta(resp)}")
                # 2xx se da por enviado. 4xx definitivos (datos o clave invalidos) tampoco se reintentan
                # para no saturar el servidor; 5xx, 408 y 429 se reintentan en el siguiente ciclo.
                if resp.status_code < 500 and resp.status_code not in (408, 429):
                    ultima_enviada = str(lectura["fecha_hora"])
        except requests.exceptions.RequestException as error:
            log(f"Error de red: {error.__class__.__name__}: {error}")
        except ValueError as error:
            log(f"Respuesta del origen no es JSON valido: {error}")

        time.sleep(max(0.0, args.intervalo - (time.monotonic() - inicio)))


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        log("Puente detenido por el usuario.")
        sys.exit(0)
