using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;

namespace NS_ERP.Controllers
{
    [Route("CatalogosOrdenes")]
    public class CatalogosOrdenesController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<CatalogosOrdenesController> _logger;

        public CatalogosOrdenesController(
            AppDbContext context,
            ILogger<CatalogosOrdenesController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [HttpGet("Clientes")]
        public async Task<IActionResult> Clientes()
        {
            try
            {
                var clientes = await _context.Clientes
                    .AsNoTracking()
                    .OrderBy(c => c.Nombre)
                    .Select(c => new
                    {
                        id = c.Id,
                        nombre = c.Nombre
                    })
                    .ToListAsync();

                return Json(new
                {
                    ok = true,
                    total = clientes.Count,
                    clientes
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando clientes para órdenes");

                return StatusCode(500, new
                {
                    ok = false,
                    mensaje = "No se pudieron cargar los clientes.",
                    detalle = ex.Message
                });
            }
        }

        [HttpGet("Proyectos")]
        public async Task<IActionResult> Proyectos()
        {
            try
            {
                var proyectos = await _context.Proyectos
                    .AsNoTracking()
                    .Include(p => p.Cliente)
                    .OrderBy(p => p.Nombre)
                    .Select(p => new
                    {
                        id = p.Id,
                        nombre = p.Nombre,
                        clienteId = p.ClienteId,
                        cliente = p.Cliente != null ? p.Cliente.Nombre : ""
                    })
                    .ToListAsync();

                return Json(new
                {
                    ok = true,
                    total = proyectos.Count,
                    proyectos
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando proyectos para órdenes");

                return StatusCode(500, new
                {
                    ok = false,
                    mensaje = "No se pudieron cargar los proyectos.",
                    detalle = ex.Message
                });
            }
        }

        [HttpGet("Usuarios")]
        public async Task<IActionResult> Usuarios()
        {
            try
            {
                var usuarios = await _context.Usuarios
                    .AsNoTracking()
                    .Where(u => u.EsActivo)
                    .OrderBy(u => u.Departamento)
                    .ThenBy(u => u.Nombre)
                    .Select(u => new
                    {
                        id = u.Id,
                        nombre = u.Nombre,
                        correo = u.Correo,
                        departamento = u.Departamento,
                        rol = u.Rol,
                        esActivo = u.EsActivo,
                        puedeVerMetricas = u.PuedeVerMetricas,
                        puedeConfigurarAlertas = u.PuedeConfigurarAlertas,
                        esJefeDepartamento = u.EsJefeDepartamento,
                        recibeEscalamiento = u.RecibeEscalamiento
                    })
                    .ToListAsync();

                return Json(new
                {
                    ok = true,
                    total = usuarios.Count,
                    usuarios
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando usuarios para órdenes");

                return StatusCode(500, new
                {
                    ok = false,
                    mensaje = "No se pudieron cargar los usuarios.",
                    detalle = ex.Message
                });
            }
        }
    }
}