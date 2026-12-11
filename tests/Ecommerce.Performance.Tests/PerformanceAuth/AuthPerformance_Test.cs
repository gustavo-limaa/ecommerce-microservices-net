using Ecommerce.Performance.Tests.PerformancePedido;
using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformanceAuth
{
    public sealed class AuthPerformanceTests : PerformanceTestBase
    {
        public AuthPerformanceTests(ITestOutputHelper output)
            : base(new Uri("http://localhost:5000"), output)
        {
        }

        [Fact]
        public async Task HealthLive_DeveResponderRapido()
        {
            var resultado = await MedirGetComoTextoAsync("/health/live", iteracoes: 15);
            Output.WriteLine(resultado);
        }

        [Fact]
        public async Task HealthReady_DeveResponderRapido()
        {
            var resultado = await MedirGetComoTextoAsync("/health/ready", iteracoes: 15);
            Output.WriteLine(resultado);
        }
    }
}