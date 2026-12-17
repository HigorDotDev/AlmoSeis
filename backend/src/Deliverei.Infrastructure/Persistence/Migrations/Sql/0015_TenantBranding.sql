-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE tenants
  ADD COLUMN banner_image_key   varchar(200),
  ADD COLUMN profile_image_key  varchar(200),
  ADD COLUMN logo_image_key     varchar(200);
