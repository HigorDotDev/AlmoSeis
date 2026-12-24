using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0016: foto de tipo de bebida, sabor e opção de adicional (ADR-0064).
[DbContext(typeof(AppDbContext))]
[Migration("20261224000000_FixedMenuPhotos")]
public sealed class FixedMenuPhotos : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0016_FixedMenuPhotos.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
