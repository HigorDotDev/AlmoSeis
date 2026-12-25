-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE tenants ADD COLUMN anonymized_at timestamptz;

GRANT UPDATE (anonymized_at) ON tenants TO deliverei_platform;
GRANT UPDATE (full_name, email, normalized_email, email_confirmed, phone_number, phone_number_confirmed, password_hash, security_stamp)
  ON users TO deliverei_platform;
GRANT UPDATE (name, revoked_at) ON shared_devices TO deliverei_platform;
GRANT UPDATE (notes) ON order_items TO deliverei_platform;
GRANT UPDATE (details) ON order_change_events TO deliverei_platform;
GRANT UPDATE (label) ON payments TO deliverei_platform;
GRANT UPDATE (before, after) ON audit_logs TO deliverei_platform;
GRANT UPDATE (is_page_active, contact_phone, address_street, address_number, address_complement, address_neighborhood,
              address_zip_code, latitude, longitude, location_confirmed_at)
  ON storefront_settings TO deliverei_platform;
GRANT UPDATE (blocked_until) ON store_slugs TO deliverei_platform;
GRANT DELETE ON store_slugs TO deliverei_platform;
