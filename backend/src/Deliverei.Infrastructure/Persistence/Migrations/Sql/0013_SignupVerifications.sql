-- GERADO por backend/tools/Sync-DdlMigration.ps1 a partir de docs/05-ddl.md. NÃO EDITE À MÃO.
CREATE TABLE signup_verifications (
  id                  uuid         PRIMARY KEY,
  email               varchar(254) NOT NULL,
  normalized_email    varchar(254) NOT NULL,
  phone_number        varchar(16)  NOT NULL CHECK (phone_number ~ '^\+[1-9][0-9]{7,14}$'),
  email_required      boolean      NOT NULL,
  phone_required      boolean      NOT NULL,
  email_confirmed_at  timestamptz,
  phone_confirmed_at  timestamptz,
  protected_code      text,
  code_expires_at     timestamptz,
  code_attempts       integer      NOT NULL DEFAULT 0 CHECK (code_attempts BETWEEN 0 AND 5),
  code_sends          integer      NOT NULL DEFAULT 0 CHECK (code_sends BETWEEN 0 AND 5),
  last_sent_at        timestamptz,
  created_at          timestamptz  NOT NULL,
  expires_at          timestamptz  NOT NULL,
  consumed_at         timestamptz,
  CONSTRAINT ck_signup_verifications_code CHECK ((protected_code IS NULL) = (code_expires_at IS NULL))
);
CREATE INDEX ix_signup_verifications_email ON signup_verifications (normalized_email, created_at);
CREATE INDEX ix_signup_verifications_phone ON signup_verifications (phone_number, created_at);
CREATE INDEX ix_signup_verifications_expires_at ON signup_verifications (expires_at);

GRANT SELECT, INSERT, UPDATE, DELETE ON signup_verifications TO deliverei_app;
