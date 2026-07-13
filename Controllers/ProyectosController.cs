using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;

namespace NS_ERP.Controllers
{
    public class ProyectosController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<ProyectosController> _logger;

        public ProyectosController(AppDbContext context, ILogger<ProyectosController> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<IActionResult> Index()
        {
            var proyectos = await _context.Proyectos
                .AsNoTracking()
                .Include(p => p.Cliente)
                .OrderByDescending(p => p.Id)
                .ToListAsync();

            ViewBag.Clientes = await _context.Clientes
                .AsNoTracking()
                .OrderBy(c => c.Nombre)
                .ToListAsync();

            return View(proyectos);
        }

        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
                return NotFound();

            var proyecto = await _context.Proyectos
                .AsNoTracking()
                .Include(p => p.Cliente)
                .FirstOrDefaultAsync(p => p.Id == id.Value);

            if (proyecto == null)
                return NotFound();

            ViewBag.Clientes = await _context.Clientes
                .AsNoTracking()
                .OrderBy(c => c.Nombre)
                .ToListAsync();

            return View(proyecto);
        }

        public async Task<IActionResult> Create()
        {
            await CargarClientesSelectListAsync();

            var proyecto = new Proyecto
            {
                Nombre = string.Empty
            };

            return View(proyecto);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("Nombre,ClienteId")] Proyecto proyecto)
        {
            LimpiarValidacionesDeNavegacion();

            proyecto.Nombre = proyecto.Nombre?.Trim();

            if (string.IsNullOrWhiteSpace(proyecto.Nombre))
            {
                ModelState.AddModelError(nameof(proyecto.Nombre), "Captura el nombre del proyecto.");
            }

            var clienteExiste = await _context.Clientes
                .AnyAsync(c => c.Id == proyecto.ClienteId);

            if (!clienteExiste)
            {
                ModelState.AddModelError(nameof(proyecto.ClienteId), "Selecciona un cliente válido.");
            }

            var proyectoDuplicado = await _context.Proyectos
                .AnyAsync(p =>
                    p.ClienteId == proyecto.ClienteId &&
                    p.Nombre.ToUpper() == proyecto.Nombre.ToUpper());

            if (proyectoDuplicado)
            {
                ModelState.AddModelError(nameof(proyecto.Nombre), "Ya existe un proyecto con ese nombre para el cliente seleccionado.");
            }

            if (!ModelState.IsValid)
            {
                await CargarClientesSelectListAsync(proyecto.ClienteId);
                return View(proyecto);
            }

            try
            {
                _context.Proyectos.Add(proyecto);
                await _context.SaveChangesAsync();

                TempData["Ok"] = $"Proyecto '{proyecto.Nombre}' guardado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al guardar proyecto {@Proyecto}", proyecto);

                ModelState.AddModelError(string.Empty, $"No se pudo guardar el proyecto. Detalle: {ex.Message}");
                await CargarClientesSelectListAsync(proyecto.ClienteId);
                return View(proyecto);
            }
        }

        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
                return NotFound();

            var proyecto = await _context.Proyectos
                .FirstOrDefaultAsync(p => p.Id == id.Value);

            if (proyecto == null)
                return NotFound();

            await CargarClientesSelectListAsync(proyecto.ClienteId);
            return View(proyecto);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Nombre,ClienteId")] Proyecto proyecto)
        {
            if (id != proyecto.Id)
                return NotFound();

            LimpiarValidacionesDeNavegacion();

            proyecto.Nombre = proyecto.Nombre?.Trim();

            if (string.IsNullOrWhiteSpace(proyecto.Nombre))
            {
                ModelState.AddModelError(nameof(proyecto.Nombre), "Captura el nombre del proyecto.");
            }

            var clienteExiste = await _context.Clientes
                .AnyAsync(c => c.Id == proyecto.ClienteId);

            if (!clienteExiste)
            {
                ModelState.AddModelError(nameof(proyecto.ClienteId), "Selecciona un cliente válido.");
            }

            var proyectoDuplicado = await _context.Proyectos
                .AnyAsync(p =>
                    p.Id != proyecto.Id &&
                    p.ClienteId == proyecto.ClienteId &&
                    p.Nombre.ToUpper() == proyecto.Nombre.ToUpper());

            if (proyectoDuplicado)
            {
                ModelState.AddModelError(nameof(proyecto.Nombre), "Ya existe otro proyecto con ese nombre para el cliente seleccionado.");
            }

            if (!ModelState.IsValid)
            {
                await CargarClientesSelectListAsync(proyecto.ClienteId);
                return View(proyecto);
            }

            try
            {
                _context.Update(proyecto);
                await _context.SaveChangesAsync();

                TempData["Ok"] = $"Proyecto '{proyecto.Nombre}' actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await ProyectoExists(proyecto.Id))
                    return NotFound();

                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al actualizar proyecto {@Proyecto}", proyecto);

                ModelState.AddModelError(string.Empty, $"No se pudo actualizar el proyecto. Detalle: {ex.Message}");
                await CargarClientesSelectListAsync(proyecto.ClienteId);
                return View(proyecto);
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var proyecto = await _context.Proyectos
                .FirstOrDefaultAsync(p => p.Id == id);

            if (proyecto == null)
            {
                TempData["Error"] = "El proyecto ya no existe.";
                return RedirectToAction(nameof(Index));
            }

            var tieneOrdenes = await _context.OrdenesFabricacion
                .AnyAsync(o => o.ProyectoId == id);

            if (tieneOrdenes)
            {
                TempData["Error"] = "No se puede eliminar el proyecto porque ya tiene órdenes de fabricación relacionadas.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                _context.Proyectos.Remove(proyecto);
                await _context.SaveChangesAsync();

                TempData["Ok"] = $"Proyecto '{proyecto.Nombre}' eliminado correctamente.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar proyecto {ProyectoId}", id);
                TempData["Error"] = $"No se pudo eliminar el proyecto. Detalle: {ex.Message}";
            }

            return RedirectToAction(nameof(Index));
        }

        private async Task CargarClientesSelectListAsync(int? clienteSeleccionado = null)
        {
            var clientes = await _context.Clientes
                .AsNoTracking()
                .OrderBy(c => c.Nombre)
                .Select(c => new
                {
                    c.Id,
                    c.Nombre
                })
                .ToListAsync();

            ViewBag.Clientes = new SelectList(clientes, "Id", "Nombre", clienteSeleccionado);
        }

        private void LimpiarValidacionesDeNavegacion()
        {
            ModelState.Remove("Cliente");
            ModelState.Remove(nameof(Proyecto.Cliente));
        }

        private async Task<bool> ProyectoExists(int id)
        {
            return await _context.Proyectos.AnyAsync(e => e.Id == id);
        }
    }
}