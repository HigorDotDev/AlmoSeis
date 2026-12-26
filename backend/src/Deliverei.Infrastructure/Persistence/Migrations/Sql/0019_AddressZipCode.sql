-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE customer_addresses
  ADD COLUMN zip_code  char(8)     CHECK (zip_code ~ '^[0-9]{8}$'),
  ADD COLUMN city      varchar(80),
  ADD COLUMN state     char(2);
