-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE orders
  ADD COLUMN delivery_code           char(6)  CHECK (delivery_code ~ '^[0-9]{6}$'),
  ADD COLUMN delivery_code_attempts  integer  NOT NULL DEFAULT 0 CHECK (delivery_code_attempts BETWEEN 0 AND 5);

ALTER TABLE storefront_settings
  ADD COLUMN require_delivery_code boolean NOT NULL DEFAULT true;
