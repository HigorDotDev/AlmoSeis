using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0014: CNPJ alfanumérico em `tenants.document_number` (ADR-0062 item 9).
[DbContext(typeof(AppDbContext))]
[Migration("20261217010000_AlphanumericCnpj")]
public sealed class AlphanumericCnpj : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0014_AlphanumericCnpj.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
