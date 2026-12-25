using System.Buffers.Text;
using Deliverei.SharedKernel.Errors;

namespace Deliverei.SharedKernel.Application;

/// Paginação por cursor opaco (06 §6.0): base64url do último id (UUID v7) da página.
public static class Paging
{
    public const int MaxLimit = 100;

    public static void EnsureLimit(int limit)
    {
        if (limit is < 1 or > MaxLimit)
        {
            throw BusinessException.Validation("limit", $"Use um limite entre 1 e {MaxLimit}.");
        }
    }

    public static string EncodeCursor(Guid id) => Base64Url.EncodeToString(id.ToByteArray());

    public static Guid DecodeCursor(string cursor)
    {
        try
        {
            var bytes = Base64Url.DecodeFromChars(cursor);
            return bytes.Length == 16 ? new Guid(bytes) : throw new FormatException();
        }
        catch (FormatException)
        {
            throw new BusinessException(ErrorCodes.MalformedRequest, "Cursor inválido.");
        }
    }

    /// Texto do usuário dentro de um `LIKE`/`ILIKE`.
    public static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
