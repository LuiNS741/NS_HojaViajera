using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NS_ERP.Controllers
{
    public class ConfiguracionIndexViewModel
    {
        public List<Departamento> Departamentos { get; set; } = new();
        public List<Usuario> Usuarios { get; set; } = new();
        public List<string> DepartamentosDuplicados { get; set; } = new();

        public int UsuariosActivos { get; set; }
        public int JefesArea { get; set; }
        public int UsuariosConEscalamiento { get; set; }
        public int UsuariosConMetricas { get; set; }
    }

    public class ConfiguracionController : Controller
    {
        private readonly AppDbContext _context;

        public ConfiguracionController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            var departamentos = await _context.Departamentos
                .AsNoTracking()
                .OrderBy(d => d.Nombre)
                .ToListAsync();

            var usuarios = await _context.Usuarios
                .AsNoTracking()
                .OrderBy(u => u.Departamento)
                .ThenBy(u => u.Nombre)
                .ToListAsync();

            var duplicados = departamentos
                .GroupBy(d => NormalizarClaveDepartamento(d.Nombre))
                .Where(g => g.Count() > 1)
                .Select(g => string.Join(" / ", g.Select(x => x.Nombre).OrderBy(x => x)))
                .ToList();

            var vm = new ConfiguracionIndexViewModel
            {
                Departamentos = departamentos,
                Usuarios = usuarios,
                DepartamentosDuplicados = duplicados,
                UsuariosActivos = usuarios.Count(u => u.EsActivo),
                JefesArea = usuarios.Count(u => u.EsJefeDepartamento),
                UsuariosConEscalamiento = usuarios.Count(u => u.RecibeEscalamiento),
                UsuariosConMetricas = usuarios.Count(u => u.PuedeVerMetricas)
            };

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> NormalizarDepartamentos()
        {
            try
            {
                var afectados = await NormalizarDepartamentosInternoAsync();

                TempData["Ok"] = $"Departamentos normalizados correctamente. Referencias actualizadas: {afectados}.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"No se pudieron normalizar los departamentos. Detalle: {ex.Message}";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AplicarConfiguracionInicial()
        {
            try
            {
                await NormalizarDepartamentosInternoAsync();

                var usuarios = await _context.Usuarios.ToListAsync();

                foreach (var usuario in usuarios)
                {
                    usuario.EsActivo = true;
                    usuario.Departamento = NombreCanonicoDepartamento(usuario.Departamento);

                    var correo = usuario.Correo?.Trim().ToLowerInvariant() ?? string.Empty;
                    var departamento = NombreCanonicoDepartamento(usuario.Departamento);

                    if (departamento == "TI" || correo.Contains("erick.cr"))
                    {
                        usuario.Rol = "TI";
                        usuario.PuedeVerMetricas = true;
                        usuario.PuedeConfigurarAlertas = true;
                        usuario.PuedeAltaOF = true;
                        usuario.PuedeCancelarOF = true;
                        usuario.RecibeEscalamiento = true;
                        usuario.EsJefeDepartamento = true;
                    }
                    else if (string.IsNullOrWhiteSpace(usuario.Rol))
                    {
                        usuario.Rol = "Usuario";
                        usuario.PuedeConfigurarAlertas = false;
                    }
                }

                await _context.SaveChangesAsync();

                TempData["Ok"] = "Configuración inicial aplicada correctamente. TI quedó con permisos completos.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"No se pudo aplicar la configuración inicial. Detalle: {ex.Message}";
            }

            return RedirectToAction(nameof(Index));
        }

        private async Task<int> NormalizarDepartamentosInternoAsync()
        {
            using var transaction = await _context.Database.BeginTransactionAsync();

            var nombresOriginales = await ObtenerNombresDepartamentosUsadosAsync();

            var nombresCanonicos = nombresOriginales
                .Select(NombreCanonicoDepartamento)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x)
                .ToList();

            foreach (var nombreCanonico in nombresCanonicos)
            {
                await AsegurarDepartamentoCanonicoAsync(nombreCanonico);
            }

            var totalAfectados = 0;

            foreach (var nombreOriginal in nombresOriginales)
            {
                var nombreCanonico = NombreCanonicoDepartamento(nombreOriginal);

                if (string.Equals(nombreOriginal, nombreCanonico, StringComparison.Ordinal))
                    continue;

                await CopiarConfiguracionDepartamentoAsync(nombreOriginal, nombreCanonico);

                totalAfectados += await MigrarReferenciasDepartamentoAsync(nombreOriginal, nombreCanonico);
            }

            foreach (var nombreOriginal in nombresOriginales)
            {
                var nombreCanonico = NombreCanonicoDepartamento(nombreOriginal);

                if (string.Equals(nombreOriginal, nombreCanonico, StringComparison.Ordinal))
                    continue;

                await EliminarDepartamentoDuplicadoSiEstaLibreAsync(nombreOriginal);
            }

            await transaction.CommitAsync();

            return totalAfectados;
        }

        private async Task<List<string>> ObtenerNombresDepartamentosUsadosAsync()
        {
            var nombres = new List<string>();

            var departamentos = await _context.Departamentos
                .AsNoTracking()
                .Select(x => x.Nombre)
                .ToListAsync();

            var usuarios = await _context.Usuarios
                .AsNoTracking()
                .Select(x => x.Departamento)
                .ToListAsync();

            var plantillas = await _context.PlantillasTareas
                .AsNoTracking()
                .Select(x => x.DepartamentoDefault)
                .ToListAsync();

            var tareas = await _context.TareasEjecucion
                .AsNoTracking()
                .Select(x => x.Departamento)
                .ToListAsync();

            var ordenes = await _context.OrdenesFabricacion
                .AsNoTracking()
                .Select(x => x.DepartamentoOrigen)
                .ToListAsync();

            nombres.AddRange(departamentos);
            nombres.AddRange(usuarios);
            nombres.AddRange(plantillas);
            nombres.AddRange(tareas);
            nombres.AddRange(ordenes);

            return nombres
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x)
                .ToList();
        }

        private async Task AsegurarDepartamentoCanonicoAsync(string nombreCanonico)
        {
            var existe = await _context.Departamentos
                .AnyAsync(x => x.Nombre == nombreCanonico);

            if (existe)
                return;

            _context.Departamentos.Add(new Departamento
            {
                Nombre = nombreCanonico,
                JefeCorreo = null,
                CorreosEscalamiento = null
            });

            await _context.SaveChangesAsync();
        }

        private async Task CopiarConfiguracionDepartamentoAsync(string nombreOriginal, string nombreCanonico)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE destino
                SET
                    JefeCorreo = COALESCE(NULLIF(destino.JefeCorreo, N''), NULLIF(origen.JefeCorreo, N'')),
                    CorreosEscalamiento = COALESCE(NULLIF(destino.CorreosEscalamiento, N''), NULLIF(origen.CorreosEscalamiento, N''))
                FROM dbo.Departamentos destino
                INNER JOIN dbo.Departamentos origen
                    ON origen.Nombre = {nombreOriginal}
                WHERE destino.Nombre = {nombreCanonico};
            ");
        }

        private async Task<int> MigrarReferenciasDepartamentoAsync(string nombreOriginal, string nombreCanonico)
        {
            var afectados = 0;

            afectados += await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE dbo.Usuarios
                SET Departamento = {nombreCanonico}
                WHERE Departamento = {nombreOriginal};
            ");

            afectados += await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE dbo.PlantillasTareas
                SET DepartamentoDefault = {nombreCanonico}
                WHERE DepartamentoDefault = {nombreOriginal};
            ");

            afectados += await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE dbo.TareasEjecucion
                SET Departamento = {nombreCanonico}
                WHERE Departamento = {nombreOriginal};
            ");

            afectados += await _context.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE dbo.OrdenesFabricacion
                SET DepartamentoOrigen = {nombreCanonico}
                WHERE DepartamentoOrigen = {nombreOriginal};
            ");

            return afectados;
        }

        private async Task EliminarDepartamentoDuplicadoSiEstaLibreAsync(string nombreDepartamento)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync($@"
                DELETE d
                FROM dbo.Departamentos d
                WHERE d.Nombre = {nombreDepartamento}
                  AND NOT EXISTS (
                      SELECT 1
                      FROM dbo.Usuarios u
                      WHERE u.Departamento = d.Nombre
                  )
                  AND NOT EXISTS (
                      SELECT 1
                      FROM dbo.PlantillasTareas p
                      WHERE p.DepartamentoDefault = d.Nombre
                  )
                  AND NOT EXISTS (
                      SELECT 1
                      FROM dbo.TareasEjecucion t
                      WHERE t.Departamento = d.Nombre
                  )
                  AND NOT EXISTS (
                      SELECT 1
                      FROM dbo.OrdenesFabricacion o
                      WHERE o.DepartamentoOrigen = d.Nombre
                  );
            ");
        }

        private static string NombreCanonicoDepartamento(string? nombre)
        {
            var clave = NormalizarClaveDepartamento(nombre);

            return clave switch
            {
                "ALMACEN" => "ALMACÉN",
                "COMERCIAL" => "COMERCIAL",
                "COMPRAS" => "COMPRAS",
                "CONTADURIA" => "CONTADURÍA",
                "CONTROLPRESUPUESTAL" => "CONTROL PRESUPUESTAL",
                "CONTROLDELPRESUPUESTO" => "CONTROL PRESUPUESTAL",
                "LOGISTICA" => "LOGÍSTICA",
                "MANUFACTURA" => "MANUFACTURA",
                "NSFORT" => "NS FORT",
                "NSEQUIPO" => "NS EQUIPO",
                "PROVEEDOR" => "PROVEEDOR",
                "SINASIGNAR" => "SIN ASIGNAR",
                "TESORERIA" => "TESORERÍA",
                "TI" => "TI",
                _ => string.IsNullOrWhiteSpace(nombre)
                    ? "SIN ASIGNAR"
                    : nombre.Trim().ToUpperInvariant()
            };
        }

        private static string NormalizarClaveDepartamento(string? nombre)
        {
            if (string.IsNullOrWhiteSpace(nombre))
                return "SINASIGNAR";

            return nombre
                .Trim()
                .ToUpperInvariant()
                .Replace("Á", "A")
                .Replace("É", "E")
                .Replace("Í", "I")
                .Replace("Ó", "O")
                .Replace("Ú", "U")
                .Replace("Ü", "U")
                .Replace("Ñ", "N")
                .Replace(".", "")
                .Replace(",", "")
                .Replace("/", "")
                .Replace("\\", "")
                .Replace("(", "")
                .Replace(")", "")
                .Replace("[", "")
                .Replace("]", "")
                .Replace("{", "")
                .Replace("}", "")
                .Replace("_", "")
                .Replace("-", "")
                .Replace(" ", "");
        }
    }
}