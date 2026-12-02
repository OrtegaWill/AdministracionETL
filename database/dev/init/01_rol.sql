-- Solo desarrollo local: el DDL original asigna el esquema al rol dwdidtbdpr_owner.
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'dwdidtbdpr_owner') THEN
    CREATE ROLE dwdidtbdpr_owner;
  END IF;
END $$;
