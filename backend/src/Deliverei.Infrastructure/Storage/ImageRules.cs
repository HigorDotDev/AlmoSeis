using System.Security.Cryptography;
using Deliverei.SharedKernel.Errors;

namespace Deliverei.Infrastructure.Storage;

/// Regras das imagens enviadas direto ao R2 (06 §6.4 e §6.5): JPEG, PNG ou WebP, até 2 MB.
public static class ImageRules
{
    public const long MaxBytes = 2 * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, string> Extensions = new Dictionary<string, string>
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    public static void EnsureAllowed(string? contentType, long sizeBytes, string typeField, string sizeField)
    {
        if (contentType is null || !Extensions.ContainsKey(contentType))
        {
            throw BusinessException.Validation(typeField, "Use uma imagem JPEG, PNG ou WebP.");
        }

        if (sizeBytes is <= 0 or > MaxBytes)
        {
            throw BusinessException.Validation(sizeField, "A imagem deve ter até 2 MB.");
        }
    }

    /// Chave nova a cada pedido: a imagem antiga continua válida até a nova ser gravada.
    public static string NewKey(string prefix, string contentType, DateTimeOffset now) =>
        $"{prefix}-{now:yyyyMMddHHmmss}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3))}.{Extensions[contentType]}";

    /// A URL pré-assinada não limita o tamanho: o objeto é conferido no bucket antes de a chave ser aceita.
    /// Sem R2 configurado (desenvolvimento e testes), não há o que conferir.
    public static async Task EnsureUploadedAsync(
        IObjectStorage storage, string key, string field, string missingMessage, CancellationToken cancellationToken)
    {
        if (!storage.IsConfigured)
        {
            return;
        }

        var stored = await storage.GetAsync(key, cancellationToken) ?? throw BusinessException.Validation(field, missingMessage);
        EnsureAllowed(stored.ContentType, stored.SizeBytes, field, field);
    }
}
