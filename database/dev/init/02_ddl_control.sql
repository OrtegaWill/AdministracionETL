-- ==========================================================================
-- Copia de ddl_control.sql (fuente de verdad: project files) para BD LOCAL DE DESARROLLO.
-- Unico cambio: la funcion control.fn_auditoria_modificacion() se movio antes de las tablas,
-- porque el script original crea los triggers antes que la funcion y PostgreSQL falla.
-- No se agrego ni modifico ningun otro objeto.
-- ==========================================================================
-- DROP SCHEMA "control";

CREATE SCHEMA "control" AUTHORIZATION dwdidtbdpr_owner;

-- DROP FUNCTION "control".fn_auditoria_modificacion();

CREATE OR REPLACE FUNCTION control.fn_auditoria_modificacion()
 RETURNS trigger
 LANGUAGE plpgsql
AS $function$
BEGIN
    NEW.fecha_modificacion := CURRENT_TIMESTAMP;
    NEW.usuario_modificacion := CURRENT_USER;

    RETURN NEW;
END;
$function$
;


-- DROP SEQUENCE "control".etl_bloqueo_log_id_bloqueo_seq;

CREATE SEQUENCE "control".etl_bloqueo_log_id_bloqueo_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_checkpoint_id_checkpoint_seq;

CREATE SEQUENCE "control".etl_checkpoint_id_checkpoint_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_conexion_id_conexion_seq;

CREATE SEQUENCE "control".etl_conexion_id_conexion_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_conexion_propiedad_id_propiedad_seq;

CREATE SEQUENCE "control".etl_conexion_propiedad_id_propiedad_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_configuracion_id_configuracion_seq1;

CREATE SEQUENCE "control".etl_configuracion_id_configuracion_seq1
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_configuracion_procedure_id_configuracion_procedure_seq;

CREATE SEQUENCE "control".etl_configuracion_procedure_id_configuracion_procedure_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_ejecucion_detalle_id_ejecucion_detalle_seq;

CREATE SEQUENCE "control".etl_ejecucion_detalle_id_ejecucion_detalle_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_ejecucion_id_ejecucion_seq;

CREATE SEQUENCE "control".etl_ejecucion_id_ejecucion_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_error_id_error_seq;

CREATE SEQUENCE "control".etl_error_id_error_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_notificacion_id_notificacion_seq;

CREATE SEQUENCE "control".etl_notificacion_id_notificacion_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_proceso_correo_id_proceso_correo_seq;

CREATE SEQUENCE "control".etl_proceso_correo_id_proceso_correo_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;
-- DROP SEQUENCE "control".etl_proceso_id_proceso_seq;

CREATE SEQUENCE "control".etl_proceso_id_proceso_seq
	INCREMENT BY 1
	MINVALUE 1
	MAXVALUE 9223372036854775807
	START 1
	CACHE 1
	NO CYCLE;-- "control".etl_bloqueo_log definition

-- Drop table

-- DROP TABLE "control".etl_bloqueo_log;

CREATE TABLE "control".etl_bloqueo_log (
	id_bloqueo int8 GENERATED ALWAYS AS IDENTITY( INCREMENT BY 1 MINVALUE 1 MAXVALUE 9223372036854775807 START 1 CACHE 1 NO CYCLE) NOT NULL,
	id_corrida varchar(100) NULL,
	tabla_destino varchar(255) NULL,
	operacion varchar(30) NULL,
	fecha_deteccion timestamptz DEFAULT clock_timestamp() NOT NULL,
	pid_bloqueado int4 NULL,
	pid_bloqueador int4 NULL,
	usuario_bloqueador varchar(100) NULL,
	aplicacion_bloqueadora text NULL,
	ip_bloqueador inet NULL,
	estado_bloqueador varchar(50) NULL,
	inicio_transaccion timestamptz NULL,
	tiempo_transaccion interval NULL,
	consulta_bloqueada text NULL,
	consulta_bloqueadora text NULL,
	wait_event_type text NULL,
	wait_event text NULL,
	CONSTRAINT etl_bloqueo_log_fecha_deteccion_not_null NOT NULL fecha_deteccion,
	CONSTRAINT etl_bloqueo_log_id_bloqueo_not_null NOT NULL id_bloqueo,
	CONSTRAINT etl_bloqueo_log_pkey PRIMARY KEY (id_bloqueo)
);
CREATE INDEX idx_etl_bloqueo_log_corrida ON control.etl_bloqueo_log USING btree (id_corrida);
CREATE INDEX idx_etl_bloqueo_log_fecha ON control.etl_bloqueo_log USING btree (fecha_deteccion DESC);


-- "control".etl_conexion definition

-- Drop table

-- DROP TABLE "control".etl_conexion;

CREATE TABLE "control".etl_conexion (
	id_conexion bigserial NOT NULL,
	clave_conexion varchar(50) NOT NULL,
	nombre varchar(150) NOT NULL,
	tipo_conexion varchar(30) NOT NULL,
	activo bool DEFAULT true NOT NULL,
	descripcion text NULL,
	fecha_alta timestamptz DEFAULT CURRENT_TIMESTAMP NULL,
	usuario_alta varchar(100) DEFAULT CURRENT_USER NULL,
	fecha_modificacion timestamptz NULL,
	usuario_modificacion varchar(100) NULL,
	CONSTRAINT etl_conexion_activo_not_null NOT NULL activo,
	CONSTRAINT etl_conexion_clave_conexion_key UNIQUE (clave_conexion),
	CONSTRAINT etl_conexion_clave_conexion_not_null NOT NULL clave_conexion,
	CONSTRAINT etl_conexion_id_conexion_not_null NOT NULL id_conexion,
	CONSTRAINT etl_conexion_nombre_not_null NOT NULL nombre,
	CONSTRAINT etl_conexion_pkey PRIMARY KEY (id_conexion),
	CONSTRAINT etl_conexion_tipo_conexion_not_null NOT NULL tipo_conexion
);
COMMENT ON TABLE "control".etl_conexion IS 'Catálogo de conexiones utilizadas por el Framework ETL.';

-- Table Triggers

create trigger trg_auditoria_modificacion before
update
    on
    control.etl_conexion for each row execute function control.fn_auditoria_modificacion();


-- "control".etl_ejecucion definition

-- Drop table

-- DROP TABLE "control".etl_ejecucion;

CREATE TABLE "control".etl_ejecucion (
	id_ejecucion bigserial NOT NULL, -- Identificador técnico único de la ejecución.
	id_corrida uuid NOT NULL, -- Identificador único global de la corrida. Permite correlacionar logs, métricas, errores y demás artefactos generados durante la ejecución.
	id_proceso int8 NOT NULL, -- Proceso ETL ejecutado.
	fecha_inicio timestamp DEFAULT CURRENT_TIMESTAMP NOT NULL, -- Fecha y hora en que inició la ejecución.
	fecha_fin timestamp NULL,
	estado varchar(20) NOT NULL,
	usuario_ejecucion varchar(100) NULL,
	host_ejecucion varchar(100) NULL,
	observaciones text NULL,
	CONSTRAINT etl_ejecucion_estado_not_null NOT NULL estado,
	CONSTRAINT etl_ejecucion_fecha_inicio_not_null NOT NULL fecha_inicio,
	CONSTRAINT etl_ejecucion_id_corrida_not_null NOT NULL id_corrida,
	CONSTRAINT etl_ejecucion_id_ejecucion_not_null NOT NULL id_ejecucion,
	CONSTRAINT etl_ejecucion_id_proceso_not_null NOT NULL id_proceso,
	CONSTRAINT etl_ejecucion_pkey PRIMARY KEY (id_ejecucion)
);
COMMENT ON TABLE "control".etl_ejecucion IS 'Registra cada ejecución realizada por el motor ETL.';

-- Column comments

COMMENT ON COLUMN "control".etl_ejecucion.id_ejecucion IS 'Identificador técnico único de la ejecución.';
COMMENT ON COLUMN "control".etl_ejecucion.id_corrida IS 'Identificador único global de la corrida. Permite correlacionar logs, métricas, errores y demás artefactos generados durante la ejecución.';
COMMENT ON COLUMN "control".etl_ejecucion.id_proceso IS 'Proceso ETL ejecutado.';
COMMENT ON COLUMN "control".etl_ejecucion.fecha_inicio IS 'Fecha y hora en que inició la ejecución.';


-- "control".etl_ejecucion_detalle definition

-- Drop table

-- DROP TABLE "control".etl_ejecucion_detalle;

CREATE TABLE "control".etl_ejecucion_detalle (
	id_ejecucion_detalle bigserial NOT NULL,
	id_ejecucion int8 NOT NULL,
	id_configuracion int8 NOT NULL,
	fecha_inicio timestamp NOT NULL,
	fecha_fin timestamp NULL,
	estado varchar(20) NOT NULL,
	registros_leidos int8 DEFAULT 0 NULL,
	registros_insertados int8 DEFAULT 0 NULL,
	registros_actualizados int8 DEFAULT 0 NULL,
	registros_omitidos int8 DEFAULT 0 NULL,
	registros_error int8 DEFAULT 0 NULL,
	codigo_error text NULL,
	mensaje text NULL,
	registros_sin_cambios int8 NULL,
	filas_afectadas int8 NULL,
	duracion_min float8 NULL,
	tipo_detalle varchar(30) DEFAULT 'EXTRACCION'::character varying NOT NULL,
	CONSTRAINT chk_etl_ejecucion_detalle_tipo CHECK (((tipo_detalle)::text = ANY ((ARRAY['EXTRACCION'::character varying, 'SINCRONIZACION'::character varying, 'SQL_TRANSFORM'::character varying])::text[]))),
	CONSTRAINT etl_ejecucion_detalle_estado_not_null NOT NULL estado,
	CONSTRAINT etl_ejecucion_detalle_fecha_inicio_not_null NOT NULL fecha_inicio,
	CONSTRAINT etl_ejecucion_detalle_id_configuracion_not_null NOT NULL id_configuracion,
	CONSTRAINT etl_ejecucion_detalle_id_ejecucion_detalle_not_null NOT NULL id_ejecucion_detalle,
	CONSTRAINT etl_ejecucion_detalle_id_ejecucion_not_null NOT NULL id_ejecucion,
	CONSTRAINT etl_ejecucion_detalle_pkey PRIMARY KEY (id_ejecucion_detalle),
	CONSTRAINT etl_ejecucion_detalle_tipo_detalle_not_null NOT NULL tipo_detalle
);


-- "control".etl_error definition

-- Drop table

-- DROP TABLE "control".etl_error;

CREATE TABLE "control".etl_error (
	id_error bigserial NOT NULL,
	id_ejecucion_detalle int8 NOT NULL,
	fecha_error timestamp DEFAULT CURRENT_TIMESTAMP NOT NULL,
	origen_error varchar(30) NULL,
	codigo_error varchar(100) NULL,
	mensaje_error text NULL,
	detalle_error text NULL,
	CONSTRAINT etl_error_fecha_error_not_null NOT NULL fecha_error,
	CONSTRAINT etl_error_id_ejecucion_detalle_not_null NOT NULL id_ejecucion_detalle,
	CONSTRAINT etl_error_id_error_not_null NOT NULL id_error,
	CONSTRAINT etl_error_pkey PRIMARY KEY (id_error)
);


-- "control".etl_proceso definition

-- Drop table

-- DROP TABLE "control".etl_proceso;

CREATE TABLE "control".etl_proceso (
	id_proceso bigserial NOT NULL,
	clave_proceso varchar(50) NOT NULL,
	nombre varchar(200) NOT NULL,
	descripcion text NULL,
	activo bool DEFAULT true NOT NULL,
	fecha_creacion timestamp DEFAULT CURRENT_TIMESTAMP NOT NULL,
	fecha_actualizacion timestamp NULL,
	enviar_correo bool DEFAULT false NOT NULL,
	enviar_correo_diario bool DEFAULT false NOT NULL,
	fecha_alta timestamptz DEFAULT CURRENT_TIMESTAMP NULL,
	usuario_alta varchar(100) DEFAULT CURRENT_USER NULL,
	fecha_modificacion timestamptz NULL,
	usuario_modificacion varchar(100) NULL,
	CONSTRAINT etl_proceso_activo_not_null NOT NULL activo,
	CONSTRAINT etl_proceso_clave_proceso_key UNIQUE (clave_proceso),
	CONSTRAINT etl_proceso_clave_proceso_not_null NOT NULL clave_proceso,
	CONSTRAINT etl_proceso_enviar_correo_diario_not_null NOT NULL enviar_correo_diario,
	CONSTRAINT etl_proceso_enviar_correo_not_null NOT NULL enviar_correo,
	CONSTRAINT etl_proceso_fecha_creacion_not_null NOT NULL fecha_creacion,
	CONSTRAINT etl_proceso_id_proceso_not_null NOT NULL id_proceso,
	CONSTRAINT etl_proceso_nombre_not_null NOT NULL nombre,
	CONSTRAINT etl_proceso_pkey PRIMARY KEY (id_proceso)
);
COMMENT ON TABLE "control".etl_proceso IS 'Catálogo de procesos ETL administrados por el framework.';

-- Table Triggers

create trigger trg_auditoria_modificacion before
update
    on
    control.etl_proceso for each row execute function control.fn_auditoria_modificacion();


-- "control".etl_checkpoint definition

-- Drop table

-- DROP TABLE "control".etl_checkpoint;

CREATE TABLE "control".etl_checkpoint (
	id_checkpoint bigserial NOT NULL,
	id_configuracion int8 NOT NULL,
	id_ejecucion int8 NOT NULL,
	valor_delta varchar(1000) NULL,
	fecha_actualizacion timestamp DEFAULT CURRENT_TIMESTAMP NOT NULL,
	CONSTRAINT etl_checkpoint_fecha_actualizacion_not_null NOT NULL fecha_actualizacion,
	CONSTRAINT etl_checkpoint_id_checkpoint_not_null NOT NULL id_checkpoint,
	CONSTRAINT etl_checkpoint_id_configuracion_not_null NOT NULL id_configuracion,
	CONSTRAINT etl_checkpoint_id_ejecucion_not_null NOT NULL id_ejecucion,
	CONSTRAINT etl_checkpoint_pkey PRIMARY KEY (id_checkpoint),
	CONSTRAINT fk_checkpoint_ejecucion FOREIGN KEY (id_ejecucion) REFERENCES "control".etl_ejecucion(id_ejecucion)
);


-- "control".etl_conexion_propiedad definition

-- Drop table

-- DROP TABLE "control".etl_conexion_propiedad;

CREATE TABLE "control".etl_conexion_propiedad (
	id_propiedad bigserial NOT NULL,
	id_conexion int8 NOT NULL,
	nombre_propiedad varchar(100) NOT NULL,
	valor_propiedad text NULL,
	fecha_alta timestamptz DEFAULT CURRENT_TIMESTAMP NULL,
	usuario_alta varchar(100) DEFAULT CURRENT_USER NULL,
	fecha_modificacion timestamptz NULL,
	usuario_modificacion varchar(100) NULL,
	CONSTRAINT etl_conexion_propiedad_id_conexion_not_null NOT NULL id_conexion,
	CONSTRAINT etl_conexion_propiedad_id_propiedad_not_null NOT NULL id_propiedad,
	CONSTRAINT etl_conexion_propiedad_nombre_propiedad_not_null NOT NULL nombre_propiedad,
	CONSTRAINT etl_conexion_propiedad_pkey PRIMARY KEY (id_propiedad),
	CONSTRAINT fk_conexion_propiedad FOREIGN KEY (id_conexion) REFERENCES "control".etl_conexion(id_conexion)
);
CREATE INDEX idx_conexion_propiedad ON control.etl_conexion_propiedad USING btree (id_conexion);

-- Table Triggers

create trigger trg_auditoria_modificacion before
update
    on
    control.etl_conexion_propiedad for each row execute function control.fn_auditoria_modificacion();


-- "control".etl_configuracion definition

-- Drop table

-- DROP TABLE "control".etl_configuracion;

CREATE TABLE "control".etl_configuracion (
	id_configuracion bigserial NOT NULL,
	id_proceso int8 NOT NULL,
	clave_entidad varchar(100) NOT NULL,
	descripcion text NULL,
	activo bool DEFAULT true NOT NULL,
	orden_ejecucion int4 NOT NULL,
	id_conexion_origen int8 NOT NULL,
	esquema_origen varchar(200) NULL,
	objeto_origen varchar(300) NULL,
	query_origen text NULL,
	id_conexion_destino int8 NOT NULL,
	esquema_destino varchar(200) NULL,
	objeto_destino varchar(300) NOT NULL,
	tipo_carga varchar(20) NOT NULL,
	pre_truncate bool DEFAULT false NOT NULL,
	batch_size int4 DEFAULT 50000 NULL,
	observaciones text NULL,
	expresion_delta varchar NULL,
	num_columnas_resta int4 NULL,
	ejecuta_procedure bool DEFAULT false NOT NULL,
	tipo_tarea varchar(30) DEFAULT 'EXTRACCION'::character varying NOT NULL,
	auto_crear_destino bool DEFAULT false NOT NULL,
	fecha_alta timestamptz DEFAULT CURRENT_TIMESTAMP NULL,
	usuario_alta varchar(100) DEFAULT CURRENT_USER NULL,
	fecha_modificacion timestamptz NULL,
	usuario_modificacion varchar(100) NULL,
	CONSTRAINT chk_etl_configuracion_tipo_tarea CHECK (((tipo_tarea)::text = ANY ((ARRAY['EXTRACCION'::character varying, 'SQL_TRANSFORM'::character varying])::text[]))),
	CONSTRAINT chk_tipo_carga CHECK (((tipo_carga)::text = ANY ((ARRAY['FULL'::character varying, 'DELTA'::character varying, 'APPEND'::character varying, 'COMPLETA'::character varying, 'INCREMENTAL'::character varying])::text[]))),
	CONSTRAINT etl_configuracion_activo_not_null1 NOT NULL activo,
	CONSTRAINT etl_configuracion_auto_crear_destino_not_null NOT NULL auto_crear_destino,
	CONSTRAINT etl_configuracion_clave_entidad_not_null1 NOT NULL clave_entidad,
	CONSTRAINT etl_configuracion_ejecuta_procedure_not_null NOT NULL ejecuta_procedure,
	CONSTRAINT etl_configuracion_id_conexion_destino_not_null NOT NULL id_conexion_destino,
	CONSTRAINT etl_configuracion_id_conexion_origen_not_null NOT NULL id_conexion_origen,
	CONSTRAINT etl_configuracion_id_configuracion_not_null1 NOT NULL id_configuracion,
	CONSTRAINT etl_configuracion_id_proceso_not_null1 NOT NULL id_proceso,
	CONSTRAINT etl_configuracion_objeto_destino_not_null1 NOT NULL objeto_destino,
	CONSTRAINT etl_configuracion_orden_ejecucion_not_null1 NOT NULL orden_ejecucion,
	CONSTRAINT etl_configuracion_pkey1 PRIMARY KEY (id_configuracion),
	CONSTRAINT etl_configuracion_pre_truncate_not_null NOT NULL pre_truncate,
	CONSTRAINT etl_configuracion_tipo_carga_not_null1 NOT NULL tipo_carga,
	CONSTRAINT etl_configuracion_tipo_tarea_not_null NOT NULL tipo_tarea,
	CONSTRAINT uq_configuracion_entidad UNIQUE (id_proceso, clave_entidad),
	CONSTRAINT fk_configuracion_conexion_destino FOREIGN KEY (id_conexion_destino) REFERENCES "control".etl_conexion(id_conexion),
	CONSTRAINT fk_configuracion_conexion_origen FOREIGN KEY (id_conexion_origen) REFERENCES "control".etl_conexion(id_conexion),
	CONSTRAINT fk_configuracion_proceso FOREIGN KEY (id_proceso) REFERENCES "control".etl_proceso(id_proceso)
);

-- Table Triggers

create trigger trg_auditoria_modificacion before
update
    on
    control.etl_configuracion for each row execute function control.fn_auditoria_modificacion();


-- "control".etl_configuracion_procedure definition

-- Drop table

-- DROP TABLE "control".etl_configuracion_procedure;

CREATE TABLE "control".etl_configuracion_procedure (
	id_configuracion_procedure bigserial NOT NULL,
	id_configuracion int8 NOT NULL,
	orden_ejecucion int4 DEFAULT 1 NOT NULL,
	id_conexion int8 NOT NULL,
	objeto_ejecucion varchar(200) NOT NULL,
	parametros_ejecucion jsonb NULL,
	activo bool DEFAULT true NOT NULL,
	observaciones varchar(500) NULL,
	CONSTRAINT etl_configuracion_procedure_activo_not_null NOT NULL activo,
	CONSTRAINT etl_configuracion_procedure_id_conexion_not_null NOT NULL id_conexion,
	CONSTRAINT etl_configuracion_procedure_id_configuracion_not_null NOT NULL id_configuracion,
	CONSTRAINT etl_configuracion_procedure_id_configuracion_procedure_not_null NOT NULL id_configuracion_procedure,
	CONSTRAINT etl_configuracion_procedure_objeto_ejecucion_not_null NOT NULL objeto_ejecucion,
	CONSTRAINT etl_configuracion_procedure_orden_ejecucion_not_null NOT NULL orden_ejecucion,
	CONSTRAINT etl_configuracion_procedure_pkey PRIMARY KEY (id_configuracion_procedure),
	CONSTRAINT etl_configuracion_procedure_id_conexion_fkey FOREIGN KEY (id_conexion) REFERENCES "control".etl_conexion(id_conexion),
	CONSTRAINT etl_configuracion_procedure_id_configuracion_fkey FOREIGN KEY (id_configuracion) REFERENCES "control".etl_configuracion(id_configuracion) ON DELETE CASCADE
);
CREATE UNIQUE INDEX ux_etl_config_procedure_orden ON control.etl_configuracion_procedure USING btree (id_configuracion, orden_ejecucion);


-- "control".etl_notificacion definition

-- Drop table

-- DROP TABLE "control".etl_notificacion;

CREATE TABLE "control".etl_notificacion (
	id_notificacion bigserial NOT NULL,
	id_ejecucion int8 NOT NULL,
	tipo_notificacion varchar(20) NOT NULL,
	estado varchar(20) DEFAULT 'PENDIENTE'::character varying NOT NULL,
	destinatarios text NULL,
	asunto text NULL,
	fecha_creacion timestamp DEFAULT now() NOT NULL,
	fecha_envio timestamp NULL,
	mensaje_error text NULL,
	CONSTRAINT chk_etl_notificacion_estado CHECK (((estado)::text = ANY ((ARRAY['PENDIENTE'::character varying, 'ENVIADO'::character varying, 'ERROR'::character varying])::text[]))),
	CONSTRAINT chk_etl_notificacion_tipo CHECK (((tipo_notificacion)::text = 'EMAIL'::text)),
	CONSTRAINT etl_notificacion_estado_not_null NOT NULL estado,
	CONSTRAINT etl_notificacion_fecha_creacion_not_null NOT NULL fecha_creacion,
	CONSTRAINT etl_notificacion_id_ejecucion_not_null NOT NULL id_ejecucion,
	CONSTRAINT etl_notificacion_id_notificacion_not_null NOT NULL id_notificacion,
	CONSTRAINT etl_notificacion_pkey PRIMARY KEY (id_notificacion),
	CONSTRAINT etl_notificacion_tipo_notificacion_not_null NOT NULL tipo_notificacion,
	CONSTRAINT fk_etl_notificacion_ejecucion FOREIGN KEY (id_ejecucion) REFERENCES "control".etl_ejecucion(id_ejecucion)
);


-- "control".etl_proceso_correo definition

-- Drop table

-- DROP TABLE "control".etl_proceso_correo;

CREATE TABLE "control".etl_proceso_correo (
	id_proceso_correo bigserial NOT NULL,
	id_proceso int8 NOT NULL,
	correo varchar(250) NOT NULL,
	tipo varchar(10) DEFAULT 'TO'::character varying NOT NULL,
	activo bool DEFAULT true NOT NULL,
	fecha_creacion timestamp DEFAULT now() NOT NULL,
	CONSTRAINT chk_etl_proceso_correo_tipo CHECK (((tipo)::text = ANY ((ARRAY['TO'::character varying, 'CC'::character varying, 'BCC'::character varying])::text[]))),
	CONSTRAINT etl_proceso_correo_activo_not_null NOT NULL activo,
	CONSTRAINT etl_proceso_correo_correo_not_null NOT NULL correo,
	CONSTRAINT etl_proceso_correo_fecha_creacion_not_null NOT NULL fecha_creacion,
	CONSTRAINT etl_proceso_correo_id_proceso_correo_not_null NOT NULL id_proceso_correo,
	CONSTRAINT etl_proceso_correo_id_proceso_not_null NOT NULL id_proceso,
	CONSTRAINT etl_proceso_correo_pkey PRIMARY KEY (id_proceso_correo),
	CONSTRAINT etl_proceso_correo_tipo_not_null NOT NULL tipo,
	CONSTRAINT fk_etl_proceso_correo FOREIGN KEY (id_proceso) REFERENCES "control".etl_proceso(id_proceso)
);
CREATE UNIQUE INDEX ux_etl_proceso_correo ON control.etl_proceso_correo USING btree (id_proceso, lower((correo)::text), tipo);




-- DROP PROCEDURE "control".sp_sync_tabla(int8, int8, text, text, text);

CREATE OR REPLACE PROCEDURE control.sp_sync_tabla(IN p_id_configuracion bigint, IN p_id_ejecucion bigint, IN p_tabla_landing text, IN p_tabla_staging text, IN p_pk text)
 LANGUAGE plpgsql
AS $procedure$
/******************************************************************************
* Nombre       : control.sp_sync_tabla
*
* Autor        : Moisés Leyva
*
* Fecha        : 2026-08-05
*
* Versión      : 1.0.0
*
* Descripción  :
*
* Procedimiento genérico para sincronizar información desde una tabla
* Landing hacia una tabla Staging mediante un UPSERT dinámico.
*
* El procedimiento obtiene automáticamente la estructura de la tabla
* desde information_schema.columns, construye dinámicamente las
* sentencias INSERT, UPDATE y WHERE, y sincroniza únicamente los
* registros nuevos o modificados.
*
* Características:
*
*   • Descubrimiento automático de columnas.
*   • Llave primaria configurable.
*   • UPSERT mediante INSERT ... ON CONFLICT.
*   • Actualización únicamente cuando existen cambios
*     (IS DISTINCT FROM).
*   • Exclusión automática de campos de auditoría.
*   • Registro de métricas de ejecución.
*
* Parámetros:
*
*   p_id_configuracion
*       Identificador de la ejecución del proceso ETL.
*
*   p_tabla_landing
*       Tabla origen (esquema.tabla).
*
*   p_tabla_staging
*       Tabla destino (esquema.tabla).
*
*   p_pk
*       Lista de columnas que conforman la llave primaria o index unique,
*       separadas por comas.
*
* Métricas generadas:
*
*   • Registros en Landing.
*   • Registros insertados.
*   • Registros actualizados.
*   • Registros afectados.
*   • Registros sin cambios.
*   • Duración de la sincronización.
*
* Notas:
*
*   • La tabla destino debe contar con un índice UNIQUE o PRIMARY KEY
*     sobre las columnas indicadas en p_pk.
*
*   • Las columnas fec_carga y fec_actualizacion son administradas
*     automáticamente por el procedimiento.
*
*   • Las columnas de negocio se obtienen automáticamente desde
*     information_schema.columns.
*
*   • Se utiliza xmax para distinguir INSERT de UPDATE.
*     Si en el futuro PostgreSQL ofrece una forma oficial de diferenciarlos,
*     sustituir esta implementación.
******************************************************************************/
DECLARE


    v_pk                TEXT[];
    v_columnas          TEXT[];

    v_insert_columns    TEXT := '';
    v_select_columns    TEXT := '';
    v_conflict_columns  TEXT := '';
    v_update_columns    TEXT := '';
	v_where_columns		TEXT := '';
	v_where_source    	TEXT := '';
	v_where_excluded  	TEXT := '';

    v_sql               TEXT;

    v_col               TEXT;
	
	-- variables para las metricas
	v_total_afectados 	BIGINT := 0;
	v_inicio          	TIMESTAMP;
	v_fin             	TIMESTAMP;
	v_total_landing   	BIGINT;
	v_sin_cambios 	  	BIGINT := 0;
	v_insertados      	BIGINT := 0;
	v_actualizados    	BIGINT := 0;
	-- variables para obtener las columnas del diccionario de postgres
    r RECORD;

    v_schema_landing 	TEXT;
    v_tabla_landing 	TEXT;
	v_schema_staging 	TEXT;
	v_tabla_staging 	TEXT;

	v_id_ejecucion_detalle BIGINT;

BEGIN

    -------------------------------------------------
    -- Obtener las columnas
    -------------------------------------------------

    v_schema_landing := split_part(p_tabla_landing,'.',1);
    v_tabla_landing := split_part(p_tabla_landing,'.',2);
	v_schema_staging := split_part(p_tabla_staging,'.',1);
	v_tabla_staging := split_part(p_tabla_staging,'.',2);

	v_columnas := coalesce(v_columnas,'{}');


--**************************************

	---- inserta el detalle de la ejecución
	INSERT INTO control.etl_ejecucion_detalle
	(
	    id_ejecucion,
	    id_configuracion,
	    fecha_inicio,
	    estado,
		tipo_detalle
	)
	VALUES
	(
	    p_id_ejecucion,
	    p_id_configuracion,
	    clock_timestamp(),
	    'EN_PROCESO',
		'SINCRONIZACION'
	)RETURNING id_ejecucion_detalle
      INTO v_id_ejecucion_detalle;
--  *********************************/
    FOR r IN

        SELECT column_name
        FROM information_schema.columns
        WHERE table_schema = v_schema_landing
        AND table_name = v_tabla_landing
        AND column_name NOT IN
        (
            'fec_carga',
            'fec_actualizacion'
        )
        ORDER BY ordinal_position

    LOOP

		v_columnas :=
			array_append(
				v_columnas,
				r.column_name
			);

    END LOOP;

    -------------------------------------------------
    -- Convertir cadenas a arreglos
    -------------------------------------------------

    v_pk := string_to_array(replace(p_pk,' ',''),',');

    -------------------------------------------------
    -- INSERT
    -------------------------------------------------

    v_insert_columns :=
        array_to_string(v_columnas, ',')
        || ',fec_carga,fec_actualizacion';

    -------------------------------------------------
    -- SELECT
    -------------------------------------------------

    v_select_columns :=
        array_to_string(v_columnas, ',')
        || ',clock_timestamp(),clock_timestamp()';

    -------------------------------------------------
    -- CONFLICT
    -------------------------------------------------

    v_conflict_columns :=
        array_to_string(v_pk, ',');

    -------------------------------------------------
    -- UPDATE
    -------------------------------------------------

    FOREACH v_col IN ARRAY v_columnas
    LOOP

        IF NOT (v_col = ANY(v_pk)) THEN

            v_update_columns :=
                v_update_columns ||
                format(
                    '%I = EXCLUDED.%I,',
                    v_col,
                    v_col
                );

        END IF;

    END LOOP;

    v_update_columns :=
        trim(trailing ',' from v_update_columns)
        || ', fec_actualizacion = NOW()';

    -------------------------------------------------
    -- WHERE
    -------------------------------------------------

	FOREACH v_col IN ARRAY v_columnas
	LOOP
	
	    IF NOT (v_col = ANY(v_pk)) THEN
	
	        v_where_source :=
	            v_where_source ||
	            format('s.%I,', v_col);
	
	        v_where_excluded :=
	            v_where_excluded ||
	            format('EXCLUDED.%I,', v_col);
	
	    END IF;
	
	END LOOP;
	
	v_where_source :=
	    trim(trailing ',' from v_where_source);
	
	v_where_excluded :=
	    trim(trailing ',' from v_where_excluded);
	
	v_where_columns :=
	    format(
	        'ROW(%s) IS DISTINCT FROM ROW(%s)',
	        v_where_source,
	        v_where_excluded
	    );

    -------------------------------------------------
    -- SQL
    -------------------------------------------------

	v_sql := format($f$	
		WITH upsert AS
		(		
		 INSERT INTO %s AS s
		(
		%s
		)		
		SELECT
		%s
		FROM %s AS l		
		ON CONFLICT(%s)		
		DO UPDATE
		SET
		%s		
		WHERE
		%s		
		RETURNING
		    xmax = 0 AS inserted		
		)		
		SELECT		
		    COUNT(*) FILTER (WHERE inserted),
		    COUNT(*) FILTER (WHERE NOT inserted)		
		FROM upsert;		
		$f$,		
		    p_tabla_staging,
		    v_insert_columns,
		    v_select_columns,
		    p_tabla_landing,
		    v_conflict_columns,
		    v_update_columns,
		    v_where_columns
	);


	RAISE NOTICE
	'Columnas encontradas: %',
	array_length(v_columnas,1);
    -------------------------------------------------
    -- Mostrar SQL
    -------------------------------------------------
	v_inicio := clock_timestamp();

    RAISE NOTICE '';

    RAISE NOTICE '============== SQL GENERADO ==============';

	-- solo para validar el sql generado # quitar despues
    RAISE NOTICE '%', v_sql;

	-- obtiene registros leidos
	EXECUTE format(
	'SELECT COUNT(*) FROM %I.%I',
	v_schema_landing,
	v_tabla_landing
	)
	INTO v_total_landing;

	-- ejecucion
	EXECUTE v_sql
	INTO
    	v_insertados,
	    v_actualizados;
	-- obtiene registros afectados	

	v_total_afectados :=
	    v_insertados + v_actualizados;
	
	v_sin_cambios :=
	    v_total_landing - v_total_afectados;

	
	v_fin := clock_timestamp();


--- PERSISTE METRICAS ACTUALIZA SI LA EJECUCION TERMINO CORRECTAMENTE 
	UPDATE control.etl_ejecucion_detalle
	SET	
	    fecha_inicio           = v_inicio,
	    fecha_fin              = v_fin,	
	    estado                 = 'OK',	
	    registros_leidos       = v_total_landing,
	    registros_insertados   = v_insertados,
	    registros_actualizados = v_actualizados,
		registros_sin_cambios  = v_sin_cambios,
		registros_omitidos	   = 0,
		filas_afectadas		   = v_total_afectados,
	    registros_error        = 0,	
	    codigo_error           = NULL,
		duracion_min		   = ROUND(EXTRACT(EPOCH FROM(v_fin-v_inicio))*1000,2),
	    mensaje                = 'Sincronización completada correctamente.'	
  WHERE id_ejecucion_detalle = v_id_ejecucion_detalle;



	RAISE NOTICE '';
	
	RAISE NOTICE '============== RESULTADO ==============';
	

	RAISE NOTICE 'Landing           : %', v_total_landing;
	
	RAISE NOTICE 'Insertados        : %', v_insertados;
	
	RAISE NOTICE 'Actualizados      : %', v_actualizados;
	
	RAISE NOTICE 'Filas afectadas   : %', v_total_afectados;
	
	RAISE NOTICE 'Sin cambios       : %', v_sin_cambios;	
	
	RAISE NOTICE 'Inicio            : %',v_inicio;
	
	RAISE NOTICE 'Fin               : %',v_fin;
	
	RAISE NOTICE 'Duración          : % ms',
	ROUND(
	EXTRACT(EPOCH FROM(v_fin-v_inicio))*1000,
	2
	);
	
	RAISE NOTICE '=======================================';

EXCEPTION
WHEN OTHERS THEN

    v_fin := clock_timestamp();

    UPDATE control.etl_ejecucion_detalle
    SET
        fecha_fin       = v_fin,
        estado          = 'ERROR',
        registros_error = 1,
        codigo_error    = SQLSTATE,
        mensaje         = SQLERRM
  WHERE id_ejecucion_detalle = v_id_ejecucion_detalle;


END;
$procedure$
;