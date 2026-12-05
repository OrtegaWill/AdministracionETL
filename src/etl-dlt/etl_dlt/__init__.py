"""PoC: carga genérica origen -> destino con dlt, guiada por control.etl_configuracion."""
from .carga import Opciones, Resultado, cargar

__all__ = ["cargar", "Opciones", "Resultado"]
