using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Deliverei.Infrastructure.WhatsApp;

/// `WhatsApp:Provider` (ADR-0062 item 6). `None` (padrão): o celular não é confirmado por código. `Fake`: pede o código e só
/// registra em log (desenvolvimento). `Cloud`: API oficial da Meta.
public enum WhatsAppProvider
{
    None,
    Fake,
    Cloud,
}

/// Seção `WhatsApp` (07 §7.11). O token de acesso é segredo: variável de ambiente (`WhatsApp__Cloud__AccessToken`).
public sealed class WhatsAppOptions
{
    public const string Section = "WhatsApp";

    public WhatsAppProvider Provider { get; set; } = WhatsAppProvider.None;

    public WhatsAppCloudOptions Cloud { get; set; } = new();
}

public sealed class WhatsAppCloudOptions
{
    public string BaseUrl { get; set; } = "https://graph.facebook.com";

    public string GraphVersion { get; set; } = "v24.0";

    /// Id do número remetente no painel da Meta (não é o telefone).
    public string PhoneNumberId { get; set; } = string.Empty;

    public string AccessToken { get; set; } = string.Empty;

    /// Modelo da categoria **autenticação**, com botão "Copiar código", aprovado pela Meta.
    public string TemplateName { get; set; } = string.Empty;

    public string LanguageCode { get; set; } = "pt_BR";

    public int TimeoutSeconds { get; set; } = 10;
}

internal sealed class WhatsAppOptionsValidator(IHostEnvironment environment) : IValidateOptions<WhatsAppOptions>
{
    public ValidateOptionsResult Validate(string? name, WhatsAppOptions options)
    {
        var failures = new List<string>();
        if (environment.IsProduction() && options.Provider == WhatsAppProvider.Fake)
        {
            failures.Add("WhatsApp:Provider Fake não é permitido em produção: use None (sem código) ou Cloud.");
        }

        if (options.Provider == WhatsAppProvider.Cloud)
        {
            var cloud = options.Cloud;
            if (string.IsNullOrWhiteSpace(cloud.PhoneNumberId) || string.IsNullOrWhiteSpace(cloud.AccessToken) || string.IsNullOrWhiteSpace(cloud.TemplateName))
            {
                failures.Add("WhatsApp:Cloud:PhoneNumberId, AccessToken e TemplateName são obrigatórios com WhatsApp:Provider Cloud.");
            }

            if (!Uri.TryCreate(cloud.BaseUrl, UriKind.Absolute, out var url) || (environment.IsProduction() && url.Scheme != Uri.UriSchemeHttps))
            {
                failures.Add("WhatsApp:Cloud:BaseUrl precisa ser uma URL https.");
            }

            if (cloud.TimeoutSeconds is < 1 or > 60)
            {
                failures.Add("WhatsApp:Cloud:TimeoutSeconds entre 1 e 60.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
