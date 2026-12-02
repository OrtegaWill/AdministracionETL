-- ==========================================================================
-- DATOS DE EJEMPLO - SOLO PARA LA BASE LOCAL DE DESARROLLO Y PRUEBAS
-- Todas las claves empiezan con DEMO_ para identificarlos claramente.
-- NO ejecutar en la base real. Varios registros estan incompletos A PROPOSITO
-- para probar el diagnostico de dependencias (ver comentarios "CASO").
-- ==========================================================================

-- ---------------- Conexiones ----------------
INSERT INTO control.etl_conexion (clave_conexion, nombre, tipo_conexion, activo, descripcion) VALUES
 ('DEMO_CX_PG_VENTAS', 'DEMO Base de Ventas OLTP',      'POSTGRESQL', true,  'DEMO: origen transaccional de ventas'),
 ('DEMO_CX_PG_DWH',    'DEMO Data Warehouse',           'POSTGRESQL', true,  'DEMO: destino DWH (usa db_name en lugar de database)'),
 ('DEMO_CX_ORA_FIN',   'DEMO Oracle Financiero',        'ORACLE',     true,  'DEMO CASO: conexion sin propiedades'),
 ('DEMO_CX_SQL_RH',    'DEMO SQL Server Recursos Hum.', 'SQLSERVER',  false, 'DEMO CASO: conexion inactiva con propiedad vacia'),
 ('DEMO_CX_S3_LAKE',   'DEMO Bucket S3 Data Lake',      'S3',         true,  'DEMO CASO: propiedad duplicada');

INSERT INTO control.etl_conexion_propiedad (id_conexion, nombre_propiedad, valor_propiedad)
SELECT c.id_conexion, p.nombre, p.valor
FROM control.etl_conexion c
JOIN (VALUES
  ('DEMO_CX_PG_VENTAS','host','10.0.1.25'),
  ('DEMO_CX_PG_VENTAS','port','5432'),
  ('DEMO_CX_PG_VENTAS','database','db_ventas'),
  ('DEMO_CX_PG_VENTAS','user','etl_reader'),
  ('DEMO_CX_PG_VENTAS','password','demo_password_123'),
  ('DEMO_CX_PG_DWH','host','10.0.2.10'),
  ('DEMO_CX_PG_DWH','port','5432'),
  ('DEMO_CX_PG_DWH','db_name','dwh'),
  ('DEMO_CX_SQL_RH','host','10.0.3.7'),
  ('DEMO_CX_SQL_RH','port',''),
  ('DEMO_CX_S3_LAKE','bucket','demo-lake'),
  ('DEMO_CX_S3_LAKE','region','us-east-1'),
  ('DEMO_CX_S3_LAKE','region','us-east-2')
) AS p(clave, nombre, valor) ON p.clave = c.clave_conexion;

-- ---------------- Procesos ----------------
INSERT INTO control.etl_proceso (clave_proceso, nombre, descripcion, activo, enviar_correo, enviar_correo_diario) VALUES
 ('DEMO_PRC_VENTAS',   'DEMO Ingestion diaria de ventas', 'DEMO: proceso completo y correcto', true,  true,  false),
 ('DEMO_PRC_FINANZAS', 'DEMO Carga financiera',           'DEMO CASO: envia correo sin destinatarios activos (solo uno inactivo e invalido)', true, true, true),
 ('DEMO_PRC_RH',       'DEMO Nomina RH',                  'DEMO CASO: proceso inactivo', false, false, false);

INSERT INTO control.etl_proceso_correo (id_proceso, correo, tipo, activo)
SELECT p.id_proceso, x.correo, x.tipo, x.activo
FROM control.etl_proceso p
JOIN (VALUES
  ('DEMO_PRC_VENTAS','soporte_data@demo.local','TO', true),
  ('DEMO_PRC_VENTAS','lider_data@demo.local','CC', true),
  ('DEMO_PRC_FINANZAS','correo-invalido','BCC', false)
) AS x(clave, correo, tipo, activo) ON x.clave = p.clave_proceso;

-- ---------------- Configuraciones ----------------
INSERT INTO control.etl_configuracion (id_proceso, clave_entidad, descripcion, activo, orden_ejecucion,
  id_conexion_origen, esquema_origen, objeto_origen, query_origen,
  id_conexion_destino, esquema_destino, objeto_destino, tipo_carga, pre_truncate, batch_size,
  expresion_delta, ejecuta_procedure, tipo_tarea, auto_crear_destino)
SELECT p.id_proceso, x.clave_entidad, x.descripcion, true, x.orden,
       co.id_conexion, x.esq_o, x.obj_o, x.query_o,
       cd.id_conexion, x.esq_d, x.obj_d, x.tipo_carga, x.pre_truncate, 50000,
       x.delta, x.ejecuta_proc, x.tipo_tarea, false
FROM (VALUES
  ('DEMO_PRC_VENTAS','DEMO_EXT_VENTAS_CABECERA','DEMO: extraccion delta correcta',1,'DEMO_CX_PG_VENTAS','public','ventas_cabecera',
     'SELECT * FROM public.ventas_cabecera WHERE fecha_modificacion > :LAST_DELTA','DEMO_CX_PG_DWH','landing','tb_ventas_cabecera','DELTA',true,'fecha_modificacion',true,'EXTRACCION'),
  ('DEMO_PRC_VENTAS','DEMO_EXT_VENTAS_DETALLE','DEMO CASO: ejecuta_procedure=true sin procedimientos',2,'DEMO_CX_PG_VENTAS','public','ventas_detalle',
     NULL,'DEMO_CX_PG_DWH','landing','tb_ventas_detalle','FULL',true,NULL,true,'EXTRACCION'),
  ('DEMO_PRC_VENTAS','DEMO_TRF_VENTAS_RESUMEN','DEMO: transformacion SQL',3,'DEMO_CX_PG_DWH','staging','tb_ventas_cabecera',
     NULL,'DEMO_CX_PG_DWH','mart','tb_ventas_resumen','APPEND',false,NULL,false,'SQL_TRANSFORM'),
  ('DEMO_PRC_FINANZAS','DEMO_EXT_POLIZAS','DEMO CASO: origen sin propiedades y DELTA sin expresion',1,'DEMO_CX_ORA_FIN','FIN','POLIZAS',
     NULL,'DEMO_CX_PG_DWH','landing','tb_polizas','DELTA',false,NULL,false,'EXTRACCION'),
  ('DEMO_PRC_RH','DEMO_EXT_EMPLEADOS','DEMO CASO: origen con conexion inactiva',1,'DEMO_CX_SQL_RH','dbo','EMPLEADOS',
     NULL,'DEMO_CX_PG_DWH','landing','tb_empleados','COMPLETA',true,NULL,false,'EXTRACCION')
) AS x(clave_proceso, clave_entidad, descripcion, orden, cx_o, esq_o, obj_o, query_o, cx_d, esq_d, obj_d, tipo_carga, pre_truncate, delta, ejecuta_proc, tipo_tarea)
JOIN control.etl_proceso  p  ON p.clave_proceso   = x.clave_proceso
JOIN control.etl_conexion co ON co.clave_conexion = x.cx_o
JOIN control.etl_conexion cd ON cd.clave_conexion = x.cx_d;

INSERT INTO control.etl_configuracion_procedure (id_configuracion, orden_ejecucion, id_conexion, objeto_ejecucion, parametros_ejecucion, activo, observaciones)
SELECT c.id_configuracion, 1, cx.id_conexion, 'control.sp_sync_tabla',
       '{"p_tabla_landing": "landing.tb_ventas_cabecera", "p_tabla_staging": "staging.tb_ventas_cabecera", "p_pk": "id_venta"}'::jsonb,
       true, 'DEMO: sincronizacion Landing -> Staging'
FROM control.etl_configuracion c
JOIN control.etl_proceso p ON p.id_proceso = c.id_proceso AND p.clave_proceso = 'DEMO_PRC_VENTAS'
JOIN control.etl_conexion cx ON cx.clave_conexion = 'DEMO_CX_PG_DWH'
WHERE c.clave_entidad = 'DEMO_EXT_VENTAS_CABECERA';

-- ---------------- Datos operativos (solo para consultar en Monitoreo) ----------------
DO $$
DECLARE
  v_proc bigint; v_cfg1 bigint; v_cfg2 bigint; v_ej1 bigint; v_ej2 bigint; v_det bigint;
  v_corrida2 uuid := gen_random_uuid();
BEGIN
  SELECT id_proceso INTO v_proc FROM control.etl_proceso WHERE clave_proceso = 'DEMO_PRC_VENTAS';
  SELECT id_configuracion INTO v_cfg1 FROM control.etl_configuracion WHERE id_proceso = v_proc AND clave_entidad = 'DEMO_EXT_VENTAS_CABECERA';
  SELECT id_configuracion INTO v_cfg2 FROM control.etl_configuracion WHERE id_proceso = v_proc AND clave_entidad = 'DEMO_EXT_VENTAS_DETALLE';

  INSERT INTO control.etl_ejecucion (id_corrida, id_proceso, fecha_inicio, fecha_fin, estado, usuario_ejecucion, host_ejecucion, observaciones)
  VALUES (gen_random_uuid(), v_proc, now() - interval '1 day', now() - interval '1 day' + interval '7 minutes', 'OK', 'demo_runner', 'demo-worker-01', 'DEMO')
  RETURNING id_ejecucion INTO v_ej1;

  INSERT INTO control.etl_ejecucion_detalle (id_ejecucion, id_configuracion, fecha_inicio, fecha_fin, estado, registros_leidos, registros_insertados, registros_actualizados, registros_sin_cambios, filas_afectadas, duracion_min, tipo_detalle, mensaje)
  VALUES (v_ej1, v_cfg1, now() - interval '1 day', now() - interval '1 day' + interval '3 minutes', 'OK', 1200, 1000, 150, 50, 1150, 180000, 'EXTRACCION', 'DEMO');

  INSERT INTO control.etl_checkpoint (id_configuracion, id_ejecucion, valor_delta)
  VALUES (v_cfg1, v_ej1, '2026-12-01 23:59:59');

  INSERT INTO control.etl_notificacion (id_ejecucion, tipo_notificacion, estado, destinatarios, asunto, fecha_envio)
  VALUES (v_ej1, 'EMAIL', 'ENVIADO', 'soporte_data@demo.local', 'DEMO: ejecucion OK', now() - interval '1 day');

  INSERT INTO control.etl_ejecucion (id_corrida, id_proceso, fecha_inicio, fecha_fin, estado, usuario_ejecucion, host_ejecucion, observaciones)
  VALUES (v_corrida2, v_proc, now() - interval '2 hours', now() - interval '1 hour', 'ERROR', 'demo_runner', 'demo-worker-01', 'DEMO')
  RETURNING id_ejecucion INTO v_ej2;

  INSERT INTO control.etl_ejecucion_detalle (id_ejecucion, id_configuracion, fecha_inicio, fecha_fin, estado, registros_leidos, registros_error, codigo_error, mensaje, tipo_detalle)
  VALUES (v_ej2, v_cfg2, now() - interval '2 hours', now() - interval '1 hour', 'ERROR', 500, 1, '57014', 'DEMO: canceling statement due to statement timeout', 'EXTRACCION')
  RETURNING id_ejecucion_detalle INTO v_det;

  INSERT INTO control.etl_error (id_ejecucion_detalle, origen_error, codigo_error, mensaje_error, detalle_error)
  VALUES (v_det, 'EXTRACCION', '57014', 'DEMO: canceling statement due to statement timeout', 'DEMO');

  INSERT INTO control.etl_notificacion (id_ejecucion, tipo_notificacion, estado, destinatarios, asunto, mensaje_error)
  VALUES (v_ej2, 'EMAIL', 'ERROR', 'soporte_data@demo.local', 'DEMO: ejecucion con error', 'DEMO: SMTP timeout');

  INSERT INTO control.etl_bloqueo_log (id_corrida, tabla_destino, operacion, pid_bloqueado, pid_bloqueador, usuario_bloqueador, aplicacion_bloqueadora, estado_bloqueador, consulta_bloqueada, consulta_bloqueadora, wait_event_type, wait_event)
  VALUES (v_corrida2::text, 'landing.tb_ventas_detalle', 'TRUNCATE', 4101, 3999, 'demo_bi', 'DEMO BI Tool', 'idle in transaction', 'TRUNCATE landing.tb_ventas_detalle', 'SELECT * FROM landing.tb_ventas_detalle', 'Lock', 'relation');
END $$;
