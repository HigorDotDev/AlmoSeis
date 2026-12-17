using Deliverei.SharedKernel.Domain;
using Shouldly;

namespace Deliverei.UnitTests.SharedKernel;

public sealed class BrazilianDocumentTests
{
    [Theory]
    [InlineData("CPF", "52998224725")]
    [InlineData("CPF", "11144477735")]
    [InlineData("CNPJ", "11222333000181")]
    [InlineData("CNPJ", "12ABC34501DE35")] // exemplo do Serpro para o formato alfanumérico
    public void Valid_documents_pass(string type, string number) => BrazilianDocument.IsValid(type, number).ShouldBeTrue();

    [Theory]
    [InlineData("CPF", "52998224724")]
    [InlineData("CPF", "52998224735")]
    [InlineData("CPF", "11111111111")]
    [InlineData("CPF", "11222333000181")]
    [InlineData("CNPJ", "11222333000182")]
    [InlineData("CNPJ", "11222333000191")]
    [InlineData("CNPJ", "00000000000000")]
    [InlineData("CNPJ", "12ABC34501DE34")]
    [InlineData("CNPJ", "12ABC34501DEA5")]
    [InlineData("CNPJ", "12abc34501de35")] // quem chama normaliza antes
    [InlineData("CNPJ", "52998224725")]
    [InlineData("RG", "52998224725")]
    [InlineData("CNPJ", "")]
    [InlineData("CNPJ", null)]
    public void Invalid_documents_are_refused(string type, string? number) => BrazilianDocument.IsValid(type, number).ShouldBeFalse();
}
