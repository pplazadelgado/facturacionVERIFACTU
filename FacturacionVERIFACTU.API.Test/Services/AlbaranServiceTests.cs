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
    public class AlbaranServiceTests
    {
        private readonly ApplicationDbContext _context;
        private readonly AlbaranService _service;

        private const int TenantId = 1;
        private const int ClienteId = 1;
        private const int SerieId = 1;
        private const int ImpuestoId = 1;

        public AlbaranServiceTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"AlbaranTests_{Guid.NewGuid()}")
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
                    return ($"A-2024-{contador:D3}", contador);
                });

            _service = new AlbaranService(
                _context,
                numeracionMock.Object,
                new Mock<ILogger<AlbaranService>>().Object);
        }

        // ══════════════════════════════════════════════════════════════════
        // CREACIÓN
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task Crear_DatosValidos_DevuelveAlbaranPendiente()
        {
            var resultado = await _service.CrearAlbaranAsync(TenantId, CrearDto());

            resultado.Should().NotBeNull();
            resultado.Estado.Should().Be("Pendiente");
            resultado.TenantId.Should().Be(TenantId);
        }

        [Fact]
        public async Task Crear_DatosValidos_CalculaTotalesCorrectamente()
        {
            // 3 unidades × 50€ = 150€ base, IVA 21% = 31.50€, total 181.50€
            var dto = CrearDto();
            dto.Lineas = new List<LineaAlbaranDto>
            {
                new()
                {
                    Descripcion    = "Material",
                    Cantidad       = 3m,
                    PrecioUnitario = 50m,
                    TipoImpuestoId = ImpuestoId
                }
            };

            var resultado = await _service.CrearAlbaranAsync(TenantId, dto);

            resultado.BaseImponible.Should().Be(150m);
            resultado.TotalIVA.Should().Be(31.50m);
            resultado.Total.Should().Be(181.50m);
        }

        [Fact]
        public async Task Crear_ClienteInexistente_LanzaExcepcion()
        {
            var dto = CrearDto();
            dto.ClienteId = 9999;

            Func<Task> accion = () => _service.CrearAlbaranAsync(TenantId, dto);

            await accion.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*9999*");
        }

        // ══════════════════════════════════════════════════════════════════
        // TRANSICIONES DE ESTADO
        // Mapa de transiciones del servicio:
        // Pendiente  → Entregado | Anulado
        // Entregado  → Facturado | Anulado
        // Facturado  → (estado final)
        // Anulado    → (estado final)
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task CambiarEstado_PendienteAEntregado_Permitido()
        {
            var a = await _service.CrearAlbaranAsync(TenantId, CrearDto());

            var resultado = await _service.CambiarEstadoAsync(TenantId, a.Id,
                new CambiarEstadoAlbaranDto { NuevoEstado = "Entregado" });

            resultado.Estado.Should().Be("Entregado");
        }

        [Fact]
        public async Task CambiarEstado_PendienteAAnulado_Permitido()
        {
            var a = await _service.CrearAlbaranAsync(TenantId, CrearDto());

            var resultado = await _service.CambiarEstadoAsync(TenantId, a.Id,
                new CambiarEstadoAlbaranDto { NuevoEstado = "Anulado" });

            resultado.Estado.Should().Be("Anulado");
        }

        [Fact]
        public async Task CambiarEstado_EntregadoAAnulado_Permitido()
        {
            var a = await CrearAlbaranEnEstado("Entregado");

            var resultado = await _service.CambiarEstadoAsync(TenantId, a.Id,
                new CambiarEstadoAlbaranDto { NuevoEstado = "Anulado" });

            resultado.Estado.Should().Be("Anulado");
        }

        [Theory]
        [InlineData("Pendiente", "Facturado")]
        [InlineData("Anulado", "Pendiente")]
        [InlineData("Anulado", "Entregado")]
        [InlineData("Facturado", "Pendiente")]
        [InlineData("Facturado", "Anulado")]
        public async Task CambiarEstado_TransicionInvalida_LanzaExcepcion(
            string estadoOrigen, string estadoDestino)
        {
            var a = await CrearAlbaranEnEstado(estadoOrigen);

            Func<Task> accion = () => _service.CambiarEstadoAsync(TenantId, a.Id,
                new CambiarEstadoAlbaranDto { NuevoEstado = estadoDestino });

            await accion.Should()
                .ThrowAsync<InvalidOperationException>()
                .WithMessage($"*{estadoOrigen}*");
        }

        // ══════════════════════════════════════════════════════════════════
        // CONVERSIÓN DESDE PRESUPUESTO
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task ConvertirDesdePresupuesto_PresupuestoAceptado_CreaAlbaranConMismasLineas()
        {
            var presupuesto = SembrarPresupuestoAceptado();

            var resultado = await _service.ConvertirDesdePresupuesto(TenantId, presupuesto.Id,
                new ConvertirPresupuestoDto { SerieId = SerieId });

            resultado.Should().NotBeNull();
            resultado.Estado.Should().Be("Pendiente");
            resultado.Lineas.Should().HaveCount(presupuesto.Lineas.Count,
                because: "el albarán debe copiar todas las líneas del presupuesto");
            resultado.BaseImponible.Should().Be(presupuesto.BaseImponible,
                because: "los totales deben conservarse");
        }

        [Fact]
        public async Task ConvertirDesdePresupuesto_PresupuestoBorrador_LanzaExcepcion()
        {
            var presupuesto = SembrarPresupuesto("Borrador");

            Func<Task> accion = () => _service.ConvertirDesdePresupuesto(TenantId, presupuesto.Id,
                new ConvertirPresupuestoDto { SerieId = SerieId });

            await accion.Should()
                .ThrowAsync<InvalidOperationException>()
                .WithMessage("*Aceptado*",
                    because: "solo presupuestos Aceptados pueden convertirse a albarán");
        }

        // ══════════════════════════════════════════════════════════════════
        // HELPERS
        // ══════════════════════════════════════════════════════════════════

        private async Task<AlbaranResponseDto> CrearAlbaranEnEstado(string estado)
        {
            var a = await _service.CrearAlbaranAsync(TenantId, CrearDto());

            var transiciones = new Dictionary<string, List<string>>
            {
                { "Pendiente",  new() },
                { "Entregado",  new() { "Entregado" } },
                { "Anulado",    new() { "Anulado" } },
                { "Facturado",  new() { "Entregado", "Facturado" } }
            };

            foreach (var t in transiciones[estado])
                a = await _service.CambiarEstadoAsync(TenantId, a.Id,
                    new CambiarEstadoAlbaranDto { NuevoEstado = t });

            return a;
        }

        private LineaAlbaranDto CrearLinea() => new()
        {
            Descripcion = "Servicio",
            Cantidad = 2m,
            PrecioUnitario = 100m,
            TipoImpuestoId = ImpuestoId
        };

        private AlbaranCreateDto CrearDto() => new()
        {
            ClienteId = ClienteId,
            SerieId = SerieId,
            FechaEmision = DateTime.UtcNow,
            Lineas = new List<LineaAlbaranDto> { CrearLinea() }
        };

        private Presupuesto SembrarPresupuesto(string estado)
        {
            var p = new Presupuesto
            {
                TenantId = TenantId,
                ClienteId = ClienteId,
                SerieId = SerieId,
                Numero = "P-2024-001",
                Ejercicio = 2024,
                Fecha = DateTime.UtcNow,
                Estado = estado,
                BaseImponible = 200m,
                TotalIva = 42m,
                Total = 242m,
                FechaCreacion = DateTime.UtcNow,
                Lineas = new List<LineaPresupuesto>
                {
                    new()
                    {
                        Orden            = 1,
                        Descripcion      = "Servicio",
                        Cantidad         = 2m,
                        PrecioUnitario   = 100m,
                        BaseImponible    = 200m,
                        IvaPercentSnapshot = 21m,
                        ImporteIva       = 42m,
                        Importe          = 242m,
                        TipoImpuestoId   = ImpuestoId
                    }
                }
            };
            _context.Presupuestos.Add(p);
            _context.SaveChanges();
            return p;
        }

        private Presupuesto SembrarPresupuestoAceptado()
            => SembrarPresupuesto("Aceptado");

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
                Codigo = "A",
                Descripcion = "Albaranes",
                TipoDocumento = DocumentTypes.ALBARAN,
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
}