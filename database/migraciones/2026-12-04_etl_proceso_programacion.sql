-- Programación de procesos en la tabla (decisión de Will, 2026-12-04).
-- Agrega a control.etl_proceso las columnas que usan el orquestador ligero y la fábrica de DAGs de Airflow.
-- Idempotente: se puede ejecutar más de una vez. No crea tablas ni otros objetos.
-- Si una columna queda en NULL se usa el valor de motor.yaml (orquestador.procesos.<clave>) o el valor por omisión.

ALTER TABLE control.etl_proceso ADD COLUMN IF NOT EXISTS programacion_cron   varchar(100)  NULL;
ALTER TABLE control.etl_proceso ADD COLUMN IF NOT EXISTS depende_de          varchar(500)  NULL;
ALTER TABLE control.etl_proceso ADD COLUMN IF NOT EXISTS reintentos           int4          NULL;
ALTER TABLE control.etl_proceso ADD COLUMN IF NOT EXISTS espera_reintento_min numeric(8,2)  NULL;
ALTER TABLE control.etl_proceso ADD COLUMN IF NOT EXISTS timeout_min          numeric(8,2)  NULL;

COMMENT ON COLUMN control.etl_proceso.programacion_cron IS
  'Horario en formato cron de 5 campos (minuto hora día mes día_semana), en la zona horaria del orquestador. Ej.: 0 2 * * * = diario 02:00. NULL = sin horario propio (solo manual o por dependencia).';
COMMENT ON COLUMN control.etl_proceso.depende_de IS
  'clave_proceso de los procesos de los que depende, separadas por coma. Sin programacion_cron: corre cuando todos terminan OK. Con programacion_cron: a su hora espera a que tengan un OK ese día.';
COMMENT ON COLUMN control.etl_proceso.reintentos IS
  'Reintentos del proceso (orquestador) o de cada tarea (Airflow) ante fallas transitorias. NULL = 2.';
COMMENT ON COLUMN control.etl_proceso.espera_reintento_min IS
  'Minutos de espera antes del primer reintento; crece al doble en cada intento. NULL = 10.';
COMMENT ON COLUMN control.etl_proceso.timeout_min IS
  'Minutos máximos de ejecución (orquestador: proceso completo; Airflow: cada tarea). NULL = sin límite.';

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'etl_proceso_reintentos_chk') THEN
    ALTER TABLE control.etl_proceso ADD CONSTRAINT etl_proceso_reintentos_chk CHECK (reintentos IS NULL OR reintentos BETWEEN 0 AND 20);
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'etl_proceso_espera_reintento_chk') THEN
    ALTER TABLE control.etl_proceso ADD CONSTRAINT etl_proceso_espera_reintento_chk CHECK (espera_reintento_min IS NULL OR espera_reintento_min >= 0);
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'etl_proceso_timeout_chk') THEN
    ALTER TABLE control.etl_proceso ADD CONSTRAINT etl_proceso_timeout_chk CHECK (timeout_min IS NULL OR timeout_min > 0);
  END IF;
END $$;
