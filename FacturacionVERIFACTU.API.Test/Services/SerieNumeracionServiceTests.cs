using FacturacionVERIFACTU.API.Data;
using FacturacionVERIFACTU.API.Data.Entities;
using FacturacionVERIFACTU.API.Data.Services;
using FacturacionVERIFACTU.API.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace FacturacionVERIFACTU.API.Tests.Services
{
    public class SerieNumeracionServiceTests
    {
        private readonly ApplicationDbContext _context;
        private readonly SerieNumeracionService _service;

        private const int TenantId = 1;
        private const int Ejercicio = 2024;

        public SerieNumeracionServiceTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"SerieTests_{Guid.NewGuid()}")
                .Options;
            _context = new ApplicationDbContext(options);

            SembrarDatos();

            _service = new SerieNumeracionService(
                _context,
                new Mock<ILogger<SerieNumeracionService>>().Object);
        }

        // ══════════════════════════════════════════════════════════════════
        // TESTS DE NUMERACIÓN CORRELATIVA
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task ObtenerSiguienteNumero_PrimerLlamada_DevuelveNumero1()
        {
            var (numero, indice) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "F", Ejercicio, DocumentTypes.FACTURA);

            indice.Should().Be(1,
                because: "el primer número de una serie nueva debe ser 1");
            numero.Should().NotBeNullOrEmpty();
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_LlamadasSecuenciales_NumerosCorrelativos()
        {
            // 5 llamadas consecutivas deben producir números 1, 2, 3, 4, 5
            var numeros = new List<int>();

            for (int i = 0; i < 5; i++)
            {
                var (_, indice) = await _service.ObtenerSiguienteNumeroAsync(
                    TenantId, "F", Ejercicio, DocumentTypes.FACTURA);
                numeros.Add(indice);
            }

            numeros.Should().BeInAscendingOrder(
                because: "los números deben ser estrictamente correlativos");
            numeros.Should().OnlyHaveUniqueItems(
                because: "no puede haber dos documentos con el mismo número — requisito fiscal");
            numeros.Should().Equal(new List<int> { 1, 2, 3, 4, 5 });
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_SeriesDistintas_NumeracionIndependiente()
        {
            // La serie F y la serie R tienen contadores independientes
            var (_, indiceFact) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "F", Ejercicio, DocumentTypes.FACTURA);

            var (_, indiceRect) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "R", Ejercicio, DocumentTypes.FACTURA);

            indiceFact.Should().Be(1,
                because: "la serie F empieza en 1");
            indiceRect.Should().Be(1,
                because: "la serie R tiene su propio contador, también empieza en 1");
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_TenantsDistintos_NumeracionIndependiente()
        {
            // Sembrar datos para un segundo tenant
            _context.Tenants.Add(new Tenant
            {
                Id = 2,
                Nombre = "Empresa B",
                NIF = "B99999999",
                Schema = "b"
            });
            _context.SeriesNumeracion.Add(new SerieNumeracion
            {
                Id = 99,
                TenantId = 2,
                Codigo = "F",
                TipoDocumento = DocumentTypes.FACTURA,
                Ejercicio = Ejercicio,
                ProximoNumero = 1,
                Descripcion = "Serie F tenant 2",
                Activo = true,
                Bloqueada = false
            });
            await _context.SaveChangesAsync();

            // Ambos tenants piden su primer número
            var (_, indiceTenant1) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "F", Ejercicio, DocumentTypes.FACTURA);

            var (_, indiceTenant2) = await _service.ObtenerSiguienteNumeroAsync(
                2, "F", Ejercicio, DocumentTypes.FACTURA);

            // Ambos deben obtener el número 1 — son contadores independientes
            indiceTenant1.Should().Be(1);
            indiceTenant2.Should().Be(1,
                because: "cada tenant tiene su propio contador de numeración");
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_FormatoNumero_EsCorrecto()
        {
            // El formato debe ser {CODIGO}{EJERCICIO}-{NUMERO:D3}
            // Ejemplo: F2024-001
            var (numeroCompleto, _) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "F", Ejercicio, DocumentTypes.FACTURA);

            numeroCompleto.Should().StartWith("F",
                because: "el número debe empezar con el código de serie");
            numeroCompleto.Should().Contain("2024",
                because: "el número debe contener el ejercicio");
            numeroCompleto.Should().EndWith("001",
                because: "el primer número debe formatearse con 3 dígitos");
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_SerieInexistente_CreaSerieAutomaticamente()
        {
            // Si la serie no existe en BD, debe crearse automáticamente
            // y devolver el número 1
            var (_, indice) = await _service.ObtenerSiguienteNumeroAsync(
                TenantId, "X", Ejercicio, DocumentTypes.FACTURA);  // serie X no existe

            indice.Should().Be(1,
                because: "una serie nueva siempre empieza en 1");

            // Verificar que se creó en BD
            var serieCreada = await _context.SeriesNumeracion
                .FirstOrDefaultAsync(s => s.TenantId == TenantId
                    && s.Codigo == "X"
                    && s.Ejercicio == Ejercicio);

            serieCreada.Should().NotBeNull(
                because: "la serie debe haberse creado automáticamente");
        }

        [Fact]
        public async Task ObtenerSiguienteNumero_DespuesDeUso_ProximoNumeroIncrementado()
        {
            // Después de obtener 3 números, ProximoNumero en BD debe ser 4
            for (int i = 0; i < 3; i++)
                await _service.ObtenerSiguienteNumeroAsync(
                    TenantId, "F", Ejercicio, DocumentTypes.FACTURA);

            var serie = await _context.SeriesNumeracion
                .FirstOrDefaultAsync(s => s.TenantId == TenantId
                    && s.Codigo == "F"
                    && s.Ejercicio == Ejercicio
                    && s.TipoDocumento == DocumentTypes.FACTURA);

            serie!.ProximoNumero.Should().Be(4,
                because: "después de generar 3 números, el próximo debe ser 4");
        }

        // ══════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════

        private void SembrarDatos()
        {
            _context.Tenants.Add(new Tenant
            {
                Id = TenantId,
                Nombre = "Empresa Test SL",
                NIF = "B12345678",
                Schema = "test"
            });

            // Serie F — facturas
            _context.SeriesNumeracion.Add(new SerieNumeracion
            {
                Id = 1,
                TenantId = TenantId,
                Codigo = "F",
                TipoDocumento = DocumentTypes.FACTURA,
                Ejercicio = Ejercicio,
                ProximoNumero = 1,
                Descripcion = "Facturas",
                Activo = true,
                Bloqueada = false
            });

            // Serie R — rectificativas
            _context.SeriesNumeracion.Add(new SerieNumeracion
            {
                Id = 2,
                TenantId = TenantId,
                Codigo = "R",
                TipoDocumento = DocumentTypes.FACTURA,
                Ejercicio = Ejercicio,
                ProximoNumero = 1,
                Descripcion = "Rectificativas",
                Activo = true,
                Bloqueada = false
            });

            _context.SaveChanges();
        }
    }
}
