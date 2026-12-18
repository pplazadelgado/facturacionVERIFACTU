using API.Data.Entities;
using FacturacionVERIFACTU.API.Data;
using FacturacionVERIFACTU.API.Data.Entities;
using FacturacionVERIFACTU.API.Data.Services;
using FacturacionVERIFACTU.API.DTOs;
using FacturacionVERIFACTU.API.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace FacturacionVERIFACTU.API.Tests.Services
{
    public class PresupuestoServiceTests
    {
        private readonly ApplicationDbContext _context;
        private readonly PresupuestoService _service;

        private const int TenantId = 1;
        private const int ClienteId = 1;
        private const int SerieId = 1;
        private const int ImpuestoId = 1;

        public PresupuestoServiceTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"PresupuestoTests_{Guid.NewGuid()}")
                .Options;
            _context = new ApplicationDbContext(options);
            SembrarDatos();

            var numeracionMock = new Mock<ISerieNumeracionService>();
            var contador = 0;
            numeracionMock
                .Setup(s => s.ObtenerSiguienteNumeroAsync(
                    It.IsAny<int>(), It.IsAny<string>(),
                    It.IsAny<int>(), It.IsAny<string>()))
                .ReturnsAsync(() =>
                {
                    contador++;
                    return ($"P-2024-{contador:D3}", contador);
                });

            _service = new PresupuestoService(
                _context,
                numeracionMock.Object,
                new Mock<ILogger<PresupuestoService>>().Object,
                new PassThroughCache());
        }

        // ══════════════════════════════════════════════════════════════════
        // CREACIÓN
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task Crear_DatosValidos_DevuelvePresupuestoEnBorrador()
        {
            var resultado = await _service.CrearPresupuestoAsync(TenantId, CrearDto());

            resultado.Should().NotBeNull();
            resultado.Estado.Should().Be("Borrador");
            resultado.TenantId.Should().Be(TenantId);
        }

        [Fact]
        public async Task Crear_DatosValidos_CalculaTotalesCorrectamente()
        {
            // 2 unidades × 100€ = 200€ base, IVA 21% = 42€, total 242€
            var resultado = await _service.CrearPresupuestoAsync(TenantId, CrearDto());

            resultado.BaseImponible.Should().Be(200m);
            resultado.TotalIVA.Should().Be(42m);
            resultado.Total.Should().Be(242m);
        }

        [Fact]
        public async Task Crear_ClienteInexistente_LanzaExcepcion()
        {
            var dto = CrearDto();
            dto.ClienteId = 9999;

            Func<Task> accion = () => _service.CrearPresupuestoAsync(TenantId, dto);

            await accion.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*Cliente*");
        }

        [Fact]
        public async Task Crear_SinLineas_LanzaExcepcion()
        {
            var dto = CrearDto();
            dto.Lineas = new List<LineaPresupuestoDto>();

            Func<Task> accion = () => _service.CrearPresupuestoAsync(TenantId, dto);

            await accion.Should().ThrowAsync<InvalidOperationException>();
        }

        // ══════════════════════════════════════════════════════════════════
        // TRANSICIONES DE ESTADO
        // Mapa de transiciones del servicio:
        // Borrador → Enviado
        // Enviado  → Aceptado | Rechazado | Borrador
        // Aceptado → (ninguna — estado final)
        // Rechazado→ Borrador
        // Facturado→ (ninguna — estado final)
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task CambiarEstado_BorradorAEnviado_Permitido()
        {
            var p = await _service.CrearPresupuestoAsync(TenantId, CrearDto());

            var resultado = await _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Enviado" });

            resultado.Estado.Should().Be("Enviado");
        }

        [Fact]
        public async Task CambiarEstado_EnviadoAAceptado_Permitido()
        {
            var p = await CrearPresupuestoEnEstado("Enviado");

            var resultado = await _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Aceptado" });

            resultado.Estado.Should().Be("Aceptado");
        }

        [Fact]
        public async Task CambiarEstado_EnviadoARechazado_Permitido()
        {
            var p = await CrearPresupuestoEnEstado("Enviado");

            var resultado = await _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Rechazado" });

            resultado.Estado.Should().Be("Rechazado");
        }

        [Fact]
        public async Task CambiarEstado_EnviadoABorrador_Permitido()
        {
            var p = await CrearPresupuestoEnEstado("Enviado");

            var resultado = await _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Borrador" });

            resultado.Estado.Should().Be("Borrador");
        }

        [Fact]
        public async Task CambiarEstado_RechazadoABorrador_Permitido()
        {
            var p = await CrearPresupuestoEnEstado("Rechazado");

            var resultado = await _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Borrador" });

            resultado.Estado.Should().Be("Borrador");
        }

        [Theory]
        [InlineData("Borrador", "Aceptado")]
        [InlineData("Borrador", "Rechazado")]
        [InlineData("Borrador", "Facturado")]
        [InlineData("Aceptado", "Enviado")]
        [InlineData("Aceptado", "Borrador")]
        [InlineData("Aceptado", "Rechazado")]
        [InlineData("Facturado", "Borrador")]
        [InlineData("Facturado", "Enviado")]
        public async Task CambiarEstado_TransicionInvalida_LanzaExcepcion(
            string estadoOrigen, string estadoDestino)
        {
            var p = await CrearPresupuestoEnEstado(estadoOrigen);

            Func<Task> accion = () => _service.CambiarEstadoAsync(TenantId, p.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = estadoDestino });

            await accion.Should()
                .ThrowAsync<InvalidOperationException>()
                .WithMessage($"*{estadoOrigen}*",
                    because: $"no se puede pasar de {estadoOrigen} a {estadoDestino}");
        }

        // ══════════════════════════════════════════════════════════════════
        // FILTROS
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task ObtenerTodos_FiltrandoPorEstado_DevuelveSoloEseEstado()
        {
            // Crear un borrador y un enviado
            await _service.CrearPresupuestoAsync(TenantId, CrearDto());
            var p2 = await _service.CrearPresupuestoAsync(TenantId, CrearDto());
            await _service.CambiarEstadoAsync(TenantId, p2.Id,
                new CambiarEstadoPresupuestoDto { NuevoEstado = "Enviado" });

            var borradores = await _service.ObtenerTodosAsync(TenantId, "Borrador");
            var enviados = await _service.ObtenerTodosAsync(TenantId, "Enviado");

            borradores.Should().HaveCount(1);
            borradores.Should().AllSatisfy(p => p.Estado.Should().Be("Borrador"));
            enviados.Should().HaveCount(1);
            enviados.Should().AllSatisfy(p => p.Estado.Should().Be("Enviado"));
        }

        // ══════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════

        private async Task<PresupuestoResponseDto> CrearPresupuestoEnEstado(string estado)
        {
            var p = await _service.CrearPresupuestoAsync(TenantId, CrearDto());

            var transiciones = new Dictionary<string, List<string>>
            {
                { "Borrador",  new() },
                { "Enviado",   new() { "Enviado" } },
                { "Aceptado",  new() { "Enviado", "Aceptado" } },
                { "Rechazado", new() { "Enviado", "Rechazado" } },
                { "Facturado", new() { "Enviado", "Aceptado", "Facturado" } }
            };

            foreach (var estadoIntermedio in transiciones[estado])
            {
                p = await _service.CambiarEstadoAsync(TenantId, p.Id,
                    new CambiarEstadoPresupuestoDto { NuevoEstado = estadoIntermedio });
            }

            return p;
        }

        private PresupuestoCreateDto CrearDto() => new()
        {
            ClienteId = ClienteId,
            SerieId = SerieId,
            Fecha = DateTime.UtcNow,
            Lineas = new List<LineaPresupuestoDto>
            {
                new()
                {
                    Descripcion        = "Servicio de consultoría",
                    Cantidad           = 2m,
                    PrecioUnitario     = 100m,
                    PorcentajeDescuento = 0m,
                    TipoImpuestoId     = ImpuestoId
                }
            }
        };

        private void SembrarDatos()
        {
            _context.Tenants.Add(new Tenant
            {
                Id = TenantId,
                Nombre = "Empresa Test SL",
                NIF = "B12345678",
                Schema = "test"
            });
            _context.Clientes.Add(new Cliente
            {
                Id = ClienteId,
                TenantId = TenantId,
                Nombre = "Cliente Test SA",
                NIF = "A87654321",
                TipoCliente = "B2B",
                Activo = true,
                RegimenRecargoEquivalencia = false,
                PorcentajeRetencionDefecto = 0
            });
            _context.SeriesNumeracion.Add(new SerieNumeracion
            {
                Id = SerieId,
                TenantId = TenantId,
                Codigo = "P",
                Descripcion = "Presupuestos",
                TipoDocumento = DocumentTypes.PRESUPUESTO,
                ProximoNumero = 1,
                Ejercicio = DateTime.UtcNow.Year,
                Activo = true,
                Bloqueada = false
            });
            _context.TiposImpuesto.Add(new TipoImpuesto
            {
                Id = ImpuestoId,
                TenantId = TenantId,
                Nombre = "IVA 21%",
                PorcentajeIva = 21m,
                PorcentajeRecargo = 0m,
                Activo = true
            });
            _context.SaveChanges();
        }
    }

    file sealed class PassThroughCache : ICacheService
    {
        public Task<T?> GetOrCreateAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null)
            => factory()!;
        public void Remove(string key) { }
        public void RemoveByPrefix(string prefix) { }
    }
}
