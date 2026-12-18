using API.Data.Entities;
using FacturacionVERIFACTU.API.Data.Entities;
using FacturacionVERIFACTU.API.Data.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using System.Xml.Linq;
using Xunit;

namespace FacturacionVERIFACTU.API.Tests.VERIFACTU
{
    public class AEATClientTests
    {
        private readonly AEATClient _client;

        public AEATClientTests()
        {
            // Configuración con mock activo para no llamar a la AEAT real
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["VERIFACTU:UsarMock"] = "true",
                    ["VERIFACTU:AEATUrl"] = "https://prewww2.aeat.es/test",
                    ["VERIFACTU:TimeoutSegundos"] = "30"
                })
                .Build();

            var httpClient = new HttpClient();
            _client = new AEATClient(
                httpClient,
                new Mock<ILogger<AEATClient>>().Object,
                config);
        }

        // ══════════════════════════════════════════════════════════════════
        // TESTS DEL XML GENERADO
        // La AEAT es muy estricta con la estructura del XML.
        // Si falta un campo o está mal nombrado, rechaza la factura.
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task EnviarFactura_ModoMock_DevuelveResultadoExitoso()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.Exitoso.Should().BeTrue();
            resultado.CSV.Should().NotBeNullOrEmpty(
                because: "la AEAT siempre devuelve un CSV al aceptar una factura");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneNIFEmisor()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.Tenant.NIF,
                because: "el XML debe incluir el NIF del emisor obligatoriamente");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneNombreEmisor()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.Tenant.Nombre,
                because: "el XML debe incluir el nombre del emisor");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneNumeroFactura()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.Numero,
                because: "el XML debe incluir el número de factura para identificarla");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneFechaEmisionFormato_ddMMyyyy()
        {
            // La AEAT exige el formato dd-MM-yyyy en FechaExpedicion
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            var fechaEsperada = factura.FechaEmision.ToString("dd-MM-yyyy");
            resultado.XmlEnviado.Should().Contain(fechaEsperada,
                because: "la AEAT exige la fecha en formato dd-MM-yyyy");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneTipoFactura()
        {
            var factura = CrearFacturaDePrueba();
            factura.TipoFacturaVERIFACTU = "F1";

            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain("F1",
                because: "el tipo de factura F1/F2/F3 es obligatorio en el XML");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneImporteTotal()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            // El importe debe estar con 2 decimales separados por punto
            resultado.XmlEnviado.Should().Contain(
                factura.Total.ToString("F2"),
                because: "el importe total debe estar en el XML con 2 decimales");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneHuella()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.Huella,
                because: "la huella VERIFACTU es el elemento clave de integridad del XML");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLContieneNIFDestinatario()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.Cliente.NIF,
                because: "el NIF del cliente destinatario es obligatorio");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_XMLEsSOAPValido()
        {
            // El XML debe ser un envelope SOAP válido que la AEAT pueda parsear
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            // Intentar parsear como XML — si es inválido lanzará excepción
            var accion = () => XDocument.Parse(
                resultado.XmlEnviado.Substring(
                    resultado.XmlEnviado.IndexOf('<')));  // quitar la declaración XML

            accion.Should().NotThrow(
                because: "el XML generado debe ser XML válido y parseable");

            resultado.XmlEnviado.Should().Contain("soapenv:Envelope",
                because: "la AEAT requiere SOAP envelope");
            resultado.XmlEnviado.Should().Contain("soapenv:Body",
                because: "el body SOAP es obligatorio");
        }

        // ══════════════════════════════════════════════════════════════════
        // TESTS DEL PARSEO DE RESPUESTA
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public async Task EnviarFactura_ModoMock_RespuestaContieneCSV()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            // El CSV es el código seguro de verificación que devuelve la AEAT
            resultado.CSV.Should().NotBeNullOrEmpty(
                because: "el CSV identifica el registro en los sistemas de la AEAT");
        }

        [Fact]
        public async Task EnviarFactura_ModoMock_RespuestaXMLEsValida()
        {
            var factura = CrearFacturaDePrueba();
            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlRespuesta.Should().NotBeNullOrEmpty();

            var accion = () => XDocument.Parse(
                resultado.XmlRespuesta.Substring(
                    resultado.XmlRespuesta.IndexOf('<')));

            accion.Should().NotThrow(
                because: "la respuesta mock debe ser XML válido");
        }

        [Fact]
        public async Task EnviarFactura_FacturaConHuellaAnterior_XMLEncadenaCorrectamente()
        {
            // Test crítico: verifica que el encadenamiento de huellas
            // se incluye correctamente en el XML
            var factura = CrearFacturaDePrueba();
            factura.HuellaAnterior = "HUELLA_FACTURA_ANTERIOR_BASE64==";

            var resultado = await _client.EnviarFactura(factura);

            resultado.XmlEnviado.Should().Contain(factura.HuellaAnterior,
                because: "el encadenamiento de huellas es el mecanismo central de VERIFACTU");
        }

        // ══════════════════════════════════════════════════════════════════
        // HELPER
        // ══════════════════════════════════════════════════════════════════

        private static Factura CrearFacturaDePrueba() => new()
        {
            Id = 1,
            Numero = "F2024-001",
            FechaEmision = new DateTime(2024, 6, 15, 0, 0, 0, DateTimeKind.Utc),
            TipoFacturaVERIFACTU = "F1",
            BaseImponible = 1000m,
            TotalIVA = 210m,
            Total = 1210m,
            Huella = "ABCDEF1234567890ABCDEF1234567890",
            HuellaAnterior = "",
            Tenant = new Tenant
            {
                NIF = "B12345678",
                Nombre = "Empresa Emisora SL"
            },
            Cliente = new Cliente
            {
                NIF = "A87654321",
                Nombre = "Cliente Receptor SA"
            }
        };
    }
}
