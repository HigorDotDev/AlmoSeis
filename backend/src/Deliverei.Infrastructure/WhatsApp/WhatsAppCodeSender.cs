using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Deliverei.Infrastructure.WhatsApp;

/// Código de uso único pelo WhatsApp (ADR-0062 item 6).
public interface IWhatsAppCodeSender
{
    /// `phoneNumber` em E.164. Falha de envio lança exceção sem o telefone nem o código na mensagem.
    Task SendCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken);
}

public sealed class WhatsAppDeliveryException(string message, Exception? inner = null) : Exception(message, inner);

internal sealed class LoggingWhatsAppCodeSender(ILogger<LoggingWhatsAppCodeSender> logger) : IWhatsAppCodeSender
{
    public Task SendCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken)
    {
        logger.LogInformation("Código de WhatsApp não enviado (WhatsApp:Provider None/Fake).");
        return Task.CompletedTask;
    }
}

/// API oficial (WhatsApp Cloud API): `POST /{versão}/{phone-number-id}/messages` com um modelo de autenticação. O código
/// vai no corpo e no botão "Copiar código", como a Meta exige nessa categoria.
internal sealed class CloudWhatsAppCodeSender(HttpClient http, IOptions<WhatsAppOptions> options) : IWhatsAppCodeSender
{
    public async Task SendCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken)
    {
        var cloud = options.Value.Cloud;
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{cloud.BaseUrl.TrimEnd('/')}/{cloud.GraphVersion}/{Uri.EscapeDataString(cloud.PhoneNumberId)}/messages")
        {
            Content = JsonContent.Create(new
            {
                messaging_product = "whatsapp",
                to = phoneNumber.TrimStart('+'),
                type = "template",
                template = new
                {
                    name = cloud.TemplateName,
                    language = new { code = cloud.LanguageCode },
                    components = new object[]
                    {
                        new { type = "body", parameters = new[] { new { type = "text", text = code } } },
                        new { type = "button", sub_type = "url", index = "0", parameters = new[] { new { type = "text", text = code } } },
                    },
                },
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cloud.AccessToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(cloud.TimeoutSeconds));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                // O corpo do erro da Meta pode repetir o telefone: só o status vai para a exceção.
                throw new WhatsAppDeliveryException($"A API do WhatsApp respondeu {(int)response.StatusCode}.");
            }
        }
        catch (HttpRequestException ex)
        {
            throw new WhatsAppDeliveryException("Falha de rede ao chamar a API do WhatsApp.", ex);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WhatsAppDeliveryException("A API do WhatsApp não respondeu no prazo.");
        }
    }
}
