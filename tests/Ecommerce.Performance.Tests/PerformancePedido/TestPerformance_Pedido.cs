using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformancePedido;

public sealed class PedidoPerformanceTests : PerformanceTestBase
{
    public PedidoPerformanceTests(ITestOutputHelper output)
        : base(new Uri("http://localhost:5000"), output)
    {
    }

    [Fact]
    public async Task HealthLive_DeveResponderRapido()
    {
        var resultado = await MedirRotaComoTextoAsync("/health/live", HttpMethod.Get);
        Output.WriteLine(resultado);
    }

    [Fact]
    public async Task HealthReady_DeveResponderRapido()
    {
        var resultado = await MedirGetComoTextoAsync("/health/ready", iteracoes: 15);
        Output.WriteLine(resultado);
    }

    [Fact]
    public async Task MedirGet_ProdutosSincronizados()
    {
        var resultado = await MedirGetComoTextoAsync("/api/produtossincronizados", iteracoes: 3);
        Output.WriteLine(resultado);
    }

    [Fact]
    public async Task MedirGet_DeveExibirTemposDaRota()
    {
        var resultado = await MedirGetComoTextoAsync("/api/pedidos", iteracoes: 3);
        Output.WriteLine(resultado);
    }
}