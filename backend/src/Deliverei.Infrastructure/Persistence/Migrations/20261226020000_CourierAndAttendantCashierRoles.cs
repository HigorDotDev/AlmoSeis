using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0021: perfis atendente que recebe e entregador (ADR-0067).
[DbContext(typeof(AppDbContext))]
[Migration("20261226020000_CourierAndAttendantCashierRoles")]
public sealed class CourierAndAttendantCashierRoles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0021_CourierAndAttendantCashierRoles.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
