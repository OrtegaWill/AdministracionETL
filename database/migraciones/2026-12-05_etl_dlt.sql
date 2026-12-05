-- PoC de carga genérica con dlt (src/etl-dlt).
-- Will autorizó el 2026-12-05 crear objetos nuevos en la BD. Este script es idempotente.
-- Crea el esquema etl_dlt con la bitácora de cargas hechas con dlt. No modifica tablas de control.
CREATE SCHEMA IF NOT EXISTS etl_dlt;

CREATE TABLE IF NOT EXISTS etl_dlt.carga (
    id_carga          bigserial PRIMARY KEY,
    id_configuracion  bigint NOT NULL REFERENCES control.etl_configuracion (id_configuracion) ON DELETE CASCADE,
    id_ejecucion      bigint REFERENCES control.etl_ejecucion (id_ejecucion),
    clave_entidad     varchar(100) NOT NULL,
    pipeline          varchar(200) NOT NULL,
    load_id           varchar(40),                 -- identificador de la carga en dlt (_dlt_loads.load_id)
    estado            varchar(20)  NOT NULL CHECK (estado IN ('EN_PROCESO', 'OK', 'ERROR')),
    fecha_inicio      timestamp    NOT NULL DEFAULT clock_timestamp(),
    fecha_fin         timestamp,
    duracion_ms       numeric(14, 2),
    tipo_carga        varchar(20),
    disposicion       varchar(20),                 -- replace | append | merge
    tabla_destino     varchar(500),
    filas_leidas      bigint,
    filas_cargadas    bigint,
    columnas_omitidas text[],                      -- num_columnas_resta
    delta_anterior    varchar(1000),
    delta_nuevo       varchar(1000),
    etapa_error       varchar(30),                 -- CONEXION_ORIGEN, LECTURA_ORIGEN, NORMALIZACION, ESTRUCTURA, ESCRITURA_DESTINO...
    codigo_error      varchar(60),
    mensaje           text,
    diagnostico       jsonb,                       -- causa, qué hacer, SQL sugerido, error original
    advertencias      text[],
    sql_origen        text
);

CREATE INDEX IF NOT EXISTS ix_carga_configuracion ON etl_dlt.carga (id_configuracion, fecha_inicio DESC);

COMMENT ON SCHEMA etl_dlt IS 'Objetos de la PoC de carga genérica con dlt (bitácora). Autorizado por Will 2026-12-05.';
COMMENT ON TABLE etl_dlt.carga IS 'Una fila por carga de una etl_configuracion ejecutada con dlt.';
