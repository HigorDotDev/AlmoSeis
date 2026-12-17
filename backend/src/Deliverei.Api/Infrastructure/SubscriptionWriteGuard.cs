using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Billing.Contracts;
using Deliverei.SharedKernel.Errors;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Deliverei.Api.Infrastructure;

/// 07 §7.4 / ADR-0017 §6: escrita com assinatura SUSPENDED ou CANCELED → 402 SubscriptionInactive.
/// Fora do bloqueio: leituras, /auth, /admin e /webhooks. Suspenso ainda pode finalizar o fechamento em aberto.
internal sealed class SubscriptionWriteGuardFilter(ITenantContext tenant, ISubscriptionAccess subscriptions) : IAsyncActionFilter
{
    /// `/api/v1/public`: a página responde `409 StoreUnavailable` sem dizer o motivo (ADR-0045 item 16), no handler.
    /// `/api/v1/devices/push-token`: configuração do aparelho, não escrita do estabelecimento (ADR-0049).
    private static readonly string[] OpenPrefixes = ["/api/v1/auth", "/api/v1/admin", "/webhooks", "/api/v1/public", "/api/v1/devices/push-token"];

    /// Leituras por POST (o corpo leva dado pessoal que não pode ir na URL): contam como leitura (06 §6.8).
    private static readonly string[] ReadOnlyPosts = ["/api/v1/customers/lookup"];

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)
            || OpenPrefixes.Any(p => request.Path.StartsWithSegments(p))
            || ReadOnlyPosts.Any(p => request.Path.Equals(p, StringComparison.OrdinalIgnoreCase))
            || tenant.TenantId is not { } tenantId)
        {
            await next();
            return;
        }

        var state = await subscriptions.GetAsync(tenantId, context.HttpContext.RequestAborted);
        var finalizingWhileSuspended = state.Status == "SUSPENDED" && request.Path.StartsWithSegments("/api/v1/closing/finalize");
        if (!state.CanWrite && !finalizingWhileSuspended)
        {
            throw new BusinessException(
                ErrorCodes.SubscriptionInactive,
                extensions: new Dictionary<string, object?> { ["subscriptionStatus"] = state.Status });
        }

        await next();
    }
}
