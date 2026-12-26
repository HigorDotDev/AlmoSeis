-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
ALTER TABLE daily_closing_lines DROP CONSTRAINT ck_daily_closing_lines_dimension;
ALTER TABLE daily_closing_lines ADD CONSTRAINT ck_daily_closing_lines_dimension CHECK (
     (dimension = 'ORDER_TYPE'
        AND key IN ('MARMITA', 'PF', 'KILO', 'A_LA_CARTE', 'A_LA_CARTE_DINE_IN', 'A_LA_CARTE_DELIVERY', 'A_LA_CARTE_PICKUP')
        AND sold IS NOT NULL AND pending IS NOT NULL)
  OR (dimension = 'PAYMENT_METHOD' AND key IN ('CASH', 'PIX', 'CARD')
        AND sold IS NULL AND pending IS NULL));
