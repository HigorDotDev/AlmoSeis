-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE beverage_types    ADD COLUMN image_storage_key varchar(200);
ALTER TABLE beverage_flavors  ADD COLUMN image_storage_key varchar(200);
ALTER TABLE addon_options     ADD COLUMN image_storage_key varchar(200);
