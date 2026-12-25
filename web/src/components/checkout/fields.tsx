import type { ComponentProps, ReactNode } from 'react';
import type { FieldErrors } from '@/lib/checkout';

export const errorId = (key: string) => `err-${key.replace(/[^\w]/g, '-')}`;

export function FieldError({ errorKey, errors }: { errorKey: string; errors: FieldErrors }) {
  const message = errors[errorKey];
  if (!message) return null;
  return (
    <span id={errorId(errorKey)} className="field-error">
      {message}
    </span>
  );
}

const invalidProps = (errorKey: string, errors: FieldErrors) =>
  errors[errorKey] ? { 'aria-invalid': true as const, 'aria-describedby': errorId(errorKey) } : {};

interface FieldProps {
  label: string;
  /** Id do rótulo, quando ele também dá nome à seção. */
  labelId?: string;
  hint?: ReactNode;
  /** Chave do erro, igual à do corpo da API (`customerName`, `deliveryAddress.street`). */
  errorKey: string;
  errors: FieldErrors;
}

function FieldShell({ label, labelId, hint, errorKey, errors, children }: FieldProps & { children: ReactNode }) {
  return (
    <label className="field">
      <span className="field-label" id={labelId}>
        {label}
      </span>
      {children}
      {hint && <span className="field-hint">{hint}</span>}
      <FieldError errorKey={errorKey} errors={errors} />
    </label>
  );
}

export function InputField({ label, labelId, hint, errorKey, errors, ...input }: FieldProps & ComponentProps<'input'>) {
  return (
    <FieldShell label={label} labelId={labelId} hint={hint} errorKey={errorKey} errors={errors}>
      <input className="input" {...input} {...invalidProps(errorKey, errors)} />
    </FieldShell>
  );
}

export function TextareaField({ label, labelId, hint, errorKey, errors, ...input }: FieldProps & ComponentProps<'textarea'>) {
  return (
    <FieldShell label={label} labelId={labelId} hint={hint} errorKey={errorKey} errors={errors}>
      <textarea className="textarea" {...input} {...invalidProps(errorKey, errors)} />
    </FieldShell>
  );
}

export function RadioOption({ children, ...input }: Omit<ComponentProps<'input'>, 'type'>) {
  return (
    <label className="option">
      <input type="radio" {...input} />
      <span className="option-body">{children}</span>
    </label>
  );
}
