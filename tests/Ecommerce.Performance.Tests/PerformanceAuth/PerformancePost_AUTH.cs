using Ecommerce.Performance.Tests.PerformancePedido;
using EcommerceDataTest;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using MySqlConnector;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Security.Permissions;
using System.Text;
using System.Threading.Tasks;
using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformanceAuth;

public sealed class PerformancePost_AUTH : PerformanceTestBase
{
    public PerformancePost_AUTH(ITestOutputHelper output)
        : base(new Uri("http://localhost:5000"), output)
    {
    }

    [Fact]
    public async Task Post_Login_Usuario_admin()
    {
        Output.WriteLine("Usuário admin inicializado e autenticado pela PerformanceTestBase.");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Post_Registrar_DeveCriarDentroDoLimite_ELimparForaDoCronometro()
    {
        var registerDto = DataFactory.RegistroUsuarioDtoFaker.Generate();
        using var content = JsonContent.Create(registerDto);

        try
        {
            var resultado = await MedirChamadaEscritaAsync(HttpMethod.Post, "/api/auth/registrar", content);
            using var resposta = resultado.Resposta;

            Output.WriteLine($"[{resultado.MetodoHttp}] {resultado.Rota} -> {resultado.DuracaoMs:F2} ms | Status: {(int)resposta.StatusCode}");

            resposta.StatusCode.Should().Be(HttpStatusCode.Created);
            resultado.DuracaoMs.Should().BeLessThan(1000);
        }
        finally
        {
            await LimparUsuarioPorEmailAsync(registerDto.Email);
        }
    }

    private async Task LimparUsuarioPorEmailAsync(string email)
    {
        var connectionString = Configuration["ConnectionStrings:AuthConnection"];
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();

        const string sql = "DELETE FROM Usuarios WHERE Email = @Email;";
        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Email", email);

        await command.ExecuteNonQueryAsync();
    }
}