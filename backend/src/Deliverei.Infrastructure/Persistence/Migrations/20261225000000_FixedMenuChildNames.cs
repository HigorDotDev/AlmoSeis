using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0017: nome único dos filhos do cardápio fixo conferido no fim da transação (ADR-0056).
[DbContext(typeof(AppDbContext))]
[Migration("20261225000000_FixedMenuChildNames")]
public sealed class FixedMenuChildNames : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0017_FixedMenuChildNames.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
