using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;
using NS_ERP.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace NS_ERP.Controllers
{
    public class CreacionOFRequest
    {
        public string Id { get; set; }
        public int ClienteId { get; set; }
        public int ProyectoId { get; set; }
        public string TipoProceso { get; set; }
        public string? DepartamentoOrigen { get; set; }
        public List<TareaRequest> Tareas { get; set; }
    }

    public class TareaRequest
    {
        public int? IdEjecucion { get; set; }
        public string PlantillaId { get; set; }
        public string NombreTarea { get; set; }
        public string Departamento { get; set; }
        public string? UsuarioAsignado { get; set; }
        public double DuracionHoras { get; set; }
        public string? DependeDe_ID { get; set; }
        public bool RequiereEvidencia { get; set; }
        public string? Fase { get; set; }
    }

    public class OrdenesFabricacionController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IEmailSender _emailSender;

        public OrdenesFabricacionController(AppDbContext context, IEmailSender emailSender)
        {
            _context = context;
            _emailSender = emailSender;
        }

        public IActionResult Index() => View();

        public IActionResult Create() => View();

        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return NotFound();

            id = WebUtility.UrlDecode(id).Trim();

            var orden = await _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (orden == null)
                return NotFound();

            await CargarCatalogosEdicionOrdenAsync();

            return View(orden);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, OrdenFabricacion form)
        {
            if (string.IsNullOrWhiteSpace(id))
                return NotFound();

            id = WebUtility.UrlDecode(id).Trim();

            var orden = await _context.OrdenesFabricacion
                .FirstOrDefaultAsync(o => o.Id == id);

            if (orden == null)
                return NotFound();

            ModelState.Remove("Cliente");
            ModelState.Remove("Proyecto");
            ModelState.Remove("TareasEjecucion");
            ModelState.Remove("Tareas");
            ModelState.Remove("Notificaciones");

            if (form.ClienteId <= 0)
                ModelState.AddModelError(nameof(form.ClienteId), "Selecciona un cliente.");

            if (form.ProyectoId <= 0)
                ModelState.AddModelError(nameof(form.ProyectoId), "Selecciona un proyecto.");

            var existeCliente = await _context.Clientes
                .AnyAsync(c => c.Id == form.ClienteId);

            if (!existeCliente)
                ModelState.AddModelError(nameof(form.ClienteId), "El cliente seleccionado no existe.");

            var existeProyecto = await _context.Proyectos
                .AnyAsync(p => p.Id == form.ProyectoId);

            if (!existeProyecto)
                ModelState.AddModelError(nameof(form.ProyectoId), "El proyecto seleccionado no existe.");

            if (existeProyecto)
            {
                var proyectoPerteneceCliente = await _context.Proyectos
                    .AnyAsync(p => p.Id == form.ProyectoId && p.ClienteId == form.ClienteId);

                if (!proyectoPerteneceCliente)
                    ModelState.AddModelError(nameof(form.ProyectoId), "El proyecto seleccionado no pertenece al cliente.");
            }

            if (!ModelState.IsValid)
            {
                orden.ClienteId = form.ClienteId;
                orden.ProyectoId = form.ProyectoId;
                orden.TipoProceso = form.TipoProceso;
                orden.DepartamentoOrigen = form.DepartamentoOrigen;

                await CargarCatalogosEdicionOrdenAsync();

                return View(orden);
            }

            orden.ClienteId = form.ClienteId;
            orden.ProyectoId = form.ProyectoId;

            orden.TipoProceso = string.IsNullOrWhiteSpace(form.TipoProceso)
                ? orden.TipoProceso
                : form.TipoProceso.Trim();

            orden.DepartamentoOrigen = string.IsNullOrWhiteSpace(form.DepartamentoOrigen)
                ? orden.DepartamentoOrigen
                : form.DepartamentoOrigen.Trim();

            await _context.SaveChangesAsync();

            TempData["Ok"] = $"Orden {orden.Id} actualizada correctamente.";

            return RedirectToAction(nameof(Index));
        }

        [HttpGet("OrdenesFabricacion/EditarTareas/{id}")]
        public async Task<IActionResult> EditarTareas(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return RedirectToAction(nameof(Index));

            id = WebUtility.UrlDecode(id).Trim();

            var orden = await _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (orden == null)
            {
                /*
                 * Si se intenta abrir un folio viejo que ya no existe
                 * (por ejemplo OF-20260528-160628), no dejamos al usuario en 404.
                 * Redirigimos al editor de la OF abierta más reciente.
                 */
                var ultimaOrden = await _context.OrdenesFabricacion
                    .AsNoTracking()
                    .OrderByDescending(o => o.FechaRegistro)
                    .Select(o => o.Id)
                    .FirstOrDefaultAsync();

                if (!string.IsNullOrWhiteSpace(ultimaOrden))
                {
                    TempData["Warning"] = $"La OF {id} no existe o fue eliminada. Se abrió la hoja viajera más reciente.";
                    return RedirectToAction(nameof(EditarTareas), new { id = ultimaOrden });
                }

                return RedirectToAction(nameof(Index));
            }

            ViewData["Title"] = "Editar Tareas";
            ViewData["ActiveMenu"] = "HojaViajera";

            return View(orden);
        }

        [HttpGet("OrdenesFabricacion/CatalogoUsuarios")]
        public async Task<IActionResult> CatalogoUsuarios()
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
                    esJefeDepartamento = u.EsJefeDepartamento,
                    recibeEscalamiento = u.RecibeEscalamiento
                })
                .ToListAsync();

            return Ok(new
            {
                ok = true,
                total = usuarios.Count,
                usuarios
            });
        }

        [HttpGet("OrdenesFabricacion/CatalogoDepartamentos")]
        public async Task<IActionResult> CatalogoDepartamentos()
        {
            var departamentos = await _context.Departamentos
                .AsNoTracking()
                .OrderBy(d => d.Nombre)
                .Select(d => new
                {
                    id = d.Id,
                    nombre = d.Nombre
                })
                .ToListAsync();

            return Ok(new
            {
                ok = true,
                total = departamentos.Count,
                departamentos
            });
        }

        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id))
                return NotFound();

            var orden = await _context.OrdenesFabricacion.FindAsync(id);

            if (orden == null)
                return NotFound();

            return View(orden);
        }

        [HttpGet("OrdenesFabricacion/Datos")]
        [HttpGet("api/ordenesfabricacion")]
        public async Task<IActionResult> GetOrdenes()
        {
            var ordenes = await _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .Select(o => new
                {
                    id = o.Id,
                    cliente = o.Cliente != null ? o.Cliente.Nombre : "",
                    proyecto = o.Proyecto != null ? o.Proyecto.Nombre : "",
                    tipoProceso = o.TipoProceso,
                    estadoGlobal = o.EstadoGlobal,
                    fechaRegistro = o.FechaRegistro
                })
                .OrderByDescending(o => o.fechaRegistro)
                .ToListAsync();

            return Ok(ordenes);
        }

        [HttpGet("OrdenesFabricacion/MisPendientes")]
        [HttpGet("api/ordenesfabricacion/mis-pendientes")]
        public async Task<IActionResult> GetMisPendientes(
            [FromQuery] string correo,
            [FromQuery] string depto,
            [FromQuery] bool esAdmin)
        {
            var query = _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .AsQueryable();

            if (esAdmin)
            {
                var todas = await query
                    .OrderByDescending(o => o.FechaRegistro)
                    .Select(o => new
                    {
                        id = o.Id,
                        cliente = o.Cliente != null ? o.Cliente.Nombre : "",
                        proyecto = o.Proyecto != null ? o.Proyecto.Nombre : "",
                        tipoProceso = o.TipoProceso,
                        estadoGlobal = o.EstadoGlobal,
                        fechaRegistro = o.FechaRegistro
                    })
                    .ToListAsync();

                return Ok(todas);
            }

            var deptoSeguro = ClaveTexto(depto ?? "");
            var correoSeguro = correo ?? "";

            var tareas = await _context.TareasEjecucion
                .Where(t =>
                    t.Estatus == "Pendiente" ||
                    t.Estatus == "En Proceso" ||
                    t.Estatus == "Liberada" ||
                    t.Estatus == "Asignada")
                .Select(t => new
                {
                    t.OrdenFabricacionId,
                    t.UsuarioAsignado,
                    t.Departamento
                })
                .ToListAsync();

            var ofIdsConTareasMias = tareas
                .Where(t =>
                    string.Equals(t.UsuarioAsignado, correoSeguro, StringComparison.OrdinalIgnoreCase) ||
                    (
                        string.IsNullOrWhiteSpace(t.UsuarioAsignado) &&
                        ClaveTexto(t.Departamento).Contains(deptoSeguro)
                    ))
                .Select(t => t.OrdenFabricacionId)
                .Distinct()
                .ToList();

            var pendientes = await query
                .Where(o => ofIdsConTareasMias.Contains(o.Id))
                .OrderByDescending(o => o.FechaRegistro)
                .Select(o => new
                {
                    id = o.Id,
                    cliente = o.Cliente != null ? o.Cliente.Nombre : "",
                    proyecto = o.Proyecto != null ? o.Proyecto.Nombre : "",
                    tipoProceso = o.TipoProceso,
                    estadoGlobal = o.EstadoGlobal,
                    fechaRegistro = o.FechaRegistro
                })
                .ToListAsync();

            return Ok(pendientes);
        }

        [HttpGet("api/ordenesfabricacion/seguimiento-pedidos")]
        public async Task<IActionResult> GetSeguimientoPedidos()
        {
            var ahora = DateTime.Now;

            var ordenes = await _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .ToListAsync();

            var tareas = await _context.TareasEjecucion.ToListAsync();
            var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();

            var listaOrdenes = ordenes.Select(o =>
            {
                var tareasOrden = tareas
                    .Where(t => t.OrdenFabricacionId == o.Id)
                    .ToList();

                var tareasActivas = tareasOrden
                    .Where(t =>
                        NormalizarEstatusTarea(t.Estatus) == "Pendiente" ||
                        NormalizarEstatusTarea(t.Estatus) == "En Proceso")
                    .ToList();

                var tareasRaiz = tareasOrden
                    .Count(t => t.FechaInicioReal.HasValue && t.FechaAsignacion == o.FechaRegistro);

                string departamentosActivos = "Sin tarea activa";

                if (o.EstadoGlobal == "Cerrado")
                {
                    departamentosActivos = "Orden Finalizada";
                }
                else if (tareasActivas.Any())
                {
                    departamentosActivos = string.Join(", ", tareasActivas
                        .Select(t => ResolverDepartamentoDesdeCatalogo(
                            NormalizarDepartamentoOperativo(t.Departamento, t.NombreTarea, t.Fase, o.TipoProceso),
                            departamentosCatalogo,
                            t.Departamento ?? "SIN ASIGNAR"))
                        .Distinct());
                }

                var fechaInicio = o.FechaRegistro;

                var fechaCompromiso = tareasOrden.Any()
                    ? tareasOrden.Max(t => t.FechaPlaneada)
                    : fechaInicio.AddDays(7);

                var horasTrabajo = tareasOrden.Sum(t => ObtenerHorasProgramadas(t));

                var leadTimeHoras = tareasOrden.Any()
                    ? Math.Max(0, (fechaCompromiso - fechaInicio).TotalHours)
                    : 0;

                var vencidas = tareasOrden
                    .Count(t =>
                        NormalizarEstatusTarea(t.Estatus) != "Completada" &&
                        NormalizarEstatusTarea(t.Estatus) != "Bloqueada" &&
                        NormalizarEstatusTarea(t.Estatus) != "Cancelada" &&
                        ahora > t.FechaPlaneada);

                var estatusGlobal = o.EstadoGlobal == "Cerrado"
                    ? "Cerrado"
                    : vencidas > 0
                        ? "Atrasado"
                        : "En Tiempo";

                var completadas = tareasOrden.Count(t => NormalizarEstatusTarea(t.Estatus) == "Completada");
                var pendientes = tareasOrden.Count(t => NormalizarEstatusTarea(t.Estatus) == "Pendiente");
                var enProceso = tareasOrden.Count(t => NormalizarEstatusTarea(t.Estatus) == "En Proceso");
                var bloqueadas = tareasOrden.Count(t => NormalizarEstatusTarea(t.Estatus) == "Bloqueada");

                var avance = tareasOrden.Any()
                    ? Math.Round((double)completadas / tareasOrden.Count * 100, 2)
                    : 0;

                return new
                {
                    id = o.Id,
                    pedido = $"{o.Id}\n{(o.Cliente != null ? o.Cliente.Nombre : "")} -\n{(o.Proyecto != null ? o.Proyecto.Nombre : "")}",
                    cliente = o.Cliente != null ? o.Cliente.Nombre : "",
                    proyecto = o.Proyecto != null ? o.Proyecto.Nombre : "",
                    tipoProceso = o.TipoProceso,
                    fechaInicio,
                    fechaCompromiso,
                    estatus = estatusGlobal,
                    departamentoActivo = departamentosActivos,
                    estadoGlobalBruto = o.EstadoGlobal,
                    tareasTotales = tareasOrden.Count,
                    tareasCompletadas = completadas,
                    tareasPendientes = pendientes,
                    tareasEnProceso = enProceso,
                    tareasBloqueadas = bloqueadas,
                    tareasActivas = pendientes + enProceso,
                    tareasVencidas = vencidas,
                    tareasRaiz,
                    avance,
                    horasTrabajoProgramadas = Math.Round(horasTrabajo, 2),
                    leadTimeProgramadoHoras = Math.Round(leadTimeHoras, 2),
                    leadTimeProgramadoDias = Math.Round(leadTimeHoras / 24, 2)
                };
            })
            .OrderByDescending(x => x.estadoGlobalBruto == "Abierto")
            .ThenByDescending(x => x.fechaInicio)
            .ToList();

            return Ok(new
            {
                generado = ahora,
                metricas = new
                {
                    total = listaOrdenes.Count,
                    enTiempo = listaOrdenes.Count(x => x.estatus == "En Tiempo"),
                    atrasados = listaOrdenes.Count(x => x.estatus == "Atrasado"),
                    cerrados = listaOrdenes.Count(x => x.estatus == "Cerrado"),
                    horasTrabajoProgramadas = Math.Round(listaOrdenes.Sum(x => x.horasTrabajoProgramadas), 2),
                    leadTimePromedioHoras = listaOrdenes.Any()
                        ? Math.Round(listaOrdenes.Average(x => x.leadTimeProgramadoHoras), 2)
                        : 0
                },
                ordenes = listaOrdenes
            });
        }

        [HttpGet("OrdenesFabricacion/SugerenciasIA")]
        [HttpGet("api/ordenesfabricacion/sugerencias-ia")]
        public async Task<IActionResult> GetSugerenciaIA([FromQuery] string cliente)
        {
            var historial = await _context.OrdenesFabricacion
                .Include(o => o.Cliente)
                .Where(o => o.Cliente.Nombre == cliente && o.EstadoGlobal == "Cerrado")
                .ToListAsync();

            if (!historial.Any())
            {
                return Ok(new
                {
                    mensaje = "Cliente nuevo o sin historial cerrado.",
                    rutaSugerida = "NS Equipo"
                });
            }

            var rutaMasUsada = historial
                .GroupBy(x => x.TipoProceso)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;

            return Ok(new
            {
                mensaje = $"Basado en {historial.Count} proyectos previos, la ruta óptima es '{rutaMasUsada}'.",
                rutaSugerida = rutaMasUsada
            });
        }

        [HttpGet("OrdenesFabricacion/Plantillas/{ruta}")]
        [HttpGet("api/ordenesfabricacion/plantillas/{ruta}")]
        public async Task<IActionResult> GetPlantillasPorRuta(string ruta)
        {
            try
            {
                var plantillas = await _context.PlantillasTareas
                    .Where(p => p.Ruta == ruta)
                    .OrderBy(p => p.OrdenSecuencial)
                    .ToListAsync();

                return Ok(plantillas);
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    error = "Fallo SQL al leer plantillas",
                    detalle = errorMsg
                });
            }
        }

        [HttpPost("OrdenesFabricacion/CrearDesdeJson")]
        [HttpPost("api/ordenesfabricacion")]
        public async Task<IActionResult> PostOrden([FromBody] CreacionOFRequest req)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                if (req == null || req.Tareas == null || !req.Tareas.Any())
                    return BadRequest("Formato de datos inválido.");

                if (string.IsNullOrWhiteSpace(req.Id))
                    return BadRequest("El folio de la OF es obligatorio.");

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();

                if (req.Tareas.Any(t => t.PlantillaId == "CUSTOM"))
                {
                    if (!await _context.PlantillasTareas.AnyAsync(p => p.Id == "CUSTOM"))
                    {
                        var deptoValidoDefault = departamentosCatalogo.FirstOrDefault() ?? "TI";

                        _context.PlantillasTareas.Add(new PlantillaTarea
                        {
                            Id = "CUSTOM",
                            NombreTarea = "Paso Adicional",
                            OrdenSecuencial = 99,
                            DuracionHoras = 4,
                            Ruta = req.TipoProceso,
                            DepartamentoDefault = deptoValidoDefault,
                            RequiereEvidencia = true,
                            Fase = "TAREAS EXTRA"
                        });

                        await _context.SaveChangesAsync();
                    }
                }

                var deptoOrigenNormalizado = NormalizarDepartamentoOperativo(req.DepartamentoOrigen, "", "", req.TipoProceso);

                var deptoSeguro = ResolverDepartamentoDesdeCatalogo(
                    deptoOrigenNormalizado,
                    departamentosCatalogo,
                    "TI");

                var fechaBase = DateTime.Now;

                var orden = new OrdenFabricacion
                {
                    Id = req.Id.Trim(),
                    ClienteId = req.ClienteId,
                    ProyectoId = req.ProyectoId,
                    TipoProceso = req.TipoProceso,
                    DepartamentoOrigen = deptoSeguro,
                    EstadoGlobal = "Abierto",
                    FechaRegistro = fechaBase
                };

                _context.OrdenesFabricacion.Add(orden);

                var timeline = CalcularTimelineProgramado(req.Tareas, fechaBase);

                foreach (var plan in timeline)
                {
                    var t = plan.Tarea;

                    var deptoOperativo = NormalizarDepartamentoOperativo(
                        t.Departamento,
                        t.NombreTarea,
                        t.Fase,
                        req.TipoProceso);

                    var deptoTareaSeguro = ResolverDepartamentoDesdeCatalogo(
                        deptoOperativo,
                        departamentosCatalogo,
                        deptoSeguro);

                    var usuarioSeguro = ResolverResponsableOperativo(
                        t.UsuarioAsignado,
                        deptoTareaSeguro,
                        t.NombreTarea,
                        t.Fase,
                        req.TipoProceso,
                        usuariosCatalogo);

                    _context.TareasEjecucion.Add(new TareaEjecucion
                    {
                        OrdenFabricacionId = orden.Id,
                        PlantillaTareaId = t.PlantillaId,
                        NombreTarea = t.NombreTarea,
                        Departamento = deptoTareaSeguro,
                        UsuarioAsignado = string.IsNullOrWhiteSpace(usuarioSeguro) ? null : usuarioSeguro,

                        FechaAsignacion = plan.InicioProgramado,
                        FechaPlaneada = plan.FinProgramado,

                        FechaInicioReal = plan.EsRaiz ? fechaBase : null,
                        FechaCompletada = null,

                        DuracionProgramadaHoras = t.DuracionHoras > 0 ? t.DuracionHoras : 1,
                        DuracionRealHoras = 0,
                        HorasRetraso = 0,

                        Estatus = plan.EsRaiz ? "Pendiente" : "Bloqueada",
                        RequiereEvidencia = t.RequiereEvidencia,
                        Fase = t.Fase,
                        NivelEscalamiento = 1,
                        NotificacionLiberacionEnviada = false,
                        NotificacionVencimientoEnviada = false,
                        VecesNotificado = 0
                    });
                }

                await _context.SaveChangesAsync();

                var tareasLiberadas = await _context.TareasEjecucion
                    .Where(x => x.OrdenFabricacionId == orden.Id && x.Estatus == "Pendiente")
                    .ToListAsync();

                foreach (var tareaLiberada in tareasLiberadas)
                {
                    await NotificarTareaLiberadaAsync(tareaLiberada, orden.Id);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                var fechaCompromiso = timeline.Any()
                    ? timeline.Max(t => t.FinProgramado)
                    : fechaBase;

                var horasTrabajo = timeline.Sum(t => t.DuracionHoras);
                var leadTimeHoras = Math.Max(0, (fechaCompromiso - fechaBase).TotalHours);

                return Ok(new
                {
                    id = orden.Id,
                    mensaje = "Guardado con éxito",
                    tareas = timeline.Count,
                    tareasRaiz = timeline.Count(t => t.EsRaiz),
                    horasTrabajoProgramadas = Math.Round(horasTrabajo, 2),
                    leadTimeProgramadoHoras = Math.Round(leadTimeHoras, 2),
                    leadTimeProgramadoDias = Math.Round(leadTimeHoras / 24, 2),
                    fechaInicio = fechaBase,
                    fechaCompromiso
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    error = "Fallo al Crear",
                    detalle = errorMsg
                });
            }
        }

        [HttpPut("OrdenesFabricacion/{id}/TareasEdit")]
        [HttpPut("api/ordenesfabricacion/{id}/tareas-edit")]
        public async Task<IActionResult> EditarTareasOF(string id, [FromBody] CreacionOFRequest req)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                if (string.IsNullOrWhiteSpace(id))
                    return BadRequest(new { error = "El id de la OF es obligatorio." });

                id = WebUtility.UrlDecode(id).Trim();

                if (req == null || req.Tareas == null || !req.Tareas.Any())
                    return BadRequest(new { error = "Debes enviar al menos una tarea." });

                var orden = await _context.OrdenesFabricacion
                    .FirstOrDefaultAsync(o => o.Id == id);

                if (orden == null)
                    return NotFound(new { error = "OF no encontrada." });

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();

                var tareasActuales = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == id)
                    .ToListAsync();

                var idsRequest = req.Tareas
                    .Where(t => t.IdEjecucion.HasValue)
                    .Select(t => t.IdEjecucion.Value)
                    .ToList();

                var tareasCompletadasQueIntentanEliminar = tareasActuales
                    .Where(t => !idsRequest.Contains(t.Id) && NormalizarEstatusTarea(t.Estatus) == "Completada")
                    .Select(t => new { t.Id, t.NombreTarea })
                    .ToList();

                var tareasAEliminar = tareasActuales
                    .Where(t => !idsRequest.Contains(t.Id) && NormalizarEstatusTarea(t.Estatus) != "Completada")
                    .ToList();

                if (tareasAEliminar.Any())
                    _context.TareasEjecucion.RemoveRange(tareasAEliminar);

                var fechaAhora = DateTime.Now;

                var deptoSeguro = ResolverDepartamentoDesdeCatalogo(
                    "TI",
                    departamentosCatalogo,
                    departamentosCatalogo.FirstOrDefault() ?? "TI");

                var cambios = new List<object>();
                var creadas = new List<TareaEjecucion>();
                var actualizadas = new List<TareaEjecucion>();

                foreach (var reqT in req.Tareas)
                {
                    if (string.IsNullOrWhiteSpace(reqT.NombreTarea))
                        continue;

                    reqT.PlantillaId = NormalizarPlantillaEditor(reqT.PlantillaId);

                    var deptoOperativo = NormalizarDepartamentoOperativo(
                        reqT.Departamento,
                        reqT.NombreTarea,
                        reqT.Fase,
                        orden.TipoProceso);

                    var deptoTareaSeguro = ResolverDepartamentoDesdeCatalogo(
                        deptoOperativo,
                        departamentosCatalogo,
                        deptoSeguro);

                    var usuarioSeguro = ResolverResponsableOperativo(
                        reqT.UsuarioAsignado,
                        deptoTareaSeguro,
                        reqT.NombreTarea,
                        reqT.Fase,
                        orden.TipoProceso,
                        usuariosCatalogo);

                    await AsegurarPlantillaEditorAsync(reqT, orden, deptoTareaSeguro);

                    if (reqT.IdEjecucion.HasValue)
                    {
                        var tareaEx = tareasActuales
                            .FirstOrDefault(t => t.Id == reqT.IdEjecucion.Value);

                        if (tareaEx == null)
                            continue;

                        if (NormalizarEstatusTarea(tareaEx.Estatus) == "Completada")
                            continue;

                        var antes = new
                        {
                            tareaEx.NombreTarea,
                            tareaEx.Departamento,
                            tareaEx.UsuarioAsignado,
                            tareaEx.DuracionProgramadaHoras,
                            tareaEx.RequiereEvidencia,
                            tareaEx.Fase,
                            tareaEx.Estatus
                        };

                        tareaEx.PlantillaTareaId = reqT.PlantillaId;
                        tareaEx.NombreTarea = reqT.NombreTarea.Trim();
                        tareaEx.Departamento = deptoTareaSeguro;
                        tareaEx.UsuarioAsignado = string.IsNullOrWhiteSpace(usuarioSeguro) ? null : usuarioSeguro;
                        tareaEx.DuracionProgramadaHoras = reqT.DuracionHoras > 0 ? reqT.DuracionHoras : 1;
                        tareaEx.RequiereEvidencia = reqT.RequiereEvidencia;
                        tareaEx.Fase = string.IsNullOrWhiteSpace(reqT.Fase) ? "Fase General" : reqT.Fase.Trim();

                        var estatusPorDependencia = ResolverEstatusPorDependencia(
                            tareasActuales,
                            req.Tareas,
                            reqT.DependeDe_ID,
                            tareaEx.Id);

                        var estatusActual = NormalizarEstatusTarea(tareaEx.Estatus);

                        if (estatusActual == "Bloqueada" && estatusPorDependencia == "Pendiente")
                        {
                            tareaEx.Estatus = "Pendiente";
                            tareaEx.FechaAsignacion = fechaAhora;
                            tareaEx.FechaInicioReal = fechaAhora;
                            tareaEx.FechaPlaneada = fechaAhora.AddHours(tareaEx.DuracionProgramadaHoras);
                            tareaEx.NotificacionLiberacionEnviada = false;
                        }
                        else if (estatusPorDependencia == "Bloqueada")
                        {
                            tareaEx.Estatus = "Bloqueada";
                            tareaEx.FechaInicioReal = null;
                            tareaEx.FechaPlaneada = tareaEx.FechaAsignacion.AddHours(tareaEx.DuracionProgramadaHoras);
                        }
                        else
                        {
                            var inicioBase = tareaEx.FechaInicioReal ?? tareaEx.FechaAsignacion;
                            tareaEx.FechaPlaneada = inicioBase.AddHours(tareaEx.DuracionProgramadaHoras);
                        }

                        actualizadas.Add(tareaEx);

                        cambios.Add(new
                        {
                            tareaEx.Id,
                            tareaEx.NombreTarea,
                            tipo = "Actualizada",
                            antes,
                            despues = new
                            {
                                tareaEx.NombreTarea,
                                tareaEx.Departamento,
                                tareaEx.UsuarioAsignado,
                                tareaEx.DuracionProgramadaHoras,
                                tareaEx.RequiereEvidencia,
                                tareaEx.Fase,
                                tareaEx.Estatus
                            }
                        });
                    }
                    else
                    {
                        var estatusNueva = ResolverEstatusPorDependencia(
                            tareasActuales,
                            req.Tareas,
                            reqT.DependeDe_ID,
                            null);

                        var duracion = reqT.DuracionHoras > 0 ? reqT.DuracionHoras : 1;

                        var nueva = new TareaEjecucion
                        {
                            OrdenFabricacionId = id,
                            PlantillaTareaId = reqT.PlantillaId,
                            NombreTarea = reqT.NombreTarea.Trim(),
                            Departamento = deptoTareaSeguro,
                            UsuarioAsignado = string.IsNullOrWhiteSpace(usuarioSeguro) ? null : usuarioSeguro,
                            FechaAsignacion = fechaAhora,
                            FechaPlaneada = fechaAhora.AddHours(duracion),
                            FechaInicioReal = estatusNueva == "Pendiente" ? fechaAhora : null,
                            FechaCompletada = null,
                            DuracionProgramadaHoras = duracion,
                            DuracionRealHoras = 0,
                            HorasRetraso = 0,
                            Estatus = estatusNueva,
                            RequiereEvidencia = reqT.RequiereEvidencia,
                            Fase = string.IsNullOrWhiteSpace(reqT.Fase) ? "Fase General" : reqT.Fase.Trim(),
                            NivelEscalamiento = 1,
                            NotificacionLiberacionEnviada = false,
                            NotificacionVencimientoEnviada = false,
                            VecesNotificado = 0
                        };

                        _context.TareasEjecucion.Add(nueva);
                        creadas.Add(nueva);

                        cambios.Add(new
                        {
                            id = 0,
                            nueva.NombreTarea,
                            tipo = "Creada",
                            nueva.Departamento,
                            nueva.UsuarioAsignado,
                            nueva.Estatus,
                            nueva.DuracionProgramadaHoras
                        });
                    }
                }

                await _context.SaveChangesAsync();

                var tareasRecalculadas = await RecalcularTimelineOperativoAsync(orden.Id);

                await _context.SaveChangesAsync();

                /*
                 * Después de recalcular, consultamos las tareas en memoria y notificamos solo
                 * las pendientes que aún no tienen notificación de liberación.
                 * No usamos NormalizarEstatusTarea dentro de IQueryable para evitar errores LINQ/EF.
                 */
                var tareasPostEdicion = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == orden.Id)
                    .ToListAsync();

                var pendientesParaNotificar = tareasPostEdicion
                    .Where(t => NormalizarEstatusTarea(t.Estatus) == "Pendiente" && !t.NotificacionLiberacionEnviada)
                    .ToList();

                foreach (var tareaLiberada in pendientesParaNotificar)
                {
                    await NotificarTareaLiberadaAsync(tareaLiberada, orden.Id);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    ok = true,
                    id = orden.Id,
                    mensaje = "Tareas editadas y timeline recalculado correctamente.",
                    revisadas = req.Tareas.Count,
                    creadas = creadas.Count,
                    actualizadas = actualizadas.Count,
                    eliminadas = tareasAEliminar.Count,
                    completadasProtegidas = tareasCompletadasQueIntentanEliminar.Count,
                    tareasRecalculadas,
                    notificacionesLiberacion = pendientesParaNotificar.Count,
                    detalle = cambios
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al Editar Tareas",
                    detalle = errorMsg
                });
            }
        }

        [HttpGet("OrdenesFabricacion/{id}/Tareas")]
        [HttpGet("api/ordenesfabricacion/{id}/tareas")]
        public async Task<IActionResult> GetTareas(string id)
        {
            try
            {
                var orden = await _context.OrdenesFabricacion.FindAsync(id);

                var tareasRaw = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == id)
                    .OrderBy(t => t.FechaAsignacion)
                    .ThenBy(t => t.FechaPlaneada)
                    .ThenBy(t => t.Id)
                    .ToListAsync();

                var tareasIds = tareasRaw.Select(t => t.Id).ToList();

                var bitacoras = await _context.BitacoraTareas
                    .Where(b => tareasIds.Contains(b.TareaEjecucionId))
                    .OrderByDescending(b => b.FechaRegistro)
                    .ToListAsync();

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();

                var tareas = tareasRaw.Select(t =>
                {
                    var inicioReal = t.FechaInicioReal;

                    var fechaCompromisoUsuario = inicioReal.HasValue
                        ? inicioReal.Value.AddHours(ObtenerHorasProgramadas(t))
                        : (DateTime?)null;

                    var estatusNormalizado = NormalizarEstatusTarea(t.Estatus);

                    var deptoNormalizado = ResolverDepartamentoDesdeCatalogo(
                        NormalizarDepartamentoOperativo(t.Departamento, t.NombreTarea, t.Fase, orden?.TipoProceso),
                        departamentosCatalogo,
                        t.Departamento ?? "SIN ASIGNAR");

                    return new
                    {
                        id = t.Id,
                        plantillaId = t.PlantillaTareaId,
                        nombreTarea = t.NombreTarea,
                        departamento = deptoNormalizado,
                        usuarioAsignado = t.UsuarioAsignado,
                        estatus = t.Estatus,
                        estatusNormalizado,

                        inicioProgramado = t.FechaAsignacion,
                        finProgramado = t.FechaPlaneada,

                        fechaAsignacion = t.FechaAsignacion,
                        fechaPlaneada = t.FechaPlaneada,

                        fechaInicioReal = t.FechaInicioReal,
                        fechaCompletada = t.FechaCompletada,
                        fechaCompromisoUsuario,

                        duracionHoras = ObtenerHorasProgramadas(t),
                        duracionRealHoras = Math.Round(ObtenerHorasReales(t, DateTime.Now), 2),
                        horasRetrasoPlan = Math.Round(ObtenerHorasRetrasoContraPlan(t, DateTime.Now), 2),
                        horasRetrasoUsuario = Math.Round(ObtenerHorasRetrasoContraUsuario(t, DateTime.Now), 2),

                        vecesNotificado = t.VecesNotificado,
                        ultimaNotificacionAtraso = t.UltimaNotificacionAtraso,
                        nivelEscalamiento = t.NivelEscalamiento,
                        requiereEvidencia = t.RequiereEvidencia,
                        fase = t.Fase,

                        avances = bitacoras
                            .Where(b => b.TareaEjecucionId == t.Id)
                            .Select(b => new
                            {
                                fecha = b.FechaRegistro,
                                usuario = b.Usuario,
                                comentario = b.Comentario,
                                archivo = b.RutaArchivo
                            })
                            .ToList()
                    };
                }).ToList();

                var fechaInicio = orden?.FechaRegistro ?? tareasRaw.Select(t => t.FechaAsignacion).DefaultIfEmpty(DateTime.Now).Min();

                var fechaFin = tareasRaw.Any()
                    ? tareasRaw.Max(t => t.FechaPlaneada)
                    : fechaInicio;

                return Ok(new
                {
                    estadoGlobal = orden != null ? orden.EstadoGlobal : "Desconocido",
                    timeline = new
                    {
                        fechaInicio,
                        fechaFinProgramada = fechaFin,
                        horasTrabajoProgramadas = Math.Round(tareasRaw.Sum(ObtenerHorasProgramadas), 2),
                        leadTimeProgramadoHoras = Math.Round(Math.Max(0, (fechaFin - fechaInicio).TotalHours), 2),
                        leadTimeProgramadoDias = Math.Round(Math.Max(0, (fechaFin - fechaInicio).TotalHours) / 24, 2),
                        tareasRaiz = tareasRaw.Count(t => t.FechaInicioReal.HasValue && t.FechaInicioReal.Value == fechaInicio)
                    },
                    tareas
                });
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    error = "Fallo al leer tareas",
                    detalle = errorMsg
                });
            }
        }

        [HttpGet("OrdenesFabricacion/{id}/Timeline")]
        [HttpGet("api/ordenesfabricacion/{id}/timeline")]
        [HttpGet("OrdenesFabricacion/Timeline")]
        public async Task<IActionResult> GetTimelineOF(string? id, [FromQuery] string? ordenId)
        {
            try
            {
                var idBuscado = !string.IsNullOrWhiteSpace(ordenId)
                    ? ordenId
                    : id;

                idBuscado = WebUtility.UrlDecode(idBuscado ?? "").Trim();

                if (string.IsNullOrWhiteSpace(idBuscado))
                {
                    return BadRequest(new
                    {
                        ok = false,
                        mensaje = "Debes indicar el id de la OF."
                    });
                }

                var orden = await _context.OrdenesFabricacion
                    .Include(o => o.Cliente)
                    .Include(o => o.Proyecto)
                    .FirstOrDefaultAsync(o => o.Id != null && o.Id.Trim() == idBuscado);

                if (orden == null)
                {
                    var disponibles = await _context.OrdenesFabricacion
                        .Include(o => o.Cliente)
                        .Include(o => o.Proyecto)
                        .OrderByDescending(o => o.FechaRegistro)
                        .Select(o => new
                        {
                            o.Id,
                            cliente = o.Cliente != null ? o.Cliente.Nombre : "",
                            proyecto = o.Proyecto != null ? o.Proyecto.Nombre : "",
                            o.TipoProceso,
                            o.EstadoGlobal,
                            o.FechaRegistro
                        })
                        .Take(10)
                        .ToListAsync();

                    return NotFound(new
                    {
                        ok = false,
                        mensaje = "OF no encontrada.",
                        idBuscado,
                        disponibles
                    });
                }

                var tareas = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == orden.Id)
                    .OrderBy(t => t.FechaAsignacion)
                    .ThenBy(t => t.FechaPlaneada)
                    .ThenBy(t => t.Id)
                    .ToListAsync();

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();

                var plantillaIds = tareas
                    .Select(t => t.PlantillaTareaId)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct()
                    .ToList();

                var plantillas = await _context.PlantillasTareas
                    .Where(p => plantillaIds.Contains(p.Id))
                    .ToListAsync();

                var dependencias = plantillas
                    .ToDictionary(p => p.Id, p => p.DependeDe_ID);

                var fechaInicio = orden.FechaRegistro;

                var fechaFinProgramada = tareas.Any()
                    ? tareas.Max(t => t.FechaPlaneada)
                    : fechaInicio;

                var horasTrabajo = tareas.Sum(ObtenerHorasProgramadas);
                var leadTimeHoras = Math.Max(0, (fechaFinProgramada - fechaInicio).TotalHours);

                var rutaCriticaIds = CalcularRutaCritica(tareas, dependencias);

                var ahora = DateTime.Now;

                var tareasDto = tareas.Select(t =>
                {
                    dependencias.TryGetValue(t.PlantillaTareaId, out var dependeDe);

                    var duracion = ObtenerHorasProgramadas(t);
                    var inicioReal = t.FechaInicioReal;

                    var compromisoUsuario = inicioReal.HasValue
                        ? inicioReal.Value.AddHours(duracion)
                        : (DateTime?)null;

                    var estatusNormalizado = NormalizarEstatusTarea(t.Estatus);

                    var departamentoNormalizado = ResolverDepartamentoDesdeCatalogo(
                        NormalizarDepartamentoOperativo(t.Departamento, t.NombreTarea, t.Fase, orden.TipoProceso),
                        departamentosCatalogo,
                        t.Departamento ?? "SIN ASIGNAR");

                    return new
                    {
                        id = t.Id,
                        plantillaId = t.PlantillaTareaId,
                        dependeDe,
                        nombreTarea = t.NombreTarea,
                        departamento = departamentoNormalizado,
                        usuarioAsignado = t.UsuarioAsignado,
                        estatus = t.Estatus,
                        estatusNormalizado,
                        fase = t.Fase,

                        inicioProgramado = t.FechaAsignacion,
                        finProgramado = t.FechaPlaneada,

                        inicioReal = t.FechaInicioReal,
                        finReal = t.FechaCompletada,
                        compromisoUsuario,

                        duracionProgramadaHoras = Math.Round(duracion, 2),
                        duracionRealHoras = Math.Round(ObtenerHorasReales(t, ahora), 2),
                        retrasoContraPlanHoras = Math.Round(ObtenerHorasRetrasoContraPlan(t, ahora), 2),
                        retrasoContraUsuarioHoras = Math.Round(ObtenerHorasRetrasoContraUsuario(t, ahora), 2),

                        esRaiz = string.IsNullOrWhiteSpace(dependeDe) || !plantillaIds.Contains(dependeDe),
                        enRutaCritica = rutaCriticaIds.Contains(t.Id),
                        requiereEvidencia = t.RequiereEvidencia,
                        tieneEvidencia = !string.IsNullOrWhiteSpace(t.RutaEvidencia)
                    };
                }).ToList();

                var porDepartamento = tareasDto
                    .GroupBy(t => t.departamento ?? "SIN ASIGNAR")
                    .Select(g =>
                    {
                        var ids = g.Select(x => x.id).ToHashSet();
                        var listaOriginal = tareas.Where(t => ids.Contains(t.Id)).ToList();

                        return new
                        {
                            departamento = g.Key,
                            tareas = g.Count(),
                            horasTrabajo = Math.Round(listaOriginal.Sum(ObtenerHorasProgramadas), 2),
                            completadas = g.Count(t => t.estatusNormalizado == "Completada"),
                            pendientes = g.Count(t => t.estatusNormalizado == "Pendiente"),
                            enProceso = g.Count(t => t.estatusNormalizado == "En Proceso"),
                            bloqueadas = g.Count(t => t.estatusNormalizado == "Bloqueada"),
                            activas = g.Count(t =>
                                t.estatusNormalizado == "Pendiente" ||
                                t.estatusNormalizado == "En Proceso"),
                            retrasoPlanHoras = Math.Round(listaOriginal.Sum(t => ObtenerHorasRetrasoContraPlan(t, ahora)), 2),
                            retrasoUsuarioHoras = Math.Round(listaOriginal.Sum(t => ObtenerHorasRetrasoContraUsuario(t, ahora)), 2)
                        };
                    })
                    .OrderByDescending(x => x.retrasoPlanHoras)
                    .ThenBy(x => x.departamento)
                    .ToList();

                var completadas = tareasDto.Count(t => t.estatusNormalizado == "Completada");
                var pendientes = tareasDto.Count(t => t.estatusNormalizado == "Pendiente");
                var enProceso = tareasDto.Count(t => t.estatusNormalizado == "En Proceso");
                var bloqueadas = tareasDto.Count(t => t.estatusNormalizado == "Bloqueada");

                return Ok(new
                {
                    ok = true,
                    generado = ahora,
                    orden = new
                    {
                        id = orden.Id,
                        cliente = orden.Cliente != null ? orden.Cliente.Nombre : "",
                        proyecto = orden.Proyecto != null ? orden.Proyecto.Nombre : "",
                        tipoProceso = orden.TipoProceso,
                        estadoGlobal = orden.EstadoGlobal,
                        fechaRegistro = orden.FechaRegistro
                    },
                    timeline = new
                    {
                        fechaInicio,
                        fechaFinProgramada,
                        horasTrabajoProgramadas = Math.Round(horasTrabajo, 2),
                        leadTimeProgramadoHoras = Math.Round(leadTimeHoras, 2),
                        leadTimeProgramadoDias = Math.Round(leadTimeHoras / 24, 2),
                        tareasTotales = tareas.Count,
                        tareasCompletadas = completadas,
                        tareasPendientes = pendientes,
                        tareasEnProceso = enProceso,
                        tareasBloqueadas = bloqueadas,
                        tareasActivas = pendientes + enProceso,
                        tareasRaiz = tareasDto.Count(t => t.esRaiz),
                        tareasRutaCritica = tareasDto.Count(t => t.enRutaCritica)
                    },
                    porDepartamento,
                    tareas = tareasDto
                });
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al leer timeline de OF",
                    detalle = errorMsg
                });
            }
        }


        [HttpPost("OrdenesFabricacion/{id}/RecalcularTimeline")]
        public async Task<IActionResult> RecalcularTimelineManual(string id)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                    return BadRequest(new { ok = false, mensaje = "Debes indicar el id de la OF." });

                id = WebUtility.UrlDecode(id).Trim();

                var ordenExiste = await _context.OrdenesFabricacion
                    .AnyAsync(o => o.Id == id);

                if (!ordenExiste)
                    return NotFound(new { ok = false, mensaje = "OF no encontrada." });

                var tareasRecalculadas = await RecalcularTimelineOperativoAsync(id);

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    ok = true,
                    ordenId = id,
                    tareasRecalculadas,
                    mensaje = "Timeline recalculado correctamente."
                });
            }
            catch (Exception ex)
            {
                var detalle = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al recalcular timeline",
                    detalle
                });
            }
        }


        [HttpGet("OrdenesFabricacion/SugerirResponsable")]
        public async Task<IActionResult> SugerirResponsable(
            [FromQuery] string? departamento,
            [FromQuery] string? nombreTarea,
            [FromQuery] string? fase,
            [FromQuery] string? tipoProceso,
            [FromQuery] string? usuarioActual)
        {
            try
            {
                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();
                var cargas = await ObtenerCargaUsuariosAsync();

                var deptoOperativo = NormalizarDepartamentoOperativo(
                    departamento,
                    nombreTarea,
                    fase,
                    tipoProceso);

                var deptoSeguro = ResolverDepartamentoDesdeCatalogo(
                    deptoOperativo,
                    departamentosCatalogo,
                    string.IsNullOrWhiteSpace(departamento) ? "TI" : departamento);

                var sugerencia = ResolverResponsableInteligente(
                    usuarioActual,
                    deptoSeguro,
                    nombreTarea,
                    fase,
                    tipoProceso,
                    usuariosCatalogo,
                    cargas);

                return Ok(new
                {
                    ok = true,
                    departamento = deptoSeguro,
                    tarea = nombreTarea,
                    fase,
                    tipoProceso,
                    sugerencia
                });
            }
            catch (Exception ex)
            {
                var detalle = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al sugerir responsable",
                    detalle
                });
            }
        }

        [HttpPost("OrdenesFabricacion/{id}/AutoAsignarResponsables")]
        public async Task<IActionResult> AutoAsignarResponsables(string id)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                    return BadRequest(new { ok = false, mensaje = "Debes indicar la OF." });

                id = WebUtility.UrlDecode(id).Trim();

                var orden = await _context.OrdenesFabricacion
                    .FirstOrDefaultAsync(o => o.Id == id);

                if (orden == null)
                    return NotFound(new { ok = false, mensaje = "OF no encontrada." });

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();
                var cargas = await ObtenerCargaUsuariosAsync();

                var tareas = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == id)
                    .OrderBy(t => t.FechaAsignacion)
                    .ThenBy(t => t.Id)
                    .ToListAsync();

                var detalle = new List<object>();
                var cambiosDepartamento = 0;
                var cambiosResponsable = 0;
                var revisadas = 0;

                foreach (var tarea in tareas)
                {
                    var estatus = NormalizarEstatusTarea(tarea.Estatus);

                    if (estatus == "Completada" || estatus == "Cancelada")
                        continue;

                    revisadas++;

                    var departamentoAnterior = tarea.Departamento;
                    var usuarioAnterior = tarea.UsuarioAsignado;

                    var deptoOperativo = NormalizarDepartamentoOperativo(
                        tarea.Departamento,
                        tarea.NombreTarea,
                        tarea.Fase,
                        orden.TipoProceso);

                    var deptoSeguro = ResolverDepartamentoDesdeCatalogo(
                        deptoOperativo,
                        departamentosCatalogo,
                        tarea.Departamento ?? "TI");

                    var sugerencia = ResolverResponsableInteligente(
                        tarea.UsuarioAsignado,
                        deptoSeguro,
                        tarea.NombreTarea,
                        tarea.Fase,
                        orden.TipoProceso,
                        usuariosCatalogo,
                        cargas);

                    if (!string.Equals(ClaveTexto(departamentoAnterior), ClaveTexto(deptoSeguro), StringComparison.OrdinalIgnoreCase))
                    {
                        tarea.Departamento = deptoSeguro;
                        cambiosDepartamento++;
                    }

                    if (!string.IsNullOrWhiteSpace(sugerencia?.Correo) &&
                        !string.Equals(usuarioAnterior ?? "", sugerencia.Correo, StringComparison.OrdinalIgnoreCase))
                    {
                        tarea.UsuarioAsignado = sugerencia.Correo;
                        cambiosResponsable++;
                    }

                    detalle.Add(new
                    {
                        tarea.Id,
                        tarea.NombreTarea,
                        estatus,
                        departamentoAnterior,
                        departamentoNuevo = tarea.Departamento,
                        responsableAnterior = usuarioAnterior,
                        responsableNuevo = tarea.UsuarioAsignado,
                        sugerencia
                    });
                }

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    ok = true,
                    ordenId = orden.Id,
                    revisadas,
                    cambiosDepartamento,
                    cambiosResponsable,
                    mensaje = $"IA operativa revisó {revisadas} tarea(s), actualizó {cambiosResponsable} responsable(s) y {cambiosDepartamento} departamento(s).",
                    detalle
                });
            }
            catch (Exception ex)
            {
                var detalle = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al autoasignar responsables",
                    detalle
                });
            }
        }

        [HttpGet("OrdenesFabricacion/{id}/NormalizarDepartamentos")]
        [HttpPut("OrdenesFabricacion/{id}/NormalizarDepartamentos")]
        [HttpPost("OrdenesFabricacion/{id}/NormalizarDepartamentos")]
        [HttpPut("api/ordenesfabricacion/{id}/normalizar-departamentos")]
        public async Task<IActionResult> NormalizarDepartamentosOF(string id)
        {
            try
            {
                id = WebUtility.UrlDecode(id ?? "").Trim();

                var orden = await _context.OrdenesFabricacion.FindAsync(id);

                if (orden == null)
                {
                    return NotFound(new
                    {
                        ok = false,
                        mensaje = "OF no encontrada.",
                        id
                    });
                }

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();

                var tareas = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == orden.Id)
                    .ToListAsync();

                var cambiosDepartamento = new List<object>();
                var cambiosResponsable = new List<object>();

                foreach (var tarea in tareas)
                {
                    var departamentoAnterior = tarea.Departamento;
                    var usuarioAnterior = tarea.UsuarioAsignado;

                    var departamentoOperativo = NormalizarDepartamentoOperativo(
                        tarea.Departamento,
                        tarea.NombreTarea,
                        tarea.Fase,
                        orden.TipoProceso);

                    var nuevoDepartamento = ResolverDepartamentoDesdeCatalogo(
                        departamentoOperativo,
                        departamentosCatalogo,
                        tarea.Departamento ?? "TI");

                    if (!string.Equals(ClaveTexto(departamentoAnterior), ClaveTexto(nuevoDepartamento), StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(departamentoAnterior, nuevoDepartamento, StringComparison.Ordinal))
                    {
                        tarea.Departamento = nuevoDepartamento;

                        cambiosDepartamento.Add(new
                        {
                            tarea.Id,
                            tarea.NombreTarea,
                            anterior = departamentoAnterior,
                            nuevo = nuevoDepartamento
                        });
                    }

                    var nuevoResponsable = ResolverResponsableOperativo(
                        tarea.UsuarioAsignado,
                        nuevoDepartamento,
                        tarea.NombreTarea,
                        tarea.Fase,
                        orden.TipoProceso,
                        usuariosCatalogo);

                    if (!string.Equals(usuarioAnterior ?? "", nuevoResponsable ?? "", StringComparison.OrdinalIgnoreCase))
                    {
                        tarea.UsuarioAsignado = string.IsNullOrWhiteSpace(nuevoResponsable) ? null : nuevoResponsable;

                        cambiosResponsable.Add(new
                        {
                            tarea.Id,
                            tarea.NombreTarea,
                            departamento = nuevoDepartamento,
                            anterior = usuarioAnterior,
                            nuevo = tarea.UsuarioAsignado
                        });
                    }
                }

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    ok = true,
                    ordenId = orden.Id,
                    tareasRevisadas = tareas.Count,
                    cambiosDepartamento = cambiosDepartamento.Count,
                    cambiosResponsable = cambiosResponsable.Count,
                    detalleDepartamentos = cambiosDepartamento,
                    detalleResponsables = cambiosResponsable
                });
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al normalizar departamentos/responsables",
                    detalle = errorMsg
                });
            }
        }

        [HttpGet("OrdenesFabricacion/{id}/NormalizarResponsables")]
        [HttpPut("OrdenesFabricacion/{id}/NormalizarResponsables")]
        [HttpPost("OrdenesFabricacion/{id}/NormalizarResponsables")]
        [HttpPut("api/ordenesfabricacion/{id}/normalizar-responsables")]
        public async Task<IActionResult> NormalizarResponsablesOF(string id)
        {
            try
            {
                id = WebUtility.UrlDecode(id ?? "").Trim();

                var orden = await _context.OrdenesFabricacion.FindAsync(id);

                if (orden == null)
                {
                    return NotFound(new
                    {
                        ok = false,
                        mensaje = "OF no encontrada.",
                        id
                    });
                }

                var departamentosCatalogo = await ObtenerDepartamentosCatalogoAsync();
                var usuariosCatalogo = await ObtenerUsuariosAsignacionAsync();

                var tareas = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == orden.Id)
                    .ToListAsync();

                var cambios = new List<object>();

                foreach (var tarea in tareas)
                {
                    var departamentoSeguro = ResolverDepartamentoDesdeCatalogo(
                        NormalizarDepartamentoOperativo(tarea.Departamento, tarea.NombreTarea, tarea.Fase, orden.TipoProceso),
                        departamentosCatalogo,
                        tarea.Departamento ?? "TI");

                    tarea.Departamento = departamentoSeguro;

                    var anterior = tarea.UsuarioAsignado;

                    var nuevo = ResolverResponsableOperativo(
                        tarea.UsuarioAsignado,
                        departamentoSeguro,
                        tarea.NombreTarea,
                        tarea.Fase,
                        orden.TipoProceso,
                        usuariosCatalogo);

                    if (!string.Equals(anterior ?? "", nuevo ?? "", StringComparison.OrdinalIgnoreCase))
                    {
                        tarea.UsuarioAsignado = string.IsNullOrWhiteSpace(nuevo) ? null : nuevo;

                        cambios.Add(new
                        {
                            tarea.Id,
                            tarea.NombreTarea,
                            departamento = departamentoSeguro,
                            anterior,
                            nuevo = tarea.UsuarioAsignado
                        });
                    }
                }

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    ok = true,
                    ordenId = orden.Id,
                    tareasRevisadas = tareas.Count,
                    cambios = cambios.Count,
                    detalle = cambios
                });
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    ok = false,
                    error = "Fallo al normalizar responsables",
                    detalle = errorMsg
                });
            }
        }

        [HttpPost("OrdenesFabricacion/Tareas/{idTarea}/Avances")]
        [HttpPost("api/ordenesfabricacion/tareas/{idTarea}/avances")]
        public async Task<IActionResult> AgregarAvanceTarea(
            int idTarea,
            [FromForm] string usuario,
            [FromForm] string comentario,
            [FromForm] IFormFile? archivo)
        {
            var tarea = await _context.TareasEjecucion.FindAsync(idTarea);

            if (tarea == null)
                return NotFound("La tarea no existe.");

            if (NormalizarEstatusTarea(tarea.Estatus) == "Completada")
                return BadRequest("No puedes nutrir una tarea que ya está completada.");

            string rutaEvidencia = null;

            if (archivo != null && archivo.Length > 0)
            {
                var folderPath = Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "wwwroot",
                    "avances",
                    tarea.OrdenFabricacionId);

                if (!Directory.Exists(folderPath))
                    Directory.CreateDirectory(folderPath);

                var fileName = $"Avance_{idTarea}_{DateTime.Now.Ticks}_{Path.GetFileName(archivo.FileName)}";
                var filePath = Path.Combine(folderPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await archivo.CopyToAsync(stream);
                }

                rutaEvidencia = $"/avances/{tarea.OrdenFabricacionId}/{fileName}";
            }

            var bitacora = new BitacoraTarea
            {
                TareaEjecucionId = idTarea,
                Usuario = usuario,
                Comentario = comentario,
                FechaRegistro = DateTime.Now,
                RutaArchivo = rutaEvidencia
            };

            _context.BitacoraTareas.Add(bitacora);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                mensaje = "Avance registrado correctamente"
            });
        }

        [HttpPut("OrdenesFabricacion/{id}/Cerrar")]
        [HttpPut("api/ordenesfabricacion/{id}/cerrar")]
        public async Task<IActionResult> CerrarOrdenManualmente(string id)
        {
            var orden = await _context.OrdenesFabricacion.FindAsync(id);

            if (orden == null)
                return NotFound();

            orden.EstadoGlobal = "Cerrado";
            await _context.SaveChangesAsync();

            return Ok();
        }

        [HttpPut("OrdenesFabricacion/Tareas/{idTarea}/Completar")]
        [HttpPut("api/ordenesfabricacion/tareas/{idTarea}/completar")]
        public async Task<IActionResult> CompletarTarea(
            int idTarea,
            [FromForm] string usuario,
            [FromForm] string? notas,
            [FromForm] IFormFile? archivo)
        {
            var actual = await _context.TareasEjecucion.FindAsync(idTarea);

            if (actual == null)
                return NotFound();

            if (actual.RequiereEvidencia && (archivo == null || archivo.Length == 0))
            {
                return BadRequest("Esta tarea requiere obligatoriamente una foto o PDF como evidencia.");
            }

            var ahora = DateTime.Now;

            actual.Estatus = "Completada";
            actual.FechaInicioReal ??= actual.FechaAsignacion;
            actual.FechaCompletada = ahora;

            if (ObtenerHorasProgramadas(actual) <= 0)
                actual.DuracionProgramadaHoras = Math.Max(0, (actual.FechaPlaneada - actual.FechaAsignacion).TotalHours);

            actual.DuracionRealHoras = Math.Max(0, (ahora - actual.FechaInicioReal.Value).TotalHours);
            actual.HorasRetraso = Math.Max(0, (ahora - actual.FechaPlaneada).TotalHours);
            actual.UsuarioCompleto = usuario;
            actual.NotasEvidencia = notas;
            actual.ComentarioCierre = notas;

            if (archivo != null && archivo.Length > 0)
            {
                var folderPath = Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "wwwroot",
                    "evidencias",
                    actual.OrdenFabricacionId);

                if (!Directory.Exists(folderPath))
                    Directory.CreateDirectory(folderPath);

                var fileName = $"{actual.PlantillaTareaId}_{Path.GetFileName(archivo.FileName)}";
                var filePath = Path.Combine(folderPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await archivo.CopyToAsync(stream);
                }

                actual.RutaEvidencia = $"/evidencias/{actual.OrdenFabricacionId}/{fileName}";
            }

            var dependientesIds = await _context.PlantillasTareas
                .Where(p => p.DependeDe_ID == actual.PlantillaTareaId)
                .Select(p => p.Id)
                .ToListAsync();

            var siguientesTareas = await _context.TareasEjecucion
                .Where(t =>
                    t.OrdenFabricacionId == actual.OrdenFabricacionId &&
                    t.Estatus == "Bloqueada" &&
                    dependientesIds.Contains(t.PlantillaTareaId))
                .ToListAsync();

            foreach (var tarea in siguientesTareas)
            {
                tarea.Estatus = "Pendiente";
                tarea.FechaInicioReal ??= ahora;

                if (ObtenerHorasProgramadas(tarea) <= 0)
                {
                    var duracion = await _context.PlantillasTareas
                        .Where(p => p.Id == tarea.PlantillaTareaId)
                        .Select(p => p.DuracionHoras)
                        .FirstOrDefaultAsync();

                    tarea.DuracionProgramadaHoras = duracion > 0 ? duracion : 1;
                }

                tarea.NivelEscalamiento = 1;
                tarea.NotificacionLiberacionEnviada = false;

                await NotificarTareaLiberadaAsync(tarea, actual.OrdenFabricacionId);
            }

            /*
             * EF Core no puede traducir NormalizarEstatusTarea(...) dentro de AnyAsync/Where.
             * Por eso primero traemos las tareas de la OF a memoria y después normalizamos.
             * Esto corrige el error:
             * Translation of method 'NormalizarEstatusTarea' failed.
             */
            var tareasDeLaOrden = await _context.TareasEjecucion
                .Where(t => t.OrdenFabricacionId == actual.OrdenFabricacionId)
                .ToListAsync();

            var quedanPendientes = tareasDeLaOrden.Any(t =>
            {
                var estatus = NormalizarEstatusTarea(t.Estatus);

                return estatus != "Completada" &&
                       estatus != "Cancelada";
            });

            if (!quedanPendientes)
            {
                var orden = await _context.OrdenesFabricacion.FindAsync(actual.OrdenFabricacionId);

                if (orden != null)
                    orden.EstadoGlobal = "Cerrado";
            }

            await _context.SaveChangesAsync();

            var tareasRecalculadas = await RecalcularTimelineOperativoAsync(actual.OrdenFabricacionId);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                mensaje = "Tarea completada correctamente.",
                tareaId = actual.Id,
                ordenId = actual.OrdenFabricacionId,
                tareasLiberadas = siguientesTareas.Count,
                tareasRecalculadas
            });
        }

        [HttpDelete("OrdenesFabricacion/{id}/Eliminar")]
        [HttpDelete("api/ordenesfabricacion/{id}")]
        public async Task<IActionResult> DeleteOrden(string id)
        {
            try
            {
                var orden = await _context.OrdenesFabricacion.FindAsync(id);

                if (orden == null)
                    return NotFound(new { error = "La orden no existe." });

                var tareasIds = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == id)
                    .Select(t => t.Id)
                    .ToListAsync();

                if (tareasIds.Any())
                {
                    var bitacoras = await _context.BitacoraTareas
                        .Where(b => tareasIds.Contains(b.TareaEjecucionId))
                        .ToListAsync();

                    if (bitacoras.Any())
                        _context.BitacoraTareas.RemoveRange(bitacoras);
                }

                var tareas = await _context.TareasEjecucion
                    .Where(t => t.OrdenFabricacionId == id)
                    .ToListAsync();

                if (tareas.Any())
                    _context.TareasEjecucion.RemoveRange(tareas);

                _context.OrdenesFabricacion.Remove(orden);
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    mensaje = "Orden eliminada correctamente."
                });
            }
            catch (Exception ex)
            {
                var errorMsg = ex.InnerException != null ? ex.InnerException.Message : ex.Message;

                return StatusCode(500, new
                {
                    error = "Fallo SQL al Eliminar",
                    detalle = errorMsg
                });
            }
        }



        private async Task<int> RecalcularTimelineOperativoAsync(string ordenId)
        {
            var orden = await _context.OrdenesFabricacion
                .FirstOrDefaultAsync(o => o.Id == ordenId);

            if (orden == null)
                return 0;

            var tareas = await _context.TareasEjecucion
                .Where(t => t.OrdenFabricacionId == ordenId)
                .OrderBy(t => t.FechaAsignacion)
                .ThenBy(t => t.Id)
                .ToListAsync();

            if (!tareas.Any())
                return 0;

            var plantillaIds = tareas
                .Select(t => t.PlantillaTareaId)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToList();

            var plantillas = await _context.PlantillasTareas
                .Where(p => plantillaIds.Contains(p.Id))
                .ToListAsync();

            var dependenciaPorPlantilla = plantillas
                .GroupBy(p => p.Id)
                .ToDictionary(g => g.Key, g => g.First().DependeDe_ID);

            var plantillaPorId = plantillas
                .GroupBy(p => p.Id)
                .ToDictionary(g => g.Key, g => g.First());

            var tareaPorPlantilla = tareas
                .Where(t => !string.IsNullOrWhiteSpace(t.PlantillaTareaId))
                .GroupBy(t => t.PlantillaTareaId)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Id).First());

            var fechaBase = orden.FechaRegistro;
            var cambios = 0;

            DateTime ResolverInicioProgramado(TareaEjecucion tarea)
            {
                if (string.IsNullOrWhiteSpace(tarea.PlantillaTareaId))
                    return fechaBase;

                if (!dependenciaPorPlantilla.TryGetValue(tarea.PlantillaTareaId, out var dependeDe) ||
                    string.IsNullOrWhiteSpace(dependeDe))
                    return fechaBase;

                if (!tareaPorPlantilla.TryGetValue(dependeDe, out var padre))
                    return fechaBase;

                var estatusPadre = NormalizarEstatusTarea(padre.Estatus);

                if (estatusPadre == "Completada")
                    return padre.FechaCompletada ?? padre.FechaPlaneada;

                return padre.FechaPlaneada > fechaBase
                    ? padre.FechaPlaneada
                    : fechaBase;
            }

            bool DependenciaLiberada(TareaEjecucion tarea)
            {
                if (string.IsNullOrWhiteSpace(tarea.PlantillaTareaId))
                    return true;

                if (!dependenciaPorPlantilla.TryGetValue(tarea.PlantillaTareaId, out var dependeDe) ||
                    string.IsNullOrWhiteSpace(dependeDe))
                    return true;

                if (!tareaPorPlantilla.TryGetValue(dependeDe, out var padre))
                    return true;

                return NormalizarEstatusTarea(padre.Estatus) == "Completada";
            }

            for (var vuelta = 0; vuelta < tareas.Count; vuelta++)
            {
                foreach (var tarea in tareas)
                {
                    var estatusActual = NormalizarEstatusTarea(tarea.Estatus);

                    if (estatusActual == "Completada" || estatusActual == "Cancelada")
                        continue;

                    var antesAsignacion = tarea.FechaAsignacion;
                    var antesPlaneada = tarea.FechaPlaneada;
                    var antesInicioReal = tarea.FechaInicioReal;
                    var antesEstatus = tarea.Estatus;
                    var antesDuracion = ObtenerHorasProgramadas(tarea);

                    var duracion = ObtenerHorasProgramadas(tarea);

                    if (duracion <= 0 &&
                        !string.IsNullOrWhiteSpace(tarea.PlantillaTareaId) &&
                        plantillaPorId.TryGetValue(tarea.PlantillaTareaId, out var plantilla))
                    {
                        duracion = ValorDouble(plantilla.DuracionHoras);
                    }

                    if (duracion <= 0)
                        duracion = 1;

                    tarea.DuracionProgramadaHoras = duracion;

                    var inicioProgramado = ResolverInicioProgramado(tarea);
                    var dependenciaLista = DependenciaLiberada(tarea);

                    if (!dependenciaLista)
                    {
                        tarea.Estatus = "Bloqueada";
                        tarea.FechaInicioReal = null;
                        tarea.FechaAsignacion = inicioProgramado;
                        tarea.FechaPlaneada = inicioProgramado.AddHours(duracion);
                    }
                    else
                    {
                        if (estatusActual == "Bloqueada" || string.IsNullOrWhiteSpace(tarea.Estatus))
                        {
                            tarea.Estatus = "Pendiente";
                            tarea.NotificacionLiberacionEnviada = false;
                        }

                        tarea.FechaAsignacion = inicioProgramado;

                        if (NormalizarEstatusTarea(tarea.Estatus) == "En Proceso")
                        {
                            tarea.FechaInicioReal ??= inicioProgramado;
                            tarea.FechaPlaneada = tarea.FechaInicioReal.Value.AddHours(duracion);
                        }
                        else
                        {
                            tarea.FechaInicioReal ??= inicioProgramado;
                            tarea.FechaPlaneada = inicioProgramado.AddHours(duracion);
                        }
                    }

                    if (antesAsignacion != tarea.FechaAsignacion ||
                        antesPlaneada != tarea.FechaPlaneada ||
                        antesInicioReal != tarea.FechaInicioReal ||
                        antesEstatus != tarea.Estatus ||
                        Math.Abs(antesDuracion - duracion) > 0.0001)
                    {
                        cambios++;
                    }
                }
            }

            return cambios;
        }

        private static string NormalizarPlantillaEditor(string? plantillaId)
        {
            if (string.IsNullOrWhiteSpace(plantillaId))
                return $"CUSTOM-{Guid.NewGuid():N}";

            return plantillaId.Trim();
        }

        private static bool EsPlantillaPersonalizadaEditor(string? plantillaId)
        {
            if (string.IsNullOrWhiteSpace(plantillaId))
                return true;

            var clave = plantillaId.Trim().ToUpperInvariant();

            return clave.StartsWith("CUSTOM") ||
                   clave.StartsWith("MANUAL") ||
                   clave.StartsWith("TEMP");
        }

        private async Task AsegurarPlantillaEditorAsync(
            TareaRequest reqT,
            OrdenFabricacion orden,
            string departamentoSeguro)
        {
            if (!EsPlantillaPersonalizadaEditor(reqT.PlantillaId))
                return;

            var plantillaId = NormalizarPlantillaEditor(reqT.PlantillaId);
            reqT.PlantillaId = plantillaId;

            var plantilla = await _context.PlantillasTareas
                .FirstOrDefaultAsync(p => p.Id == plantillaId);

            var maxOrden = await _context.PlantillasTareas
                .Where(p => p.Ruta == orden.TipoProceso)
                .Select(p => (int?)p.OrdenSecuencial)
                .MaxAsync() ?? 0;

            if (plantilla == null)
            {
                _context.PlantillasTareas.Add(new PlantillaTarea
                {
                    Id = plantillaId,
                    NombreTarea = string.IsNullOrWhiteSpace(reqT.NombreTarea) ? "Paso manual" : reqT.NombreTarea.Trim(),
                    OrdenSecuencial = maxOrden + 1,
                    DuracionHoras = reqT.DuracionHoras > 0 ? reqT.DuracionHoras : 1,
                    Ruta = orden.TipoProceso,
                    DepartamentoDefault = departamentoSeguro,
                    ResponsableEmail = string.IsNullOrWhiteSpace(reqT.UsuarioAsignado) ? null : reqT.UsuarioAsignado,
                    RequiereEvidencia = reqT.RequiereEvidencia,
                    Fase = string.IsNullOrWhiteSpace(reqT.Fase) ? "Fase General" : reqT.Fase.Trim(),
                    DependeDe_ID = string.IsNullOrWhiteSpace(reqT.DependeDe_ID) ? null : reqT.DependeDe_ID.Trim(),
                    NotificarAlLiberar = true
                });
            }
            else
            {
                plantilla.NombreTarea = string.IsNullOrWhiteSpace(reqT.NombreTarea) ? plantilla.NombreTarea : reqT.NombreTarea.Trim();
                plantilla.DuracionHoras = reqT.DuracionHoras > 0 ? reqT.DuracionHoras : plantilla.DuracionHoras;
                plantilla.Ruta = orden.TipoProceso;
                plantilla.DepartamentoDefault = departamentoSeguro;
                plantilla.ResponsableEmail = string.IsNullOrWhiteSpace(reqT.UsuarioAsignado) ? plantilla.ResponsableEmail : reqT.UsuarioAsignado;
                plantilla.RequiereEvidencia = reqT.RequiereEvidencia;
                plantilla.Fase = string.IsNullOrWhiteSpace(reqT.Fase) ? plantilla.Fase : reqT.Fase.Trim();
                plantilla.DependeDe_ID = string.IsNullOrWhiteSpace(reqT.DependeDe_ID) ? null : reqT.DependeDe_ID.Trim();
                plantilla.NotificarAlLiberar = true;
            }
        }

        private static string ResolverEstatusPorDependencia(
            List<TareaEjecucion> tareasActuales,
            List<TareaRequest> tareasRequest,
            string? dependeDe,
            int? tareaActualId)
        {
            if (string.IsNullOrWhiteSpace(dependeDe))
                return "Pendiente";

            var depende = dependeDe.Trim();

            var tareaPadreActual = tareasActuales.FirstOrDefault(t =>
                t.PlantillaTareaId == depende &&
                (!tareaActualId.HasValue || t.Id != tareaActualId.Value));

            if (tareaPadreActual == null)
            {
                var padreEnRequestNuevo = tareasRequest.Any(t =>
                    !t.IdEjecucion.HasValue &&
                    string.Equals(t.PlantillaId, depende, StringComparison.OrdinalIgnoreCase));

                return padreEnRequestNuevo ? "Bloqueada" : "Pendiente";
            }

            return NormalizarEstatusTarea(tareaPadreActual.Estatus) == "Completada"
                ? "Pendiente"
                : "Bloqueada";
        }

        private async Task CargarCatalogosEdicionOrdenAsync()
        {
            ViewBag.Clientes = await _context.Clientes
                .AsNoTracking()
                .OrderBy(c => c.Nombre)
                .ToListAsync();

            ViewBag.Proyectos = await _context.Proyectos
                .AsNoTracking()
                .OrderBy(p => p.Nombre)
                .ToListAsync();
        }

        private async Task NotificarTareaLiberadaAsync(TareaEjecucion tarea, string ordenId)
        {
            if (tarea.NotificacionLiberacionEnviada)
                return;

            var plantilla = await _context.PlantillasTareas
                .FirstOrDefaultAsync(p => p.Id == tarea.PlantillaTareaId);

            if (plantilla != null && !plantilla.NotificarAlLiberar)
                return;

            var correos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AgregarCorreos(correos, tarea.UsuarioAsignado);
            AgregarCorreos(correos, plantilla?.ResponsableEmail);

            if (correos.Count == 0 && !string.IsNullOrWhiteSpace(tarea.Departamento))
            {
                var usuariosDepto = await _context.Usuarios
                    .Where(u => u.EsActivo)
                    .Select(u => new
                    {
                        u.Correo,
                        u.Departamento
                    })
                    .ToListAsync();

                var tareaDeptoClave = ClaveTexto(tarea.Departamento);

                foreach (var usuario in usuariosDepto.Where(u => ClaveTexto(u.Departamento) == tareaDeptoClave))
                    AgregarCorreos(correos, usuario.Correo);
            }

            if (correos.Count == 0)
                return;

            var destinatarios = string.Join(';', correos);

            var asunto = $"NUEVA TAREA ASIGNADA: {tarea.NombreTarea} | OF: {ordenId}";

            var body = $@"
<div style='font-family: Arial, sans-serif; color: #333;'>
    <h2 style='color: #004d80;'>Sistema de Gestión NS Group</h2>
    <p>Se liberó una nueva tarea en tu bandeja.</p>

    <ul>
        <li><b>Orden:</b> {WebUtility.HtmlEncode(ordenId)}</li>
        <li><b>Tarea:</b> {WebUtility.HtmlEncode(tarea.NombreTarea)}</li>
        <li><b>Departamento:</b> {WebUtility.HtmlEncode(tarea.Departamento)}</li>
        <li><b>Inicio programado:</b> {tarea.FechaAsignacion:dd/MM/yyyy HH:mm}</li>
        <li><b>Fecha compromiso plan:</b> {tarea.FechaPlaneada:dd/MM/yyyy HH:mm}</li>
        <li><b>Inicio real:</b> {(tarea.FechaInicioReal.HasValue ? tarea.FechaInicioReal.Value.ToString("dd/MM/yyyy HH:mm") : "Pendiente")}</li>
    </ul>

    <p>Favor de entrar al ERP para trabajarla o registrar avance.</p>
</div>";

            var resultado = await _emailSender.SendAsync(new EmailMessage
            {
                To = destinatarios,
                Subject = asunto,
                HtmlBody = body
            });

            tarea.NotificacionLiberacionEnviada = true;

            _context.NotificacionesTareas.Add(new NotificacionTarea
            {
                TareaEjecucionId = tarea.Id,
                FechaEnvio = DateTime.Now,
                Tipo = "Liberacion",
                Destinatarios = destinatarios,
                Asunto = asunto,
                Exitoso = resultado.Exitoso,
                Error = resultado.Error
            });
        }


        private async Task<Dictionary<string, UsuarioCargaInfo>> ObtenerCargaUsuariosAsync()
        {
            var ahora = DateTime.Now;

            var tareas = await _context.TareasEjecucion
                .AsNoTracking()
                .Where(t => !string.IsNullOrWhiteSpace(t.UsuarioAsignado))
                .Select(t => new
                {
                    t.UsuarioAsignado,
                    t.Estatus,
                    t.FechaPlaneada
                })
                .ToListAsync();

            var resultado = new Dictionary<string, UsuarioCargaInfo>(StringComparer.OrdinalIgnoreCase);

            foreach (var grupo in tareas.GroupBy(t => (t.UsuarioAsignado ?? "").Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(grupo.Key))
                    continue;

                var activas = 0;
                var vencidas = 0;
                var bloqueadas = 0;

                foreach (var tarea in grupo)
                {
                    var estatus = NormalizarEstatusTarea(tarea.Estatus);

                    if (estatus == "Completada" || estatus == "Cancelada")
                        continue;

                    if (estatus == "Bloqueada")
                        bloqueadas++;
                    else
                        activas++;

                    if (estatus != "Bloqueada" && tarea.FechaPlaneada < ahora)
                        vencidas++;
                }

                resultado[grupo.Key] = new UsuarioCargaInfo
                {
                    Correo = grupo.Key,
                    Activas = activas,
                    Bloqueadas = bloqueadas,
                    Vencidas = vencidas,
                    PuntajeCarga = activas + (vencidas * 3) + (bloqueadas * 0.5)
                };
            }

            return resultado;
        }

        private static ResponsableSugeridoInfo? ResolverResponsableInteligente(
            string? usuarioActual,
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta,
            List<UsuarioAsignacionInfo> usuarios,
            Dictionary<string, UsuarioCargaInfo> cargas)
        {
            var depto = ClaveTexto(departamento);
            var departamentosPermitidos = ResolverDepartamentosResponsables(departamento, nombreTarea, fase, ruta);

            var candidatos = usuarios
                .Where(u => departamentosPermitidos.Contains(ClaveTexto(u.Departamento)))
                .ToList();

            if (!candidatos.Any())
            {
                candidatos = usuarios
                    .Where(u => ClaveTexto(u.Departamento) == depto)
                    .ToList();
            }

            if (!candidatos.Any() && depto == "PROVEEDOR")
            {
                candidatos = usuarios
                    .Where(u => ClaveTexto(u.Departamento) == "COMPRAS" ||
                                ClaveTexto(u.Departamento) == "LOGISTICA")
                    .ToList();
            }

            if (!candidatos.Any())
                return null;

            var preferencias = ResolverNombresPreferidosPorTarea(departamento, nombreTarea, fase, ruta);

            var evaluados = candidatos
                .Select(u =>
                {
                    cargas.TryGetValue(u.Correo ?? "", out var carga);

                    var cargaValor = carga?.PuntajeCarga ?? 0;
                    var claveNombre = ClaveTexto(u.Nombre);
                    var claveCorreo = ClaveTexto(u.Correo);
                    var deptoUsuario = ClaveTexto(u.Departamento);

                    var score = 100d;
                    var razones = new List<string>();

                    if (deptoUsuario == depto)
                    {
                        score += 28;
                        razones.Add("misma área");
                    }
                    else if (departamentosPermitidos.Contains(deptoUsuario))
                    {
                        score += 18;
                        razones.Add("área relacionada");
                    }

                    foreach (var pref in preferencias)
                    {
                        var prefClave = ClaveTexto(pref);

                        if (!string.IsNullOrWhiteSpace(prefClave) &&
                            (claveNombre.Contains(prefClave) || claveCorreo.Contains(prefClave)))
                        {
                            score += 45;
                            razones.Add($"apto para este tipo de tarea");
                            break;
                        }
                    }

                    if (u.EsJefeDepartamento)
                    {
                        score += 8;
                        razones.Add("responsable de área");
                    }

                    if (u.RecibeEscalamiento)
                    {
                        score += 4;
                        razones.Add("recibe escalamiento");
                    }

                    if (!string.IsNullOrWhiteSpace(usuarioActual) &&
                        string.Equals(usuarioActual.Trim(), u.Correo, StringComparison.OrdinalIgnoreCase))
                    {
                        score += cargaValor <= 3 ? 12 : -12;
                        razones.Add(cargaValor <= 3 ? "responsable actual válido" : "responsable actual con carga alta");
                    }

                    score -= cargaValor * 7;

                    if (carga?.Vencidas > 0)
                    {
                        score -= carga.Vencidas * 12;
                        razones.Add($"{carga.Vencidas} pendiente(s) vencida(s)");
                    }

                    if (!razones.Any())
                        razones.Add("menor carga disponible");

                    return new
                    {
                        Usuario = u,
                        Carga = carga,
                        Score = Math.Round(score, 2),
                        Razon = string.Join(", ", razones.Distinct())
                    };
                })
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Carga?.Activas ?? 0)
                .ThenBy(x => x.Usuario.Nombre)
                .ToList();

            var mejor = evaluados.First();

            return new ResponsableSugeridoInfo
            {
                Id = mejor.Usuario.Id,
                Nombre = mejor.Usuario.Nombre,
                Correo = mejor.Usuario.Correo,
                Departamento = mejor.Usuario.Departamento,
                Rol = mejor.Usuario.Rol,
                Score = mejor.Score,
                Razon = mejor.Razon,
                Activas = mejor.Carga?.Activas ?? 0,
                Bloqueadas = mejor.Carga?.Bloqueadas ?? 0,
                Vencidas = mejor.Carga?.Vencidas ?? 0,
                Alternativas = evaluados
                    .Take(4)
                    .Select(x => new ResponsableAlternativaInfo
                    {
                        Nombre = x.Usuario.Nombre,
                        Correo = x.Usuario.Correo,
                        Departamento = x.Usuario.Departamento,
                        Score = x.Score,
                        Activas = x.Carga?.Activas ?? 0,
                        Vencidas = x.Carga?.Vencidas ?? 0
                    })
                    .ToList()
            };
        }

        private static HashSet<string> ResolverDepartamentosResponsables(
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta)
        {
            var depto = ClaveTexto(departamento);
            var tarea = ClaveTexto(nombreTarea);
            var rutaClave = ClaveTexto(ruta);

            var resultado = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string value)
            {
                var clave = ClaveTexto(value);

                if (!string.IsNullOrWhiteSpace(clave))
                    resultado.Add(clave);
            }

            if (depto == "PROVEEDOR")
            {
                if (tarea.Contains("BOOKING") ||
                    tarea.Contains("TRANSITO") ||
                    tarea.Contains("DESPACHO") ||
                    tarea.Contains("FLETE") ||
                    tarea.Contains("EMBARQUE") ||
                    tarea.Contains("ENVIO"))
                {
                    Add("LOGÍSTICA");
                    return resultado;
                }

                Add("COMPRAS");
                Add("LOGÍSTICA");
                return resultado;
            }

            if (depto == "NSFORT" ||
                depto == "FORD" ||
                depto == "FORT" ||
                rutaClave.Contains("NSFORT") ||
                rutaClave.Contains("FORD"))
            {
                if (tarea.Contains("FACTURA") ||
                    tarea.Contains("CFDI") ||
                    tarea.Contains("TIMBRAR"))
                {
                    Add("CONTADURÍA");
                    return resultado;
                }

                if (tarea.Contains("EMBARQUE") ||
                    tarea.Contains("FLETE") ||
                    tarea.Contains("DESPACHO"))
                {
                    Add("LOGÍSTICA");
                    return resultado;
                }

                Add("MANUFACTURA");
                Add("NS FORT");
                return resultado;
            }

            switch (depto)
            {
                case "ALMACEN":
                    Add("ALMACÉN");
                    break;
                case "COMERCIAL":
                    Add("COMERCIAL");
                    break;
                case "COMPRAS":
                    Add("COMPRAS");
                    break;
                case "CONTADURIA":
                    Add("CONTADURÍA");
                    break;
                case "CONTROLPRESUPUESTAL":
                    Add("CONTROL PRESUPUESTAL");
                    break;
                case "LOGISTICA":
                    Add("LOGÍSTICA");
                    break;
                case "MANUFACTURA":
                    Add("MANUFACTURA");
                    break;
                case "TESORERIA":
                    Add("TESORERÍA");
                    Add("CONTADURÍA");
                    break;
                case "TI":
                    Add("TI");
                    break;
                default:
                    Add(departamento ?? "TI");
                    break;
            }

            return resultado;
        }

        private static List<string> ResolverNombresPreferidosPorTarea(
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta)
        {
            var depto = ClaveTexto(departamento);
            var tarea = ClaveTexto(nombreTarea);
            var rutaClave = ClaveTexto(ruta);

            if (tarea.Contains("STOCK") ||
                tarea.Contains("RECEPCION") ||
                tarea.Contains("SURTIDO"))
                return new List<string> { "ANGELICA", "JOSE" };

            if (tarea.Contains("PEDIDO") ||
                tarea.Contains("CLIENTE") ||
                tarea.Contains("COTIZACION"))
                return new List<string> { "MONSERRAT" };

            if (tarea.Contains("OC") ||
                tarea.Contains("COMPRA") ||
                tarea.Contains("PROVEEDOR") ||
                tarea.Contains("COTIZAR"))
                return new List<string> { "NAYLA", "THELMA" };

            if (tarea.Contains("REQUISICION") ||
                tarea.Contains("PRESUPUEST"))
                return new List<string> { "DANIEL", "ESTEFANIA" };

            if (tarea.Contains("FACTURA") ||
                tarea.Contains("CFDI") ||
                tarea.Contains("TIMBRAR") ||
                tarea.Contains("CONTABILIZAR"))
                return new List<string> { "ESMERALDA", "TANIA" };

            if (tarea.Contains("FLETE") ||
                tarea.Contains("EMBARQUE") ||
                tarea.Contains("BOOKING") ||
                tarea.Contains("DESPACHO") ||
                tarea.Contains("TRANSITO"))
                return new List<string> { "PEDRO" };

            if (tarea.Contains("PRODUCCION") ||
                tarea.Contains("BOM") ||
                tarea.Contains("ORDEN") ||
                depto == "NSFORT" ||
                rutaClave.Contains("NSFORT") ||
                rutaClave.Contains("FORD"))
                return new List<string> { "FERNANDO", "FRANCISCO", "JESUS", "RAYMUNDO" };

            if (depto == "TI")
                return new List<string> { "ADMINISTRADOR", "ERICK" };

            return new List<string>();
        }

        private async Task<List<string>> ObtenerDepartamentosCatalogoAsync()
        {
            var departamentos = await _context.Departamentos
                .AsNoTracking()
                .Select(d => d.Nombre)
                .ToListAsync();

            return departamentos
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct()
                .ToList();
        }

        private async Task<List<UsuarioAsignacionInfo>> ObtenerUsuariosAsignacionAsync()
        {
            var usuarios = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.EsActivo)
                .Select(u => new UsuarioAsignacionInfo
                {
                    Id = u.Id,
                    Nombre = u.Nombre,
                    Correo = u.Correo,
                    Departamento = u.Departamento,
                    Rol = u.Rol,
                    EsJefeDepartamento = u.EsJefeDepartamento,
                    RecibeEscalamiento = u.RecibeEscalamiento
                })
                .ToListAsync();

            return usuarios
                .Where(u => !string.IsNullOrWhiteSpace(u.Correo))
                .ToList();
        }

        private static void AgregarCorreos(HashSet<string> correos, string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
                return;

            foreach (var correo in valor.Split(';', ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (correo.Contains('@'))
                    correos.Add(correo);
            }
        }

        private static string NormalizarDepartamentoOperativo(
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta)
        {
            var depto = ClaveTexto(departamento);
            var tarea = ClaveTexto(nombreTarea);
            var faseClave = ClaveTexto(fase);
            var rutaClave = ClaveTexto(ruta);

            if (tarea.Contains("PEDIDODEVENTA") ||
                tarea.Contains("VENTABOMCOTIZACION") ||
                tarea.Contains("MANDARPEDIDOS") ||
                tarea.Contains("VALIDARITEM") ||
                tarea.Contains("ALTACLIENTE") ||
                tarea.Contains("VERIFICARALTADECLIENTE") ||
                tarea.Contains("ENTREGAACLIENTE") ||
                tarea.Contains("CONFIRMACIONDEENTREGA"))
            {
                return "COMERCIAL";
            }

            if (tarea.Contains("CONTABILIZAR"))
            {
                return "CONTADURÍA";
            }

            if (tarea.Contains("PROGRAMARAPAGO") ||
                tarea.Contains("PAGAR") ||
                tarea.Contains("PAGO") ||
                tarea.Contains("TESORERIA"))
            {
                return "TESORERÍA";
            }

            if (tarea.Contains("CFDI") ||
                tarea.Contains("TIMBRAR") ||
                tarea.Contains("FACTURA") ||
                tarea.Contains("FACTURACION") ||
                tarea.Contains("RECIBIRFACTURA"))
            {
                return "CONTADURÍA";
            }

            if (tarea.Contains("GENERARIDREQUISICION") ||
                tarea.Contains("IDREQUISICION"))
            {
                return "CONTROL PRESUPUESTAL";
            }

            if (tarea.Contains("RECEPCION") ||
                tarea.Contains("SURTIDO") ||
                tarea.Contains("STOCK") ||
                tarea.Contains("ALMACEN") ||
                tarea.Contains("NOTIFICACIONDERECEPCION") ||
                tarea.Contains("MATERIAL") && faseClave.Contains("ARRIBOS"))
            {
                return "ALMACÉN";
            }

            if (tarea.Contains("FLETE") ||
                tarea.Contains("EMBARQUE") ||
                tarea.Contains("BOOKING") ||
                tarea.Contains("TRANSITO") ||
                tarea.Contains("DESPACHO") ||
                tarea.Contains("ENVIO") ||
                tarea.Contains("ENVIOS") ||
                tarea.Contains("PREPARACIONDEEMBARQUE"))
            {
                return "LOGÍSTICA";
            }

            if (tarea.Contains("LEADTIME") ||
                depto == "PROVEEDOR")
            {
                return "PROVEEDOR";
            }

            if (tarea.Contains("GENERAROC") ||
                tarea.Contains("ENVIAROC") ||
                tarea.Contains("OC") ||
                tarea.Contains("COTIZARCONPROVEEDOR") ||
                tarea.Contains("PROVEEDOR") ||
                tarea.Contains("COTIZAR") ||
                tarea.Contains("COMPRA"))
            {
                return "COMPRAS";
            }

            if (tarea.Contains("BOM") ||
                tarea.Contains("EXPLOSION") ||
                tarea.Contains("PRODUCCION") ||
                tarea.Contains("ORDEN") && rutaClave.Contains("NSFORT"))
            {
                if (rutaClave.Contains("NSFORT") || depto == "NSFORT")
                    return "NS FORT";

                return "MANUFACTURA";
            }

            if (depto == "COMERCIAL")
                return "COMERCIAL";

            if (depto == "COMPRAS")
                return "COMPRAS";

            if (depto == "ALMACEN")
                return "ALMACÉN";

            if (depto == "CONTADURIA")
                return "CONTADURÍA";

            if (depto == "CONTROLPRESUPUESTAL")
                return "CONTROL PRESUPUESTAL";

            if (depto == "LOGISTICA")
                return "LOGÍSTICA";

            if (depto == "MANUFACTURA")
                return "MANUFACTURA";

            if (depto == "NSFORT" || depto == "FORD" || depto == "FORT")
                return "NS FORT";

            if (depto == "PROVEEDOR")
                return "PROVEEDOR";

            if (depto == "TESORERIA")
                return "TESORERÍA";

            if (depto == "TI")
                return "TI";

            return string.IsNullOrWhiteSpace(departamento) ? "TI" : departamento.Trim();
        }

        private static string ResolverDepartamentoDesdeCatalogo(
            string? departamentoDeseado,
            List<string> catalogo,
            string fallback)
        {
            if (catalogo == null || catalogo.Count == 0)
                return string.IsNullOrWhiteSpace(departamentoDeseado) ? fallback : departamentoDeseado.Trim();

            var deseadoClave = ClaveTexto(departamentoDeseado);

            var match = catalogo.FirstOrDefault(d => ClaveTexto(d) == deseadoClave);

            if (!string.IsNullOrWhiteSpace(match))
                return match;

            var fallbackClave = ClaveTexto(fallback);
            var fallbackMatch = catalogo.FirstOrDefault(d => ClaveTexto(d) == fallbackClave);

            if (!string.IsNullOrWhiteSpace(fallbackMatch))
                return fallbackMatch;

            var ti = catalogo.FirstOrDefault(d => ClaveTexto(d) == "TI");

            if (!string.IsNullOrWhiteSpace(ti))
                return ti;

            return catalogo.First();
        }

        private static string? ResolverResponsableOperativo(
            string? usuarioActual,
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta,
            List<UsuarioAsignacionInfo> usuarios)
        {
            var actual = (usuarioActual ?? "").Trim();
            var deptoClave = ClaveTexto(departamento);
            var tareaClave = ClaveTexto(nombreTarea);

            var usuarioActualInfo = usuarios.FirstOrDefault(u =>
                string.Equals(u.Correo, actual, StringComparison.OrdinalIgnoreCase));

            if (usuarioActualInfo != null)
            {
                var deptoUsuario = ClaveTexto(usuarioActualInfo.Departamento);

                if (deptoClave == "PROVEEDOR" && (deptoUsuario == "COMPRAS" || deptoUsuario == "LOGISTICA"))
                    return usuarioActualInfo.Correo;

                if (deptoClave == "TESORERIA" && deptoUsuario == "CONTADURIA")
                    return usuarioActualInfo.Correo;

                if (deptoUsuario == deptoClave)
                    return usuarioActualInfo.Correo;
            }

            var sugerido = BuscarUsuarioPreferido(departamento, nombreTarea, fase, ruta, usuarios);

            if (sugerido != null)
                return sugerido.Correo;

            if (usuarioActualInfo != null && deptoClave == "PROVEEDOR")
                return usuarioActualInfo.Correo;

            return null;
        }

        private static UsuarioAsignacionInfo? BuscarUsuarioPreferido(
            string? departamento,
            string? nombreTarea,
            string? fase,
            string? ruta,
            List<UsuarioAsignacionInfo> usuarios)
        {
            var depto = ClaveTexto(departamento);
            var tarea = ClaveTexto(nombreTarea);

            if (depto == "PROVEEDOR")
            {
                if (tarea.Contains("TRANSITO") ||
                    tarea.Contains("BOOKING") ||
                    tarea.Contains("DESPACHO") ||
                    tarea.Contains("FLETE") ||
                    tarea.Contains("EMBARQUE"))
                {
                    return BuscarPorDepartamentoYNombres(usuarios, "LOGÍSTICA", "PEDRO");
                }

                return BuscarPorDepartamentoYNombres(usuarios, "COMPRAS", "NAYLA", "THELMA");
            }

            if (depto == "ALMACEN")
                return BuscarPorDepartamentoYNombres(usuarios, "ALMACÉN", "ANGELICA", "JOSE");

            if (depto == "COMERCIAL")
                return BuscarPorDepartamentoYNombres(usuarios, "COMERCIAL", "MONSERRAT");

            if (depto == "COMPRAS")
                return BuscarPorDepartamentoYNombres(usuarios, "COMPRAS", "NAYLA", "THELMA");

            if (depto == "CONTADURIA")
                return BuscarPorDepartamentoYNombres(usuarios, "CONTADURÍA", "ESMERALDA", "TANIA");

            if (depto == "CONTROLPRESUPUESTAL")
                return BuscarPorDepartamentoYNombres(usuarios, "CONTROL PRESUPUESTAL", "DANIEL", "ESTEFANIA");

            if (depto == "LOGISTICA")
                return BuscarPorDepartamentoYNombres(usuarios, "LOGÍSTICA", "PEDRO");

            if (depto == "MANUFACTURA")
                return BuscarPorDepartamentoYNombres(usuarios, "MANUFACTURA", "FERNANDO", "FRANCISCO", "JESUS", "RAYMUNDO");

            if (depto == "NSFORT")
                return BuscarPorDepartamentoYNombres(usuarios, "MANUFACTURA", "FERNANDO", "FRANCISCO", "JESUS", "RAYMUNDO");

            if (depto == "TESORERIA")
            {
                var usuarioTesoreria = BuscarPorDepartamentoYNombres(usuarios, "TESORERÍA");
                if (usuarioTesoreria != null)
                    return usuarioTesoreria;

                return BuscarPorDepartamentoYNombres(usuarios, "CONTADURÍA", "ESMERALDA", "TANIA");
            }

            if (depto == "TI")
                return BuscarPorDepartamentoYNombres(usuarios, "TI", "ADMINISTRADOR", "ERICK");

            return null;
        }

        private static UsuarioAsignacionInfo? BuscarPorDepartamentoYNombres(
            List<UsuarioAsignacionInfo> usuarios,
            string departamento,
            params string[] nombresPreferidos)
        {
            var deptoClave = ClaveTexto(departamento);

            var candidatos = usuarios
                .Where(u => ClaveTexto(u.Departamento) == deptoClave)
                .ToList();

            foreach (var nombre in nombresPreferidos)
            {
                var claveNombre = ClaveTexto(nombre);

                var encontrado = candidatos.FirstOrDefault(u => ClaveTexto(u.Nombre).Contains(claveNombre));

                if (encontrado != null)
                    return encontrado;
            }

            return candidatos
                .OrderByDescending(u => u.EsJefeDepartamento)
                .ThenByDescending(u => u.RecibeEscalamiento)
                .ThenBy(u => u.Nombre)
                .FirstOrDefault();
        }

        private static string ClaveTexto(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto))
                return "";

            var normalizado = texto.Trim().ToUpperInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();

            foreach (var c in normalizado)
            {
                var categoria = CharUnicodeInfo.GetUnicodeCategory(c);

                if (categoria != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                    sb.Append(c);
            }

            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        private static List<TareaPlanCalculada> CalcularTimelineProgramado(
            List<TareaRequest> tareas,
            DateTime fechaBase)
        {
            var nodos = tareas
                .Select((t, index) => new TareaPlanCalculada
                {
                    Tarea = t,
                    Index = index,
                    Clave = $"{index}::{t.PlantillaId}"
                })
                .ToList();

            var porClave = nodos.ToDictionary(n => n.Clave, n => n);

            var primeraPorPlantilla = nodos
                .GroupBy(n => n.Tarea.PlantillaId)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var nodo in nodos)
            {
                var depende = nodo.Tarea.DependeDe_ID;

                if (!string.IsNullOrWhiteSpace(depende) && primeraPorPlantilla.TryGetValue(depende, out var nodoPadre))
                {
                    nodo.DependeClave = nodoPadre.Clave;
                    nodo.EsRaiz = false;
                }
                else
                {
                    nodo.DependeClave = null;
                    nodo.EsRaiz = true;
                }
            }

            var memo = new Dictionary<string, TareaPlanCalculada>();

            foreach (var nodo in nodos)
            {
                CalcularNodo(nodo, new HashSet<string>());
            }

            return nodos
                .OrderBy(n => n.InicioProgramado)
                .ThenBy(n => n.FinProgramado)
                .ThenBy(n => n.Index)
                .ToList();

            TareaPlanCalculada CalcularNodo(TareaPlanCalculada nodo, HashSet<string> visitando)
            {
                if (memo.TryGetValue(nodo.Clave, out var calculado))
                    return calculado;

                if (visitando.Contains(nodo.Clave))
                {
                    nodo.EsRaiz = true;
                    nodo.DependeClave = null;
                    nodo.InicioProgramado = fechaBase;
                    nodo.DuracionHoras = ObtenerDuracionRequest(nodo.Tarea);
                    nodo.FinProgramado = nodo.InicioProgramado.AddHours(nodo.DuracionHoras);
                    memo[nodo.Clave] = nodo;
                    return nodo;
                }

                visitando.Add(nodo.Clave);

                DateTime inicio;

                if (!string.IsNullOrWhiteSpace(nodo.DependeClave) && porClave.TryGetValue(nodo.DependeClave, out var padre))
                {
                    var padreCalculado = CalcularNodo(padre, visitando);
                    inicio = padreCalculado.FinProgramado;
                    nodo.EsRaiz = false;
                }
                else
                {
                    inicio = fechaBase;
                    nodo.EsRaiz = true;
                }

                nodo.InicioProgramado = inicio;
                nodo.DuracionHoras = ObtenerDuracionRequest(nodo.Tarea);
                nodo.FinProgramado = inicio.AddHours(nodo.DuracionHoras);

                memo[nodo.Clave] = nodo;
                visitando.Remove(nodo.Clave);

                return nodo;
            }
        }

        private static double ObtenerDuracionRequest(TareaRequest tarea)
        {
            return tarea.DuracionHoras > 0 ? tarea.DuracionHoras : 1;
        }

        private static List<int> CalcularRutaCritica(
            List<TareaEjecucion> tareas,
            Dictionary<string, string?> dependencias)
        {
            var resultado = new List<int>();

            if (!tareas.Any())
                return resultado;

            var porPlantilla = tareas
                .Where(t => !string.IsNullOrWhiteSpace(t.PlantillaTareaId))
                .GroupBy(t => t.PlantillaTareaId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.FechaPlaneada).First());

            var actual = tareas
                .OrderByDescending(t => t.FechaPlaneada)
                .FirstOrDefault();

            while (actual != null)
            {
                resultado.Add(actual.Id);

                if (!dependencias.TryGetValue(actual.PlantillaTareaId, out var dependeDe))
                    break;

                if (string.IsNullOrWhiteSpace(dependeDe))
                    break;

                if (!porPlantilla.TryGetValue(dependeDe, out var padre))
                    break;

                actual = padre;
            }

            return resultado;
        }

        private static double ObtenerHorasProgramadas(TareaEjecucion tarea)
        {
            var duracion = ValorDouble(tarea.DuracionProgramadaHoras);

            if (duracion > 0)
                return duracion;

            return Math.Max(0.1, (tarea.FechaPlaneada - tarea.FechaAsignacion).TotalHours);
        }

        private static double ObtenerHorasReales(TareaEjecucion tarea, DateTime ahora)
        {
            var duracionReal = ValorDouble(tarea.DuracionRealHoras);

            if (tarea.FechaCompletada.HasValue)
            {
                var inicio = tarea.FechaInicioReal ?? tarea.FechaAsignacion;
                return Math.Max(0, (tarea.FechaCompletada.Value - inicio).TotalHours);
            }

            if (tarea.FechaInicioReal.HasValue && NormalizarEstatusTarea(tarea.Estatus) != "Bloqueada")
            {
                return Math.Max(0, (ahora - tarea.FechaInicioReal.Value).TotalHours);
            }

            if (duracionReal > 0)
                return duracionReal;

            return 0;
        }

        private static double ObtenerHorasRetrasoContraPlan(TareaEjecucion tarea, DateTime ahora)
        {
            var estatus = NormalizarEstatusTarea(tarea.Estatus);

            if (estatus == "Bloqueada" || estatus == "Cancelada")
                return 0;

            if (tarea.FechaCompletada.HasValue)
                return Math.Max(0, (tarea.FechaCompletada.Value - tarea.FechaPlaneada).TotalHours);

            return Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);
        }

        private static double ObtenerHorasRetrasoContraUsuario(TareaEjecucion tarea, DateTime ahora)
        {
            var estatus = NormalizarEstatusTarea(tarea.Estatus);

            if (estatus == "Bloqueada" || estatus == "Cancelada")
                return 0;

            if (!tarea.FechaInicioReal.HasValue)
                return 0;

            var compromisoUsuario = tarea.FechaInicioReal.Value.AddHours(ObtenerHorasProgramadas(tarea));

            if (tarea.FechaCompletada.HasValue)
                return Math.Max(0, (tarea.FechaCompletada.Value - compromisoUsuario).TotalHours);

            return Math.Max(0, (ahora - compromisoUsuario).TotalHours);
        }

        private static string NormalizarEstatusTarea(string? estatus)
        {
            var valor = (estatus ?? "").Trim().ToUpperInvariant();

            return valor switch
            {
                "COMPLETADA" => "Completada",
                "COMPLETADO" => "Completada",
                "CERRADA" => "Completada",
                "CERRADO" => "Completada",

                "PENDIENTE" => "Pendiente",
                "LIBERADA" => "Pendiente",
                "ASIGNADA" => "Pendiente",

                "EN PROCESO" => "En Proceso",
                "ENPROCESO" => "En Proceso",
                "INICIADA" => "En Proceso",
                "TRABAJANDO" => "En Proceso",

                "BLOQUEADA" => "Bloqueada",
                "BLOQUEADO" => "Bloqueada",

                "CANCELADA" => "Cancelada",
                "CANCELADO" => "Cancelada",

                _ => string.IsNullOrWhiteSpace(estatus) ? "Pendiente" : estatus.Trim()
            };
        }

        private static double ValorDouble(double value)
        {
            return value;
        }

        private static double ValorDouble(double? value)
        {
            return value ?? 0d;
        }


        private class UsuarioCargaInfo
        {
            public string Correo { get; set; }
            public int Activas { get; set; }
            public int Bloqueadas { get; set; }
            public int Vencidas { get; set; }
            public double PuntajeCarga { get; set; }
        }

        private class ResponsableSugeridoInfo
        {
            public int Id { get; set; }
            public string Nombre { get; set; }
            public string Correo { get; set; }
            public string Departamento { get; set; }
            public string Rol { get; set; }
            public double Score { get; set; }
            public string Razon { get; set; }
            public int Activas { get; set; }
            public int Bloqueadas { get; set; }
            public int Vencidas { get; set; }
            public List<ResponsableAlternativaInfo> Alternativas { get; set; } = new List<ResponsableAlternativaInfo>();
        }

        private class ResponsableAlternativaInfo
        {
            public string Nombre { get; set; }
            public string Correo { get; set; }
            public string Departamento { get; set; }
            public double Score { get; set; }
            public int Activas { get; set; }
            public int Vencidas { get; set; }
        }

        private class TareaPlanCalculada
        {
            public TareaRequest Tarea { get; set; }
            public int Index { get; set; }
            public string Clave { get; set; }
            public string? DependeClave { get; set; }
            public bool EsRaiz { get; set; }
            public DateTime InicioProgramado { get; set; }
            public DateTime FinProgramado { get; set; }
            public double DuracionHoras { get; set; }
        }

        private class UsuarioAsignacionInfo
        {
            public int Id { get; set; }
            public string Nombre { get; set; }
            public string Correo { get; set; }
            public string Departamento { get; set; }
            public string Rol { get; set; }
            public bool EsJefeDepartamento { get; set; }
            public bool RecibeEscalamiento { get; set; }
        }
    }
}