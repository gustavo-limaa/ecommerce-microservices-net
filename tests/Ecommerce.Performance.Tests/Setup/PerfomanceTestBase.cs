using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MySqlConnector;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformancePedido;

public abstract class PerformanceTestBase : IAsyncLifetime
{
    protected readonly HttpClient Client;
    protected readonly ITestOutputHelper Output;
    protected readonly IConfiguration Configuration;

    private string? _emailUsuarioTeste;

    protected PerformanceTestBase(Uri baseAddress, ITestOutputHelper output)
    {
        Output = output;
        Client = new HttpClient { BaseAddress = baseAddress };
        Configuration = new ConfigurationBuilder()
            .AddUserSecrets<PedidoPerformanceTests>(optional: true)
            .AddEnvironmentVariables()
            .Build();
    }

    public virtual async Task InitializeAsync()
    {
        var senhaAdmin = Configuration["PERF_TEST_PASSWORD"]
            ?? throw new InvalidOperationException("Senha de teste não configurada no User Secrets.");

        _emailUsuarioTeste = $"perf.admin.{Guid.NewGuid():N}@ecommerce.local";

        var registroDto = new
        {
            Nome = "Perf Admin",
            Email = _emailUsuarioTeste,
            Senha = senhaAdmin
        };

        using var respRegistro = await Client.PostAsJsonAsync("/api/auth/registrar", registroDto);
        if (respRegistro.StatusCode != HttpStatusCode.Created &&
            respRegistro.StatusCode != HttpStatusCode.Conflict &&
            respRegistro.StatusCode != HttpStatusCode.BadRequest)
        {
            respRegistro.EnsureSuccessStatusCode();
        }

        await PromoverParaAdminAsync(_emailUsuarioTeste);

        var loginDto = new
        {
            Email = _emailUsuarioTeste,
            Senha = senhaAdmin
        };

        using var respLogin = await Client.PostAsJsonAsync("/api/auth/login", loginDto);
        respLogin.EnsureSuccessStatusCode();

        var jsonLogin = await respLogin.Content.ReadAsStringAsync();
        var token = ExtrairTokenDoJson(jsonLogin)
            ?? throw new InvalidOperationException("Token não encontrado na resposta de /api/auth/login.");

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public virtual async Task DisposeAsync()
    {
        try
        {
            await RemoverUsuarioTesteAsync();
        }
        finally
        {
            Client.Dispose();
        }
    }

    private async Task RemoverUsuarioTesteAsync()
    {
        if (string.IsNullOrWhiteSpace(_emailUsuarioTeste))
            return;

        var connectionString = Configuration["ConnectionStrings:AuthConnection"];
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        try
        {
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();

            const string sql = "DELETE FROM Usuarios WHERE Email = @Email;";
            await using var command = new MySqlCommand(sql, connection);
            command.Parameters.AddWithValue("@Email", _emailUsuarioTeste);
            await command.ExecuteNonQueryAsync();
        }
        catch (MySqlException)
        {
            // Evita falhar no teardown se o banco já foi encerrado ou o registro já não existe.
        }
    }

    protected async Task PromoverParaAdminAsync(string email)
    {
        var connectionString = Configuration["ConnectionStrings:AuthConnection"]
            ?? throw new InvalidOperationException("ConnectionStrings:AuthConnection não configurada.");

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync();

        const string sql = "UPDATE Usuarios SET Perfil = 'Admin' WHERE Email = @Email;";
        await using var command = new MySqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Email", email);

        var afetadas = await command.ExecuteNonQueryAsync();
        if (afetadas == 0)
            throw new InvalidOperationException($"Usuário {email} não encontrado para promover a Admin.");
    }

    private static string? ExtrairTokenDoJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        foreach (var propName in new[] { "token", "Token", "accessToken", "AccessToken" })
        {
            if (root.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
                return prop.GetString();
        }

        return null;
    }

    protected async Task<string> MedirRotaComoTextoAsync(string rota, HttpMethod? metodo = null)
    {
        var httpMethod = metodo ?? HttpMethod.Get;
        using var request = new HttpRequestMessage(httpMethod, rota);

        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        using var response = await Client.SendAsync(request);
        cronometro.Stop();

        response.EnsureSuccessStatusCode();

        return $"{httpMethod.Method} {rota} -> {(int)response.StatusCode} ({cronometro.ElapsedMilliseconds} ms)";
    }

    protected async Task<string> MedirGetComoTextoAsync(string rota, int iteracoes = 3)
    {
        var tempos = new List<long>(iteracoes);

        for (var i = 0; i < iteracoes; i++)
        {
            var cronometro = System.Diagnostics.Stopwatch.StartNew();
            using var response = await Client.GetAsync(rota);
            cronometro.Stop();

            response.EnsureSuccessStatusCode();
            tempos.Add(cronometro.ElapsedMilliseconds);
        }

        var media = tempos.Average();
        return $"GET {rota} ({iteracoes}x) -> tempos: [{string.Join(", ", tempos)}] ms | média: {media:F2} ms";
    }

    protected sealed record ResultadoEscrita(
    string MetodoHttp,
    string Rota,
    double DuracaoMs,
    HttpResponseMessage Resposta);

    protected async Task<ResultadoEscrita> MedirChamadaEscritaAsync(
        HttpMethod metodoHttp,
        string rota,
        HttpContent conteudo)
    {
        using var request = new HttpRequestMessage(metodoHttp, rota)
        {
            Content = conteudo
        };

        var cronometro = Stopwatch.StartNew();
        var resposta = await Client.SendAsync(request);
        cronometro.Stop();

        return new ResultadoEscrita(
            MetodoHttp: metodoHttp.Method,
            Rota: rota,
            DuracaoMs: cronometro.Elapsed.TotalMilliseconds,
            Resposta: resposta);
    }
}