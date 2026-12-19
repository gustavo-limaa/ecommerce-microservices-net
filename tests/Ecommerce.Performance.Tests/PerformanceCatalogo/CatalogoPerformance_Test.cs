using Ecommerce.Performance.Tests.PerformancePedido;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit.Abstractions;

namespace Ecommerce.Performance.Tests.PerformanceCatalogo
{
    public sealed class CatalogoPerformanceTests : PerformanceTestBase
    {
        public CatalogoPerformanceTests(ITestOutputHelper output)
            : base(new Uri("http://localhost:5000"), output)
        {
        }

        [Fact]
        public async Task GetCatalogo_DeveResponderDentroDoLimite()
        {
            var resultado = await MedirGetComoTextoAsync("/api/produtos", iteracoes: 1);
            Output.WriteLine(resultado);
        }

        [Fact]
        public async Task GetCatalogoPorId_DeveResponderDentroDoLimite()
        {
            var resultado = await MedirGetComoTextoAsync($"/api/categorias", iteracoes: 15);
            Output.WriteLine(resultado);
        }
    }
}