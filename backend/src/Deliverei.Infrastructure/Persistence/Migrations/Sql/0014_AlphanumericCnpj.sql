-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE tenants DROP CONSTRAINT ck_tenants_document;
ALTER TABLE tenants ADD CONSTRAINT ck_tenants_document CHECK (
     (document_type = 'CPF'  AND document_number ~ '^[0-9]{11}$')
  OR (document_type = 'CNPJ' AND document_number ~ '^[0-9A-Z]{12}[0-9]{2}$'));
