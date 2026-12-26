-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE tenant_employee_roles DROP CONSTRAINT tenant_employee_roles_role_check;
ALTER TABLE tenant_employee_roles ADD CONSTRAINT tenant_employee_roles_role_check
  CHECK (role IN ('OWNER', 'MANAGER', 'ATTENDANT', 'KITCHEN', 'CASHIER', 'ATTENDANT_CASHIER', 'COURIER'));

ALTER TABLE employee_invitations DROP CONSTRAINT ck_employee_invitations_purpose;
ALTER TABLE employee_invitations ADD CONSTRAINT ck_employee_invitations_purpose CHECK (
     (purpose = 'INVITE' AND roles IS NOT NULL AND cardinality(roles) >= 1
        AND roles <@ ARRAY['OWNER', 'MANAGER', 'ATTENDANT', 'KITCHEN', 'CASHIER', 'ATTENDANT_CASHIER', 'COURIER'] AND target_employee_id IS NULL)
  OR (purpose = 'PASSWORD_RESET' AND roles IS NULL AND target_employee_id IS NOT NULL));
