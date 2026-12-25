import type { ApiResult } from './client';
import type { ImageUpload } from './types';

/** Envio de um arquivo já pronto (08 §8.10): pede a URL ao servidor → `PUT` direto no R2 → devolve a `storageKey`. */
export async function uploadImageFile(fileUri: string, contentType: string, requestUpload: (contentType: string, sizeBytes: number) => Promise<ApiResult<ImageUpload>>): Promise<string> {
  const blob = await (await fetch(fileUri)).blob();
  const upload = (await requestUpload(contentType, blob.size)).data;
  const put = await fetch(upload.uploadUrl, { method: upload.method, headers: upload.headers, body: blob });
  if (!put.ok) throw new Error(`Falha no envio da imagem (${put.status}).`);
  return upload.storageKey;
}
