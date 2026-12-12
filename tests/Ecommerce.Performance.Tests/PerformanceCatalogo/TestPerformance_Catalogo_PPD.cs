using Ecommerce.Performance.Tests.PerformancePedido;
using EcommerceDataTest;
using FluentAssertions;
using Microsoft.VisualStudio.TestPlatform.Utilities;
using MySqlConnector;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformanceCatalogo;

public sealed class TestPerformance_Catalogo_PPD : PerformanceTestBase
{
    public TestPerformance_Catalogo_PPD(ITestOutputHelper output)
        : base(new Uri("http://localhost:5000"), output)
    {
    }

    [Fact]
    public async Task Patch_Catalogo_produtos_DeveResponderDentroDoLimite()
    {
        Guid? categoriaSetupId = null;
        Guid? produtoCriadoId = null;

        try
        {
            var categoriaDto = DataFactory.CriarCategoriaDTOFaker.Generate();
            using var postCategoria = await Client.PostAsJsonAsync("/api/categorias", categoriaDto);
            postCategoria.EnsureSuccessStatusCode();

            var categoriaJson = await postCategoria.Content.ReadAsStringAsync();
            categoriaSetupId = ExtrairIdDoJson(categoriaJson);

            var produtoDto = DataFactory.CriarProdutoDTOFaker(categoriaSetupId!.Value).Generate();
            using var content = JsonContent.Create(produtoDto);

            var resultado = await MedirChamadaEscritaAsync(HttpMethod.Post, "/api/produtos", content);
            using var resposta = resultado.Resposta;

            Output.WriteLine($"[{resultado.MetodoHttp}] {resultado.Rota} -> {resultado.DuracaoMs:F2} ms | Status: {(int)resposta.StatusCode}");

            resposta.StatusCode.Should().Be(HttpStatusCode.Created);
            resultado.DuracaoMs.Should().BeLessThan(800);

            var produtoJson = await resposta.Content.ReadAsStringAsync();
            produtoCriadoId = ExtrairIdDoJson(produtoJson);
        }
        finally
        {
            if (produtoCriadoId.HasValue)
                await ExecutarDeletePorIdAsync("Produtos", produtoCriadoId.Value.ToString());

            if (categoriaSetupId.HasValue)
                await ExecutarDeletePorIdAsync("Categorias", categoriaSetupId.Value.ToString());
        }
    }

    [Fact]
    public async Task POST_Catalogo_categorias_DeveResponderDentroDoLimite()
    {
        var categoriaDto = DataFactory.CategoriaFaker.Generate();
        using var content = JsonContent.Create(categoriaDto);
        Guid? idCriado = null;

        try
        {
            var resultado = await MedirChamadaEscritaAsync(
                HttpMethod.Post, "/api/categorias", content);
            using var resposta = resultado.Resposta;

            Output.WriteLine($"[{resultado.MetodoHttp}] {resultado.Rota} -> {resultado.DuracaoMs:F2} ms | Status: {(int)resposta.StatusCode}");

            resposta.StatusCode.Should().Be(HttpStatusCode.Created);
            resultado.DuracaoMs.Should().BeLessThan(800);

            var json = await resposta.Content.ReadAsStringAsync();
            idCriado = ExtrairIdDoJson(json);
        }
        finally
        {
            if (idCriado.HasValue)
                await ExecutarDeletePorIdAsync("Categorias", idCriado.Value.ToString());
        }
    }

    [Fact]
    public async Task POST_Catalogo_estoque_DeveResponderDentroDoLimite()
    {
        Guid? categoriaSetupId = null;
        Guid? idCriado = null;

        try
        {
            var categoriaDto = DataFactory.CriarCategoriaDTOFaker.Generate();
            using var respCategoria = await Client.PostAsJsonAsync("/api/categorias", categoriaDto);
            respCategoria.EnsureSuccessStatusCode();

            var categoriaJson = await respCategoria.Content.ReadAsStringAsync();
            categoriaSetupId = ExtrairIdDoJson(categoriaJson);

            var estoqueDto = DataFactory.CriarProdutoDTOFaker(categoriaSetupId!.Value).Generate();
            using var content = JsonContent.Create(estoqueDto);

            var resultado = await MedirChamadaEscritaAsync(HttpMethod.Post, "/api/produtos", content);
            using var resposta = resultado.Resposta;

            Output.WriteLine($"[{resultado.MetodoHttp}] {resultado.Rota} -> {resultado.DuracaoMs:F2} ms | Status: {(int)resposta.StatusCode}");

            resposta.StatusCode.Should().Be(HttpStatusCode.Created);
            resultado.DuracaoMs.Should().BeLessThan(800);

            var json = await resposta.Content.ReadAsStringAsync();
            idCriado = ExtrairIdDoJson(json);

            using var patchContent = JsonContent.Create(new { Quantidade = 10 });
            var resultadoPatch = await MedirChamadaEscritaAsync(

                HttpMethod.Patch,
                $"/api/produtos/{idCriado}/estoque",
                patchContent);

            using var respostaPatch = resultadoPatch.Resposta;
            Output.WriteLine($"[{resultadoPatch.MetodoHttp}] {resultadoPatch.Rota} -> {resultadoPatch.DuracaoMs:F2} ms | Status: {(int)respostaPatch.StatusCode}");

            respostaPatch.StatusCode.Should().Be(HttpStatusCode.NoContent);
            resultadoPatch.DuracaoMs.Should().BeLessThan(800);
        }
        finally
        {
            if (idCriado.HasValue)
                await ExecutarDeletePorIdAsync("Produtos", idCriado.Value.ToString());

            if (categoriaSetupId.HasValue)
                await ExecutarDeletePorIdAsync("Categorias", categoriaSetupId.Value.ToString());
        }
    }

    private async Task ExecutarDeletePorIdAsync(string tabela, string id)
    {
        var connectionString = Configuration["ConnectionStrings:CatalogoConnection"];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Output.WriteLine($"[Cleanup] ConnectionStrings:CatalogoConnection não configurada para limpar {tabela}.");
            return;
        }

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();

        var sql = $"DELETE FROM {tabela} WHERE Id = @Id;";
        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);

        var linhasAfetadas = await command.ExecuteNonQueryAsync();
        Output.WriteLine($"[Cleanup] {tabela} (Id={id}) -> {linhasAfetadas} linha(s) removida(s).");
    }

    private static Guid? ExtrairIdDoJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("id", out var idProp) || root.TryGetProperty("Id", out idProp))
        {
            if (idProp.ValueKind == JsonValueKind.String && Guid.TryParse(idProp.GetString(), out var guid))
                return guid;
        }

        return null;
    }
}