import { useMutation, useQueryClient } from '@tanstack/react-query';

import { tenantApi } from '@/api/endpoints/tenant';
import { isApiError } from '@/api/errors';
import { qk } from '@/api/queryKeys';
import type { TenantImageKind, TenantPatch } from '@/api/types';

import { uploadTenantImage } from './imageUpload';

const fields: Record<TenantImageKind, keyof TenantPatch> = { BANNER: 'bannerImageKey', PROFILE: 'profileImageKey', LOGO: 'logoImageKey' };

/** Envia (ou, com `uri: null`, remove) uma imagem do estabelecimento. O `me` recarrega: o cabeçalho usa a foto e a logo. */
export function useSetTenantImage() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async ({ kind, uri, version }: { kind: TenantImageKind; uri: string | null; version: number }) => {
      const key = uri ? await uploadTenantImage(kind, uri) : null;
      return (await tenantApi.update({ [fields[kind]]: key }, version)).data;
    },
    onSuccess: (data) => {
      client.setQueryData(qk.tenant, data);
      void client.invalidateQueries({ queryKey: qk.me });
    },
    onError: (e) => {
      if (isApiError(e, 'VersionConflict')) void client.invalidateQueries({ queryKey: qk.tenant });
    },
  });
}
