using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Deliverei.Infrastructure.Persistence.Migrations;

/// 05 §5.17, alteração 0013: confirmação de e-mail e celular antes do autocadastro (ADR-0062).
[DbContext(typeof(AppDbContext))]
[Migration("20261217000000_SignupVerifications")]
public sealed class SignupVerifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedSql.Read("0013_SignupVerifications.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Migrations do Deliverei são só para frente (expand/contract, docs/09-devops.md §9.4).");
}
