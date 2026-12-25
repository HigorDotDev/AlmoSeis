-- Ambiente LOCAL (docs/09-devops.md §9.2). Papéis de grupo copiados de docs/05-ddl.md §5.1
-- + logins de desenvolvimento. Na VM do piloto (ADR-0060) os logins e as senhas vêm do `.env` de lá.
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'deliverei_migrator') THEN
    CREATE ROLE deliverei_migrator NOLOGIN;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'deliverei_app') THEN
    CREATE ROLE deliverei_app NOLOGIN;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'deliverei_platform') THEN
    CREATE ROLE deliverei_platform NOLOGIN;
  END IF;
END $$;

CREATE ROLE deliverei_migrator_login LOGIN PASSWORD 'dev-migrator' IN ROLE deliverei_migrator;
ALTER ROLE deliverei_migrator_login SET role = 'deliverei_migrator';
CREATE ROLE deliverei_app_login LOGIN PASSWORD 'dev-app' IN ROLE deliverei_app;
CREATE ROLE deliverei_platform_login LOGIN PASSWORD 'dev-platform' IN ROLE deliverei_platform;
ALTER DATABASE deliverei OWNER TO deliverei_migrator;