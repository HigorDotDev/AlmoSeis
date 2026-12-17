-- Uso único: banco criado antes do ADR-0061, com os nomes antigos (almoseis*). Banco novo não precisa disto.
-- Roda como superusuário, conectado a outro banco (`postgres`) e sem a API no ar:
--
--   psql -v ON_ERROR_STOP=1 -U postgres -d postgres -f rename-from-almoseis.sql
--
-- As senhas (SCRAM), as permissões e as políticas de RLS acompanham o papel renomeado (o PostgreSQL as guarda por OID).
\set ON_ERROR_STOP on
BEGIN;
ALTER ROLE almoseis_migrator       RENAME TO deliverei_migrator;
ALTER ROLE almoseis_app            RENAME TO deliverei_app;
ALTER ROLE almoseis_platform       RENAME TO deliverei_platform;
ALTER ROLE almoseis_migrator_login RENAME TO deliverei_migrator_login;
ALTER ROLE almoseis_app_login      RENAME TO deliverei_app_login;
ALTER ROLE almoseis_platform_login RENAME TO deliverei_platform_login;
-- Esta configuração guarda o nome do papel como texto.
ALTER ROLE deliverei_migrator_login SET role = 'deliverei_migrator';
ALTER DATABASE almoseis RENAME TO deliverei;
COMMIT;
