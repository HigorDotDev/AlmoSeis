/**
 * Banner, foto de perfil e logo (ADR-0063): corta no centro, reduz, pede a URL e envia direto ao R2. Devolve a
 * `storageKey`, gravada depois com `PATCH /tenant`.
 */
import { tenantApi } from '@/api/endpoints/tenant';
import type { TenantImageKind } from '@/api/types';

/** Proporção (largura/altura) e largura final. A logo mantém a proporção e a transparência. */
export const IMAGE_SPECS: Record<TenantImageKind, { ratio: number | null; width: number; format: 'jpeg' | 'png' }> = {
  BANNER: { ratio: 3, width: 1800, format: 'jpeg' },
  PROFILE: { ratio: 1, width: 512, format: 'jpeg' },
  LOGO: { ratio: null, width: 600, format: 'png' },
};

/** Maior recorte central com a proporção pedida; `null` = já está na proporção. */
export function centerCrop(width: number, height: number, ratio: number): { originX: number; originY: number; width: number; height: number } | null {
  const target = width / height > ratio ? { w: Math.round(height * ratio), h: height } : { w: width, h: Math.round(width / ratio) };
  if (target.w === width && target.h === height) return null;
  return { originX: Math.floor((width - target.w) / 2), originY: Math.floor((height - target.h) / 2), width: target.w, height: target.h };
}

export async function uploadTenantImage(kind: TenantImageKind, uri: string): Promise<string> {
  const { ImageManipulator, SaveFormat } = await import('expo-image-manipulator');
  const spec = IMAGE_SPECS[kind];
  // Primeiro a imagem pronta (com a rotação da câmera aplicada): o tamanho dela é o que vale para o corte.
  const original = await ImageManipulator.manipulate(uri).renderAsync();
  const crop = spec.ratio ? centerCrop(original.width, original.height, spec.ratio) : null;
  const context = ImageManipulator.manipulate(original);
  if (crop) context.crop(crop);
  if ((crop?.width ?? original.width) > spec.width) context.resize({ width: spec.width });
  const rendered = await context.renderAsync();
  const saved = await rendered.saveAsync(spec.format === 'png' ? { format: SaveFormat.PNG } : { compress: 0.82, format: SaveFormat.JPEG });

  const blob = await (await fetch(saved.uri)).blob();
  const upload = (await tenantApi.imageUpload(kind, `image/${spec.format}`, blob.size)).data;
  const put = await fetch(upload.uploadUrl, { method: upload.method, headers: upload.headers, body: blob });
  if (!put.ok) throw new Error(`Falha no envio da imagem (${put.status}).`);
  return upload.storageKey;
}
