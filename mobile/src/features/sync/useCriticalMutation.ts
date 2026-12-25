/**
 * Hook das escritas [I]/[M] (08 §8.5). A tela confirma (ConfirmDialog) e chama `run(vars)`; o hook cuida da
 * chave, da pendência, do resultado desconhecido e do conflito de versão.
 */
import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useRef, useState } from 'react';

import type { ApiResult } from '@/api/client';
import { sendCritical, type CriticalRequest } from '@/api/critical';
import { ApiError, errorMessage } from '@/api/errors';
import { useConnectivity } from '@/stores/connectivity';
import { usePendingOps } from '@/stores/pendingOps';
import { useSession } from '@/stores/session';
import { toast } from '@/stores/toast';

import { invalidateForPath, queryOperation, requestOf, resolveUnknown, runCritical, type CriticalOutcome } from './operations';
import { pendingOpsRepo } from '@/db/pendingOpsRepo';

/** Entre tentativas de descobrir o desfecho, com rede. */
const RETRY_MS = 10_000;

export type CriticalState = 'idle' | 'sending' | 'unknown' | 'failed';

/**
 * `ignored`: já havia uma execução deste mesmo hook em andamento (Enter repetido, toque duplo); nada foi
 * enviado e quem chamou não deve mudar a tela, porque a primeira execução ainda vai devolver o desfecho.
 */
export type RunOutcome<T> = CriticalOutcome<T> | { kind: 'ignored' };

export interface CriticalMutationOptions<TVars, TResult> {
  request: (vars: TVars) => CriticalRequest;
  describe: (vars: TVars) => string;
  /**
   * Resposta 2xx: atualize o cache com o recurso devolvido (a próxima escrita já usa a versão nova). Vale também quando
   * a resposta se perdeu e a operação foi confirmada depois.
   */
  onConfirmed?: (result: TResult, vars: TVars, version: number | null) => void;
  /** Devolva `true` quando a tela já trata a recusa (ex.: pede confirmação) e a mensagem de erro não deve aparecer. */
  onRejected?: (error: ApiError, vars: TVars) => boolean | void;
  onConflict?: (current: unknown, error: ApiError, vars: TVars) => void;
  successMessage?: (result: TResult, vars: TVars) => string | null;
  draftId?: string | null;
  idempotent?: boolean;
}

export function useCriticalMutation<TVars, TResult>(options: CriticalMutationOptions<TVars, TResult>) {
  const queryClient = useQueryClient();
  const tenantId = useSession((s) => s.me?.tenant.id);
  const employeeId = useSession((s) => s.me?.employee.id);
  const online = useConnectivity((s) => s.online);
  const [state, setState] = useState<CriticalState>('idle');
  const [error, setError] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  // Operação sem desfecho desta tela. `request` e `vars` ficam aqui porque a pendência gravada some quando se resolve.
  const pending = useRef<{ key: string; request: CriticalRequest; vars: TVars } | null>(null);
  const [pendingKey, setPendingKey] = useState<string | null>(null);
  const track = useCallback((p: { key: string; request: CriticalRequest; vars: TVars } | null) => {
    pending.current = p;
    setPendingKey(p?.key ?? null);
  }, []);
  const resolving = useRef(false);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  // Trava síncrona: o `state` do React só muda no próximo render, então dois `run` no mesmo tick passariam.
  const running = useRef(false);
  const optionsRef = useRef(options);
  useEffect(() => {
    optionsRef.current = options;
  });

  const confirm = useCallback((result: ApiResult<TResult>, vars: TVars) => {
    track(null);
    setState('idle');
    setError(null);
    optionsRef.current.onConfirmed?.(result.data, vars, result.version);
    const message = optionsRef.current.successMessage?.(result.data, vars);
    if (message) toast(message);
  }, [track]);

  /** Passo 4 (08 §8.5): descobre o que houve com a operação sem resposta. */
  const resolve = useCallback(async () => {
    const p = pending.current;
    if (!p || resolving.current) return;
    resolving.current = true;
    try {
      const op = await pendingOpsRepo.get(p.key);
      // Sem a pendência gravada, ela foi resolvida em outro lugar (sincronização ou "Rascunhos e pendências").
      const kind = op ? (await resolveUnknown(op)).kind : await outcomeOf(p.key);
      if (kind === 'completed') {
        invalidateForPath(queryClient, p.request.path);
        // Saiu da tela enquanto verificava: a lista já recarrega, e o `onConfirmed` navegaria a tela errada.
        if (!mounted.current) return;
        try {
          // A mesma chave devolve a resposta guardada, sem executar de novo (ADR-0033): a tela segue como se ela não
          // tivesse se perdido.
          const replay = await sendCritical<TResult>(p.request, p.key);
          if (mounted.current) confirm(replay, p.vars);
        } catch (e) {
          if (!(e instanceof ApiError) || e.status >= 500) return; // sem rede: tenta de novo
          track(null);
          setState('idle');
          setError('O servidor confirmou a operação, mas não devolveu o resultado. Confira antes de repetir.');
        }
      } else if (kind === 'failed') {
        setState('failed');
        setError('A operação não chegou ao servidor. Reenvie em "Rascunhos e pendências".');
      } else if (kind === 'expired') {
        setState('failed');
        setError('Pendência antiga: confira no histórico se ela entrou.');
      } else if (kind === 'discarded') {
        track(null);
        setState('idle');
        setError(null);
      }
    } finally {
      resolving.current = false;
    }
  }, [queryClient, confirm, track]);

  const tracked = usePendingOps((s) => s.ops.some((o) => o.idempotencyKey === pendingKey));

  // Resolve na hora se online, a cada reconexão, quando a pendência some da lista e de tempos em tempos.
  useEffect(() => {
    if (!online || !(state === 'unknown' || (state === 'failed' && !tracked))) return;
    void resolve();
    const timer = setInterval(() => void resolve(), RETRY_MS);
    return () => clearInterval(timer);
  }, [online, state, tracked, resolve]);

  const execute = useCallback(
    async (vars: TVars): Promise<RunOutcome<TResult>> => {
      const o = optionsRef.current;
      if (!tenantId || !employeeId) throw new Error('Sem sessão.');
      // Resultado desconhecido nesta tela: confirmar de novo nunca gera outra chave (02 §2.3, RN-009.9).
      if (pending.current) {
        const op = await pendingOpsRepo.get(pending.current.key);
        if (op) return { kind: 'blocked', op };
        // Resolvida em outro lugar: confirmada ou ainda sem resposta, nada a enviar; descartada pela pessoa, é uma nova.
        if ((await outcomeOf(pending.current.key)) !== 'discarded') {
          await resolve();
          return { kind: 'ignored' };
        }
        track(null);
      }
      const request = o.request(vars);
      setState('sending');
      setError(null);
      setFieldErrors({});
      const outcome = await runCritical<TResult>({
        tenantId,
        employeeId,
        request,
        description: o.describe(vars),
        draftId: o.draftId,
        idempotent: o.idempotent,
      });
      switch (outcome.kind) {
        case 'confirmed':
          confirm(outcome.result, vars);
          break;
        case 'rejected':
          setState('idle');
          setFieldErrors(outcome.error.errors);
          setError(o.onRejected?.(outcome.error, vars) === true ? null : errorMessage(outcome.error));
          break;
        case 'conflict':
          setState('idle');
          o.onConflict?.(outcome.current, outcome.error, vars);
          if (!o.onConflict) setError('O registro foi alterado por outra pessoa. Confira e refaça.');
          break;
        case 'unknown':
          if (outcome.key) {
            track({ key: outcome.key, request, vars });
            setState('unknown');
          } else {
            // Só [M]: o If-Match impede aplicar duas vezes. Recarrega e deixa a pessoa conferir.
            setState('idle');
            invalidateForPath(queryClient, request.path);
            setError('Sem resposta do servidor. Confira se a alteração entrou e tente de novo.');
          }
          break;
        case 'blocked':
          // Pendência de antes (outra visita à tela ou app reaberto): acompanha a mesma chave.
          track({ key: outcome.op.idempotencyKey, request: requestOf(outcome.op), vars });
          setState(outcome.op.status === 'FAILED' ? 'failed' : 'unknown');
          setError(outcome.op.status === 'FAILED' ? 'Há uma operação igual não enviada. Veja em "Rascunhos e pendências".' : null);
          break;
      }
      return outcome;
    },
    [tenantId, employeeId, queryClient, confirm, resolve, track],
  );

  const run = useCallback(
    async (vars: TVars): Promise<RunOutcome<TResult>> => {
      if (running.current) return { kind: 'ignored' };
      running.current = true;
      try {
        return await execute(vars);
      } finally {
        running.current = false;
      }
    },
    [execute],
  );

  const reset = useCallback(() => {
    setState('idle');
    setError(null);
    setFieldErrors({});
  }, []);

  // `busy`: enviando ou sem saber o desfecho, o botão de confirmar fica travado. Não enviada (`failed`): dá para sair ou
  // tocar de novo, e o `run` responde com a mesma pendência, nunca com outra chave.
  const busy = state === 'sending' || state === 'unknown';
  return {
    run,
    state,
    error,
    fieldErrors,
    reset,
    busy,
    /** Para o `ConfirmDialog`: só o envio em andamento prende a pessoa no diálogo. */
    dialog: {
      loading: busy,
      canLeave: state !== 'sending',
      warning: state === 'unknown' ? 'Não sabemos se a operação foi registrada. Verificando…' : error,
    },
  };
}

/** Uma chave que já não está na lista local: `discarded` = o servidor nunca a viu. */
async function outcomeOf(key: string): Promise<'completed' | 'discarded' | 'stillUnknown'> {
  const info = await queryOperation(key);
  if (!info) return 'stillUnknown';
  return info.status === 'COMPLETED' ? 'completed' : 'discarded';
}
