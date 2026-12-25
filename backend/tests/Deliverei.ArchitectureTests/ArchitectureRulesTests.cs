using System.Reflection;
using System.Text.RegularExpressions;
using Deliverei.SharedKernel.Domain;
using NetArchTest.Rules;
using Shouldly;

namespace Deliverei.ArchitectureTests;

/// Regras de 07 §7.12. Cada regra cita o motivo; ao falhar, a mensagem lista os tipos culpados.
public sealed class ArchitectureRulesTests
{
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(Entity).Assembly,                                         // SharedKernel
        typeof(Deliverei.Infrastructure.DependencyInjection).Assembly,    // Infrastructure
        .. Directory.GetFiles(AppContext.BaseDirectory, "Deliverei.Modules.*.dll").Select(Assembly.LoadFrom),
        typeof(Program).Assembly,                                        // Api
    ];

    private static IEnumerable<Assembly> ModuleAssemblies =>
        ProductionAssemblies.Where(a => a.GetName().Name!.StartsWith("Deliverei.Modules.", StringComparison.Ordinal));

    [Fact]
    public void Rule1_domain_does_not_depend_on_ef_aspnet_or_infrastructure()
    {
        var result = Types.InAssemblies(ProductionAssemblies)
            .That().ResideInNamespaceMatching(@"^Deliverei\.(SharedKernel|Modules\.\w+)\.Domain")
            .ShouldNot().HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Deliverei.Infrastructure")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Failing(result));
    }

    [Fact]
    public void Rule2_modules_only_use_contracts_of_other_modules()
    {
        foreach (var module in ModuleAssemblies)
        {
            var name = module.GetName().Name!;
            var others = ModuleAssemblies.Select(a => a.GetName().Name!).Where(n => n != name).ToArray();
            if (others.Length == 0)
            {
                continue;
            }

            var forbidden = others.SelectMany(o => new[] { o + ".Domain", o + ".Application", o + ".Infrastructure" }).ToArray();
            var result = Types.InAssembly(module).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();
            result.IsSuccessful.ShouldBeTrue($"{name}: {Failing(result)}");
        }
    }

    [Fact]
    public void Rule3_controllers_do_not_touch_dbcontext_or_domain()
    {
        string[] forbidden =
        [
            "Deliverei.Infrastructure.Persistence",
            .. ModuleAssemblies.Select(a => a.GetName().Name + ".Domain"),
        ];

        var result = Types.InAssembly(typeof(Program).Assembly)
            .That().HaveNameEndingWith("Controller")
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Failing(result));
    }

    [Fact]
    public void Rule4_no_direct_clock_access_in_source()
    {
        // Análise de fonte: mais simples e confiável que IL para este caso.
        var src = FindRepoDirectory("backend", "src");
        var offenders = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bDateTime(Offset)?\.(Now|UtcNow|Today)\b"))
            .ToList();

        offenders.ShouldBeEmpty("Use TimeProvider injetado (02-padroes §2.2).");
    }

    [Fact]
    public void Rule5_platform_context_only_in_allowed_places()
    {
        // Jobs de plataforma (`*.Jobs`) só acham candidatos entre tenants; a escrita é no contexto do tenant (07 §7.12).
        var result = Types.InAssemblies(ModuleAssemblies)
            .That().DoNotResideInNamespaceMatching(@"^Deliverei\.Modules\.((Billing|Sync)\.|\w+\.Jobs$)")
            .ShouldNot().HaveDependencyOn("Deliverei.Infrastructure.Persistence.PlatformDbContext")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Failing(result));
    }

    /// `IgnoreQueryFilters` desliga a primeira barreira de tenant (ADR-0026): cada uso é uma exceção documentada (07 §7.13),
    /// em que a RLS libera as linhas por outra política e a consulta filtra o dono explicitamente. Uso novo entra aqui.
    private static readonly Dictionary<string, int> QueryFilterExceptions = new()
    {
        ["Deliverei.Modules.Identity/Application/AuthSessionIssuer.cs"] = 2, // vínculos do próprio usuário (app.user_id)
        ["Deliverei.Modules.Identity/Application/ManagementHandlers.cs"] = 1, // convite pelo código (invitation_by_code)
    };

    [Fact]
    public void Rule5_query_filters_are_ignored_only_in_the_documented_places()
    {
        var src = FindRepoDirectory("backend", "src");
        var uses = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(f => (File: Path.GetRelativePath(src, f).Replace('\\', '/'), Count: Regex.Count(File.ReadAllText(f), @"\.IgnoreQueryFilters\(")))
            .Where(x => x.Count > 0)
            .ToDictionary(x => x.File, x => x.Count);

        uses.ShouldBe(QueryFilterExceptions, ignoreOrder: true);
    }

    /// Toda ação declara quem pode chamar: `[HasPermission]`/`[Authorize]` ou, de propósito, `[AllowAnonymous]`, na ação
    /// ou no controller. Sem isso, uma rota esquecida ficaria pública em silêncio.
    [Fact]
    public void Rule7_every_action_declares_its_authorization()
    {
        static bool Declares(MemberInfo member) => member.GetCustomAttributes(inherit: true)
            .Any(a => a is Microsoft.AspNetCore.Authorization.IAuthorizeData or Microsoft.AspNetCore.Authorization.IAllowAnonymous);

        var actions = typeof(Program).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any())
                .Select(m => (Controller: t, Action: m)))
            .ToList();
        actions.ShouldNotBeEmpty();

        actions.Where(x => !Declares(x.Controller) && !Declares(x.Action))
            .Select(x => $"{x.Controller.Name}.{x.Action.Name}")
            .ShouldBeEmpty("Marque com [HasPermission], [Authorize] ou [AllowAnonymous].");
    }

    /// Tabelas sem RLS de tenant por decisão documentada (05 §5.12, grupo 4): ficam fora da regra.
    private static readonly string[] TenantRuleExceptions =
    [
        "Deliverei.Modules.Identity.Domain.RefreshToken", // identidade: acessada só pelo módulo Identity
        "Deliverei.Modules.Billing.Domain.TrialClaim",    // plataforma: hash de documento, sem dados de tenant
    ];

    [Fact]
    public void Rule6_domain_entities_with_tenant_id_implement_ITenantOwned()
    {
        var offenders = ProductionAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && t.Namespace?.EndsWith(".Domain", StringComparison.Ordinal) == true)
            .Where(t => t.GetProperty("TenantId")?.PropertyType == typeof(Guid))
            .Where(t => !typeof(ITenantOwned).IsAssignableFrom(t))
            .Where(t => !typeof(IDomainEvent).IsAssignableFrom(t)) // eventos carregam o tenant, mas não são gravados
            .Select(t => t.FullName!)
            .Except(TenantRuleExceptions)
            .ToList();

        offenders.ShouldBeEmpty();
    }

    /// ADR-0053 §3.4: cookie de sessão só é lido depois da checagem de `Origin`. A API inteira lê cookie da requisição
    /// num único lugar, `WebSession.ReadCookie`, que chama `EnsureAllowedOrigin` antes; qualquer outra leitura
    /// (`Request.Cookies`, header `Cookie`) numa ação, filtro ou middleware falha aqui. Escrever cookie
    /// (`Response.Cookies.Append/Delete`) é livre.
    [Fact]
    public void Rule8_request_cookies_are_read_only_through_the_origin_checked_helper()
    {
        var src = FindRepoDirectory("backend", "src");
        var read = new Regex(@"\.Cookies\b(?!\s*\.\s*(Append|Delete)\b)|\bHeaders\s*\.\s*Cookie\b|\bHeaderNames\s*\.\s*Cookie\b|\[\s*""Cookie""\s*\]|\bIRequestCookieCollection\b|\bRequestCookieCollection\b");
        var helperFile = Path.Combine("Deliverei.Api", "Infrastructure", "WebSession.cs");

        var offenders = new List<string>();
        foreach (var file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                         && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            var matches = read.Matches(text);
            if (matches.Count == 0)
            {
                continue;
            }

            if (!file.EndsWith(helperFile, StringComparison.Ordinal))
            {
                offenders.Add($"{Path.GetRelativePath(src, file)}: {string.Join(", ", matches.Select(m => m.Value))}");
                continue;
            }

            // No WebSession, toda leitura fica dentro do ReadCookie, e o ReadCookie confere o Origin.
            var start = text.IndexOf("static string? ReadCookie(", StringComparison.Ordinal);
            var end = start < 0 ? -1 : text.IndexOf("\n    }\n", start, StringComparison.Ordinal);
            if (start < 0 || end < 0 || !text[start..end].Contains("EnsureAllowedOrigin(request);", StringComparison.Ordinal))
            {
                offenders.Add($"{helperFile}: ReadCookie ausente ou sem EnsureAllowedOrigin");
                continue;
            }

            offenders.AddRange(matches.Where(m => m.Index < start || m.Index > end).Select(m => $"{helperFile}: '{m.Value}' fora do ReadCookie"));
        }

        offenders.ShouldBeEmpty("Leia cookie só por WebSession.RefreshToken/DeviceSecret (ADR-0053 §3.4, 07 §7.12).");
    }

    /// ADR-0045 item 7: os controllers públicos (`Deliverei.Api.Controllers.Public`, rotas `/api/v1/public/*`) só chamam
    /// handlers marcados com `IPublicHandler`, e todo handler público existe só para eles.
    [Fact]
    public void Rule9_public_controllers_only_call_public_handlers()
    {
        var handlerInterfaces = new[] { typeof(Deliverei.SharedKernel.Application.ICommandHandler<,>), typeof(Deliverei.SharedKernel.Application.IQueryHandler<,>) };
        bool IsHandler(Type t) => t.IsGenericType && handlerInterfaces.Contains(t.GetGenericTypeDefinition());

        var implementations = ModuleAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && !t.IsGenericTypeDefinition)
            .SelectMany(t => t.GetInterfaces().Where(IsHandler).Select(i => (Service: i, Implementation: t)))
            .ToList();

        var publicControllers = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Namespace == "Deliverei.Api.Controllers.Public" && t.Name.EndsWith("Controller", StringComparison.Ordinal))
            .ToList();
        publicControllers.ShouldNotBeEmpty();

        var used = publicControllers
            .SelectMany(c => c.GetMethods().SelectMany(m => m.GetParameters()).Concat(c.GetConstructors().SelectMany(k => k.GetParameters())))
            .Select(p => p.ParameterType)
            .Where(IsHandler)
            .Distinct()
            .ToList();
        used.ShouldNotBeEmpty();

        var offenders = used
            .SelectMany(service => implementations.Where(i => i.Service == service).Select(i => i.Implementation)
                .DefaultIfEmpty(null).Select(impl => (service, impl)))
            .Where(x => x.impl is null || !typeof(Deliverei.SharedKernel.Application.IPublicHandler).IsAssignableFrom(x.impl))
            .Select(x => $"{x.service.Name}<{string.Join(",", x.service.GetGenericArguments().Select(g => g.Name))}> → {x.impl?.Name ?? "sem implementação"}")
            .ToList();
        offenders.ShouldBeEmpty("Controller público só chama handler IPublicHandler (ADR-0045 item 7).");

        var orphan = implementations.Where(i => typeof(Deliverei.SharedKernel.Application.IPublicHandler).IsAssignableFrom(i.Implementation) && !used.Contains(i.Service))
            .Select(i => i.Implementation.Name)
            .ToList();
        orphan.ShouldBeEmpty("Handler público fora dos controllers públicos.");
    }

    /// ADR-0054 itens 7 e 13: o que muda o funcionamento é o **módulo** (`ITenantModules`), nunca o comportamento nem o
    /// rótulo. Fora do Identity (dono das tabelas e do `/auth/me`) nenhum tipo depende de `EstablishmentBehavior` nem de
    /// `EstablishmentLabel`; dentro dele, rótulo só no agregado do tenant, no cadastro, no `PATCH /tenant` e nas respostas.
    /// Exceção do ADR-0064 item 6: o rótulo escolhe as **sugestões** do banco de itens prontos. Só a lista e a consulta
    /// (nunca o comportamento, nem a importação, que grava).
    [Fact]
    public void Rule10_business_rules_ask_for_modules_never_for_behavior_or_label()
    {
        const string behavior = "Deliverei.SharedKernel.Security.EstablishmentBehavior";
        const string label = "Deliverei.Modules.Identity.Contracts.EstablishmentLabel";

        var outside = Types.InAssemblies([.. ModuleAssemblies.Where(a => a.GetName().Name != "Deliverei.Modules.Identity"), typeof(Program).Assembly])
            .That().DoNotHaveNameMatching(@"^(StarterItem|StarterCatalog|GetStarterItemsQueryHandler)$")
            .ShouldNot().HaveDependencyOnAny(behavior, label)
            .GetResult();
        outside.IsSuccessful.ShouldBeTrue(Failing(outside));

        var suggestions = Types.InAssemblies(ModuleAssemblies)
            .That().HaveNameMatching(@"^(StarterItem|StarterCatalog|GetStarterItemsQueryHandler)$")
            .ShouldNot().HaveDependencyOn(behavior)
            .GetResult();
        suggestions.IsSuccessful.ShouldBeTrue(Failing(suggestions));

        var identity = ModuleAssemblies.Single(a => a.GetName().Name == "Deliverei.Modules.Identity");
        var readers = Types.InAssembly(identity)
            .That().DoNotResideInNamespace("Deliverei.Modules.Identity.Contracts")
            .And().DoNotHaveNameMatching(@"^(Tenant|TenantLabel|TenantModulesChanged|SignUpHandler|SignUpCommandValidator|UpdateTenantHandler|AddTenantBehaviorHandler|AuthSessionIssuer|ManagementDtos|IdentityModelConfiguration|TenantLabelsReader)$")
            .And().DoNotHaveNameMatching("^<") // closures e tipos gerados dos métodos acima
            .ShouldNot().HaveDependencyOn(label)
            .GetResult();
        readers.IsSuccessful.ShouldBeTrue(Failing(readers));
    }

    private static string Failing(NetArchTest.Rules.TestResult result) =>
        result.IsSuccessful ? string.Empty : "Violações: " + string.Join(", ", result.FailingTypeNames ?? []);

    /// Sobe a partir da saída do build e, se ela estiver fora do repositório (`--artifacts-path`), a partir deste arquivo-fonte.
    private static string FindRepoDirectory(params string[] parts) =>
        FindUp(AppContext.BaseDirectory, parts) ?? FindUp(Path.GetDirectoryName(SourceFile())!, parts)
        ?? throw new DirectoryNotFoundException(string.Join('/', parts));

    private static string? FindUp(string start, string[] parts)
    {
        var dir = new DirectoryInfo(start);
        while (dir is not null && !Directory.Exists(Path.Combine([dir.FullName, .. parts])))
        {
            dir = dir.Parent;
        }

        return dir is null ? null : Path.Combine([dir.FullName, .. parts]);
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
