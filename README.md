# FacturacionVERIFACTU

Solución .NET para gestión de facturación con integración **VERIFACTU (AEAT)**, diseñada con arquitectura multi-proyecto, soporte **multi-tenant** y frontend en **Blazor Server**.

---

## 🧩 Proyectos de la solución

- **FacturacionVERIFACTU.API**  
  Backend ASP.NET Core:
  - JWT Authentication
  - Multi-tenant (por `TenantId`)
  - EF Core + PostgreSQL
  - Integración AEAT / VERIFACTU
  - Serilog + Polly

- **FacturacionVERIFACTU.Web**  
  Aplicación **Blazor Server** que consume la API.

- **FacturacionVERIFACTU.MAUI**  
  Aplicación .NET MAUI (móvil / desktop) que consume la API.

- **FacturacionVERIFACTU.Shared**  
  Modelos, DTOs y utilidades compartidas.

- **FacturacionVERIFACTU.Test**  
  Tests automatizados.

---

## ⚙️ Requisitos

- .NET SDK (recomendado: **.NET 8**)
- PostgreSQL
- Visual Studio 2022 / Rider / VS Code

---

## 🔧 Configuración (API)

Archivo:  
`FacturacionVERIFACTU.API/appsettings.json`

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=facturacion;Username=***ELIMINADO***;Password=tu_password"
  },
  "Jwt": {
    "Secret": "CAMBIA_ESTO_POR_UN_SECRETO_LARGO_Y_SEGURO",
    "Issuer": "FacturacionVERIFACTU",
    "Audience": "FacturacionVERIFACTU"
  },
  "VERIFACTU": {
    "AEATUrl": "https://prewww2.aeat.es/wlpl/TGVI-SJDT/VeriFactuServiceS",
    "TimeoutSegundos": 30
  },
  "Serilog": {
    "MinimumLevel": "Information"
  }
}
```

### 🔐 Secretos en local

Los valores reales (cadena de conexión, secreto JWT y credenciales del SuperAdmin) **no se guardan en `appsettings.json`**: en desarrollo se guardan con [dotnet user-secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets), que tienen prioridad sobre `appsettings.json` en el entorno `Development`.

Ejecuta estos comandos desde la carpeta `FacturacionVERIFACTU.API`:

```bash
cd FacturacionVERIFACTU.API
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=tu_host;Port=5432;Database=tu_base_de_datos;Username=tu_usuario;Password=tu_password;SSL Mode=Require"
dotnet user-secrets set "Jwt:Secret" "un_secreto_largo_y_aleatorio_de_al_menos_32_caracteres"
dotnet user-secrets set "SuperAdmin:Email" "admin@ejemplo.com"
dotnet user-secrets set "SuperAdmin:Password" "una_contraseña_segura"
```

Puedes comprobar qué claves hay guardadas con `dotnet user-secrets list`.
