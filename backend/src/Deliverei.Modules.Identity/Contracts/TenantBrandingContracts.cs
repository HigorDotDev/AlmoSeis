namespace Deliverei.Modules.Identity.Contracts;

/// Personalização do estabelecimento (ADR-0063). Banner e perfil aparecem na página de pedidos; perfil e logo, no app.
public enum TenantImageKind
{
    Banner,
    Profile,
    Logo,
}

/// POST /tenant/images/upload (06 §6.4): URL pré-assinada. A imagem só vale depois do `PATCH /tenant`.
public sealed record TenantImageUploadRequest(TenantImageKind? Kind, string? ContentType, long SizeBytes);

public sealed record RequestTenantImageUploadCommand(TenantImageUploadRequest Request);

public sealed record TenantImageUploadDto(
    string UploadUrl, string Method, IReadOnlyDictionary<string, string> Headers, string StorageKey, DateTimeOffset ExpiresAt);

public sealed record TenantBrandingDto(string? BannerUrl, string? ProfileImageUrl, string? LogoUrl);

/// Imagens do tenant da sessão, para a página de pedidos.
public interface ITenantBrandingReader
{
    Task<TenantBrandingDto> GetAsync(CancellationToken cancellationToken);
}
