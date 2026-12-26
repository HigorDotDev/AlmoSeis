using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0020: o à la carte do fechamento por salão, delivery e retirada (ADR-0058 item 13).
[DbContext(typeof(AppDbContext))]
[Migration("20261226010000_ClosingALaCarteByFulfillment")]
public sealed class ClosingALaCarteByFulfillment : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0020_ClosingALaCarteByFulfillment.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
