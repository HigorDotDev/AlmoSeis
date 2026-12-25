-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
DROP INDEX ux_dish_sizes_active_name;
ALTER TABLE dish_sizes ADD CONSTRAINT ux_dish_sizes_active_name
  EXCLUDE USING btree (dish_id WITH =, lower(name) WITH =) WHERE (is_active) DEFERRABLE INITIALLY DEFERRED;

DROP INDEX ux_beverage_sizes_active_name;
ALTER TABLE beverage_sizes ADD CONSTRAINT ux_beverage_sizes_active_name
  EXCLUDE USING btree (beverage_type_id WITH =, lower(name) WITH =) WHERE (is_active) DEFERRABLE INITIALLY DEFERRED;

DROP INDEX ux_beverage_flavors_active_name;
ALTER TABLE beverage_flavors ADD CONSTRAINT ux_beverage_flavors_active_name
  EXCLUDE USING btree (beverage_size_id WITH =, lower(name) WITH =) WHERE (is_active) DEFERRABLE INITIALLY DEFERRED;

DROP INDEX ux_addon_options_active_name;
ALTER TABLE addon_options ADD CONSTRAINT ux_addon_options_active_name
  EXCLUDE USING btree (addon_group_id WITH =, lower(name) WITH =) WHERE (is_active) DEFERRABLE INITIALLY DEFERRED;
