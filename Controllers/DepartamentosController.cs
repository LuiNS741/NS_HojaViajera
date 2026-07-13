using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NS_ERP.Controllers
{
    public class DepartamentosController : Controller
    {
        private readonly AppDbContext _context;

        public DepartamentosController(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Index()
        {
            var listaDepartamentos = await _context.Departamentos
                .OrderBy(d => d.Nombre)
                .ToListAsync();
            return View(listaDepartamentos);
        }

        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();
            var departamento = await _context.Departamentos.FirstOrDefaultAsync(m => m.Id == id);
            if (departamento == null) return NotFound();

            return View(departamento);
        }

        public async Task<IActionResult> Create()
        {
            await CargarUsuariosParaJefe(null);
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("Id,Nombre,JefeCorreo,CorreosEscalamiento")] Departamento departamento)
        {
            if (ModelState.IsValid)
            {
                departamento.Nombre = departamento.Nombre?.Trim() ?? string.Empty;
                departamento.JefeCorreo = NormalizarCorreos(departamento.JefeCorreo);
                departamento.CorreosEscalamiento = NormalizarCorreos(departamento.CorreosEscalamiento);

                _context.Add(departamento);
                await _context.SaveChangesAsync();
                await MarcarJefeYEscalamiento(departamento);
                return RedirectToAction(nameof(Index));
            }

            await CargarUsuariosParaJefe(departamento.JefeCorreo);
            return View(departamento);
        }

        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();
            var departamento = await _context.Departamentos.FindAsync(id);
            if (departamento == null) return NotFound();
            await CargarUsuariosParaJefe(departamento.JefeCorreo);
            return View(departamento);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Nombre,JefeCorreo,CorreosEscalamiento")] Departamento departamento)
        {
            if (id != departamento.Id) return NotFound();

            if (ModelState.IsValid)
            {
                var actual = await _context.Departamentos.FindAsync(id);
                if (actual == null) return NotFound();

                actual.Nombre = departamento.Nombre?.Trim() ?? string.Empty;
                actual.JefeCorreo = NormalizarCorreos(departamento.JefeCorreo);
                actual.CorreosEscalamiento = NormalizarCorreos(departamento.CorreosEscalamiento);

                await _context.SaveChangesAsync();
                await MarcarJefeYEscalamiento(actual);
                return RedirectToAction(nameof(Index));
            }

            await CargarUsuariosParaJefe(departamento.JefeCorreo);
            return View(departamento);
        }

        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();
            var departamento = await _context.Departamentos.FirstOrDefaultAsync(m => m.Id == id);
            if (departamento == null) return NotFound();
            return View(departamento);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var departamento = await _context.Departamentos.FindAsync(id);
            if (departamento != null)
            {
                _context.Departamentos.Remove(departamento);
            }
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private async Task CargarUsuariosParaJefe(string? selectedCorreo)
        {
            var usuarios = await _context.Usuarios
                .Where(u => u.EsActivo)
                .OrderBy(u => u.Departamento)
                .ThenBy(u => u.Nombre)
                .Select(u => new SelectListItem
                {
                    Value = u.Correo,
                    Text = u.Nombre + " - " + u.Departamento + " - " + u.Correo,
                    Selected = u.Correo == selectedCorreo
                })
                .ToListAsync();

            usuarios.Insert(0, new SelectListItem { Value = "", Text = "-- Sin jefe configurado --" });
            ViewBag.UsuariosJefe = usuarios;
        }

        private async Task MarcarJefeYEscalamiento(Departamento departamento)
        {
            var jefeCorreo = NormalizarCorreos(departamento.JefeCorreo);
            if (!string.IsNullOrWhiteSpace(jefeCorreo))
            {
                var jefe = await _context.Usuarios.FirstOrDefaultAsync(u => u.Correo == jefeCorreo);
                if (jefe != null)
                {
                    jefe.EsJefeDepartamento = true;
                    jefe.RecibeEscalamiento = true;
                    jefe.PuedeVerMetricas = true;
                    jefe.Rol = jefe.Rol == "Usuario" ? "JefeArea" : jefe.Rol;
                    jefe.Departamento = departamento.Nombre;
                }
            }

            var correos = SepararCorreos(departamento.CorreosEscalamiento).ToList();
            if (correos.Any())
            {
                var usuariosEscalamiento = await _context.Usuarios
                    .Where(u => correos.Contains(u.Correo))
                    .ToListAsync();

                foreach (var usuario in usuariosEscalamiento)
                {
                    usuario.RecibeEscalamiento = true;
                    usuario.PuedeVerMetricas = true;
                }
            }

            await _context.SaveChangesAsync();
        }

        private static IEnumerable<string> SepararCorreos(string? correos)
        {
            if (string.IsNullOrWhiteSpace(correos)) return Enumerable.Empty<string>();
            return correos
                .Split(new[] { ',', ';', '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Trim().ToLowerInvariant())
                .Where(c => !string.IsNullOrWhiteSpace(c));
        }

        private static string? NormalizarCorreos(string? correos)
        {
            var lista = SepararCorreos(correos).Distinct().ToList();
            return lista.Any() ? string.Join(",", lista) : null;
        }
    }
}
