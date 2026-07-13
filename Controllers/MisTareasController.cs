using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;

namespace NS_ERP.Controllers
{
    [Route("MisTareas")]
    public class MisTareasController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<MisTareasController> _logger;

        public MisTareasController(
            AppDbContext context,
            IWebHostEnvironment env,
            ILogger<MisTareasController> logger)
        {
            _context = context;
            _env = env;
            _logger = logger;
        }

        private class UsuarioSesion
        {
            public string Nombre { get; set; } = "Usuario";
            public string Correo { get; set; } = string.Empty;
            public string Departamento { get; set; } = "SIN ASIGNAR";
            public string Rol { get; set; } = "Usuario";
            public bool EsVistaGlobal { get; set; }
            public bool EsJefeArea { get; set; }
        }

        [HttpGet("")]
        [HttpGet("Index")]
        public IActionResult Index()
        {
            ViewData["Title"] = "Mi Bandeja";
            ViewData["ActiveMenu"] = "MisTareas";
            return View();
        }

        [HttpGet("Datos")]
        public async Task<IActionResult> Datos(
            [FromQuery] string? correo,
            [FromQuery] string? departamento,
            [FromQuery] string? rol)
        {
            try
            {
                var ahora = DateTime.Now;
                var sesion = await ResolverSesionAsync(correo, departamento, rol, null);

                var tareasBase = await _context.TareasEjecucion
                    .AsNoTracking()
                    .Include(t => t.OrdenFabricacion)
                        .ThenInclude(o => o.Cliente)
                    .Include(t => t.OrdenFabricacion)
                        .ThenInclude(o => o.Proyecto)
                    .OrderBy(t => t.FechaPlaneada)
                    .ThenBy(t => t.Id)
                    .Take(500)
                    .ToListAsync();

                var tareasFiltradas = tareasBase
                    .Where(t => !EsCompletada(t.Estatus) && !EsCancelada(t.Estatus))
                    .ToList();

                if (!sesion.EsVistaGlobal)
                {
                    if (sesion.EsJefeArea)
                    {
                        tareasFiltradas = tareasFiltradas
                            .Where(t => NormalizarDepartamento(t.Departamento) == sesion.Departamento)
                            .ToList();
                    }
                    else
                    {
                        tareasFiltradas = tareasFiltradas
                            .Where(t =>
                                string.Equals(t.UsuarioAsignado?.Trim(), sesion.Correo, StringComparison.OrdinalIgnoreCase) ||
                                (
                                    string.IsNullOrWhiteSpace(t.UsuarioAsignado) &&
                                    NormalizarDepartamento(t.Departamento) == sesion.Departamento
                                ))
                            .ToList();
                    }
                }

                var tareas = tareasFiltradas.Select(t =>
                {
                    var horasRetraso = ObtenerHorasRetraso(t, ahora);
                    var horasTranscurridas = Math.Max(0, (ahora - t.FechaAsignacion).TotalHours);
                    var programado = ObtenerHorasProgramadas(t);
                    var riesgo = CalcularRiesgoTarea(t, ahora);

                    return new
                    {
                        id = t.Id,
                        ordenFabricacionId = t.OrdenFabricacionId,
                        cliente = t.OrdenFabricacion?.Cliente?.Nombre ?? "Sin cliente",
                        proyecto = t.OrdenFabricacion?.Proyecto?.Nombre ?? "Sin proyecto",
                        tipoProceso = t.OrdenFabricacion?.TipoProceso ?? "",
                        nombreTarea = t.NombreTarea,
                        departamento = NormalizarDepartamento(t.Departamento),
                        usuarioAsignado = string.IsNullOrWhiteSpace(t.UsuarioAsignado)
                            ? "Sin usuario asignado"
                            : t.UsuarioAsignado,
                        estatus = t.Estatus,
                        fase = t.Fase ?? "",
                        requiereEvidencia = t.RequiereEvidencia,
                        tieneEvidencia = !string.IsNullOrWhiteSpace(t.RutaEvidencia),
                        rutaEvidencia = t.RutaEvidencia,
                        fechaAsignacion = t.FechaAsignacion,
                        fechaInicioReal = t.FechaInicioReal,
                        fechaPlaneada = t.FechaPlaneada,
                        duracionProgramadaHoras = Math.Round(programado, 2),
                        horasTranscurridas = Math.Round(horasTranscurridas, 2),
                        horasRetraso = Math.Round(horasRetraso, 2),
                        vecesNotificado = t.VecesNotificado,
                        nivelEscalamiento = t.NivelEscalamiento,
                        riesgo,
                        nivelRiesgo = ObtenerNivelRiesgo(riesgo),
                        recomendacion = ObtenerRecomendacionTarea(t, ahora),
                        puedeTrabajar = PuedeTrabajarTarea(t, sesion),
                        puedeAsignar = PuedeAsignarTarea(t, sesion)
                    };
                }).ToList();

                var vencidas = tareas.Count(t => t.horasRetraso > 0);
                var sinUsuario = tareas.Count(t => t.usuarioAsignado == "Sin usuario asignado");
                var bloqueadas = tareas.Count(t => string.Equals(t.estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase));
                var enProceso = tareas.Count(t => string.Equals(t.estatus, "En Proceso", StringComparison.OrdinalIgnoreCase));
                var pendientes = tareas.Count(t => string.Equals(t.estatus, "Pendiente", StringComparison.OrdinalIgnoreCase));
                var riesgoPromedio = tareas.Count == 0 ? 0 : Math.Round(tareas.Average(t => t.riesgo), 2);

                var porArea = tareas
                    .GroupBy(t => t.departamento)
                    .Select(g =>
                    {
                        var riesgoArea = g.Count() == 0 ? 0 : g.Average(x => x.riesgo);

                        return new
                        {
                            departamento = g.Key,
                            total = g.Count(),
                            vencidas = g.Count(x => x.horasRetraso > 0),
                            sinUsuario = g.Count(x => x.usuarioAsignado == "Sin usuario asignado"),
                            riesgoPromedio = Math.Round(riesgoArea, 2),
                            nivelRiesgo = ObtenerNivelRiesgo(riesgoArea)
                        };
                    })
                    .OrderByDescending(x => x.riesgoPromedio)
                    .ThenByDescending(x => x.vencidas)
                    .ToList();

                var response = new
                {
                    ok = true,
                    generado = ahora,
                    usuario = new
                    {
                        nombre = sesion.Nombre,
                        correo = sesion.Correo,
                        departamento = sesion.Departamento,
                        rol = sesion.Rol,
                        esVistaGlobal = sesion.EsVistaGlobal,
                        esJefeArea = sesion.EsJefeArea
                    },
                    kpis = new
                    {
                        total = tareas.Count,
                        pendientes,
                        enProceso,
                        vencidas,
                        bloqueadas,
                        sinUsuario,
                        riesgoPromedio,
                        nivelRiesgo = ObtenerNivelRiesgo(riesgoPromedio)
                    },
                    porArea,
                    tareas
                };

                return Json(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando MisTareas/Datos");

                return StatusCode(500, new
                {
                    ok = false,
                    mensaje = "Error cargando la bandeja de trabajo.",
                    detalle = ex.Message
                });
            }
        }

        [HttpGet("UsuariosArea")]
        public async Task<IActionResult> UsuariosArea(
            [FromQuery] int tareaId,
            [FromQuery] string? correo,
            [FromQuery] string? departamento,
            [FromQuery] string? rol)
        {
            try
            {
                var sesion = await ResolverSesionAsync(correo, departamento, rol, null);

                var tarea = await _context.TareasEjecucion
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == tareaId);

                if (tarea == null)
                    return Json(new { ok = false, mensaje = "La tarea no existe." });

                if (!PuedeAsignarTarea(tarea, sesion))
                    return Json(new { ok = false, mensaje = "No tienes permiso para asignar esta tarea." });

                var deptoTarea = NormalizarDepartamento(tarea.Departamento);

                var usuarios = await _context.Usuarios
                    .AsNoTracking()
                    .Where(u => u.EsActivo)
                    .OrderBy(u => u.Departamento)
                    .ThenBy(u => u.Nombre)
                    .Select(u => new
                    {
                        u.Id,
                        u.Nombre,
                        u.Correo,
                        Departamento = u.Departamento,
                        u.Rol,
                        u.EsJefeDepartamento
                    })
                    .ToListAsync();

                var usuariosFiltrados = usuarios
                    .Where(u =>
                        sesion.EsVistaGlobal ||
                        NormalizarDepartamento(u.Departamento) == deptoTarea)
                    .Where(u =>
                        NormalizarDepartamento(u.Departamento) == deptoTarea ||
                        sesion.EsVistaGlobal)
                    .Select(u => new
                    {
                        id = u.Id,
                        nombre = u.Nombre,
                        correo = u.Correo,
                        departamento = NormalizarDepartamento(u.Departamento),
                        rol = string.IsNullOrWhiteSpace(u.Rol) ? "Usuario" : u.Rol,
                        esJefeDepartamento = u.EsJefeDepartamento
                    })
                    .ToList();

                return Json(new
                {
                    ok = true,
                    departamento = deptoTarea,
                    usuarios = usuariosFiltrados
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando usuarios por área");

                return Json(new
                {
                    ok = false,
                    mensaje = $"No se pudieron cargar usuarios. Detalle: {ex.Message}"
                });
            }
        }

        [HttpPost("Asignar")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Asignar(
            [FromForm] int tareaId,
            [FromForm] string responsableCorreo,
            [FromForm] string? comentario,
            [FromForm] string? correo,
            [FromForm] string? nombre,
            [FromForm] string? departamento,
            [FromForm] string? rol)
        {
            try
            {
                var sesion = await ResolverSesionAsync(correo, departamento, rol, nombre);

                var tarea = await _context.TareasEjecucion
                    .Include(t => t.OrdenFabricacion)
                    .FirstOrDefaultAsync(t => t.Id == tareaId);

                if (tarea == null)
                    return Json(new { ok = false, mensaje = "La tarea no existe." });

                if (!PuedeAsignarTarea(tarea, sesion))
                    return Json(new { ok = false, mensaje = "No tienes permiso para asignar esta tarea." });

                if (EsCompletada(tarea.Estatus) || EsCancelada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea ya no está disponible para asignación." });

                responsableCorreo = (responsableCorreo ?? string.Empty).Trim();

                if (string.IsNullOrWhiteSpace(responsableCorreo))
                    return Json(new { ok = false, mensaje = "Selecciona un responsable." });

                var responsable = await _context.Usuarios
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Correo == responsableCorreo && u.EsActivo);

                if (responsable == null)
                    return Json(new { ok = false, mensaje = "El responsable seleccionado no existe o no está activo." });

                var deptoTarea = NormalizarDepartamento(tarea.Departamento);
                var deptoResponsable = NormalizarDepartamento(responsable.Departamento);

                if (!sesion.EsVistaGlobal && deptoResponsable != deptoTarea)
                    return Json(new { ok = false, mensaje = "El responsable debe pertenecer al área de la tarea." });

                var anterior = string.IsNullOrWhiteSpace(tarea.UsuarioAsignado)
                    ? "Sin usuario asignado"
                    : tarea.UsuarioAsignado;

                tarea.UsuarioAsignado = responsable.Correo;

                if (string.Equals(tarea.Estatus, "Pendiente", StringComparison.OrdinalIgnoreCase))
                {
                    tarea.NotificacionLiberacionEnviada = false;
                }

                tarea.NotificacionVencimientoEnviada = false;
                tarea.UltimaNotificacionAtraso = null;

                var ahora = DateTime.Now;

                var comentarioBitacora = $"Responsable asignado: {responsable.Nombre} ({responsable.Correo}). Anterior: {anterior}.";

                if (!string.IsNullOrWhiteSpace(comentario))
                {
                    comentarioBitacora += $" Comentario: {comentario.Trim()}";
                }

                _context.BitacoraTareas.Add(new BitacoraTarea
                {
                    TareaEjecucionId = tarea.Id,
                    FechaRegistro = ahora,
                    Usuario = sesion.Nombre,
                    Comentario = comentarioBitacora,
                    RutaArchivo = null
                });

                await _context.SaveChangesAsync();

                return Json(new
                {
                    ok = true,
                    mensaje = $"Tarea asignada a {responsable.Nombre}."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error asignando tarea {TareaId}", tareaId);

                return Json(new
                {
                    ok = false,
                    mensaje = $"No se pudo asignar la tarea. Detalle: {ex.Message}"
                });
            }
        }

        [HttpPost("Iniciar")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Iniciar(
            [FromForm] int tareaId,
            [FromForm] string? correo,
            [FromForm] string? nombre,
            [FromForm] string? departamento,
            [FromForm] string? rol)
        {
            try
            {
                var sesion = await ResolverSesionAsync(correo, departamento, rol, nombre);

                var tarea = await _context.TareasEjecucion
                    .Include(t => t.OrdenFabricacion)
                    .FirstOrDefaultAsync(t => t.Id == tareaId);

                if (tarea == null)
                    return Json(new { ok = false, mensaje = "La tarea no existe." });

                if (EsCompletada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea ya está completada." });

                if (EsCancelada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea está cancelada." });

                if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                    return Json(new { ok = false, mensaje = "La tarea está bloqueada. Primero deben cerrarse sus dependencias." });

                if (!PuedeTrabajarTarea(tarea, sesion))
                    return Json(new { ok = false, mensaje = "No tienes permiso para iniciar esta tarea." });

                var ahora = DateTime.Now;

                tarea.Estatus = "En Proceso";
                tarea.FechaInicioReal ??= ahora;

                if (string.IsNullOrWhiteSpace(tarea.UsuarioAsignado) && !string.IsNullOrWhiteSpace(sesion.Correo))
                    tarea.UsuarioAsignado = sesion.Correo;

                _context.BitacoraTareas.Add(new BitacoraTarea
                {
                    TareaEjecucionId = tarea.Id,
                    FechaRegistro = ahora,
                    Usuario = sesion.Nombre,
                    Comentario = "Tarea iniciada desde Mi Bandeja.",
                    RutaArchivo = null
                });

                await _context.SaveChangesAsync();

                return Json(new
                {
                    ok = true,
                    mensaje = "Tarea iniciada correctamente."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error iniciando tarea {TareaId}", tareaId);

                return Json(new
                {
                    ok = false,
                    mensaje = $"No se pudo iniciar la tarea. Detalle: {ex.Message}"
                });
            }
        }

        [HttpPost("Comentar")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Comentar(
            [FromForm] int tareaId,
            [FromForm] string comentario,
            [FromForm] string? correo,
            [FromForm] string? nombre,
            [FromForm] string? departamento,
            [FromForm] string? rol,
            [FromForm] IFormFile? archivo)
        {
            try
            {
                var sesion = await ResolverSesionAsync(correo, departamento, rol, nombre);

                var tarea = await _context.TareasEjecucion
                    .FirstOrDefaultAsync(t => t.Id == tareaId);

                if (tarea == null)
                    return Json(new { ok = false, mensaje = "La tarea no existe." });

                if (EsCompletada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea ya está completada." });

                if (!PuedeTrabajarTarea(tarea, sesion))
                    return Json(new { ok = false, mensaje = "No tienes permiso para comentar esta tarea." });

                if (string.IsNullOrWhiteSpace(comentario) && archivo == null)
                    return Json(new { ok = false, mensaje = "Captura un comentario o adjunta evidencia." });

                var ahora = DateTime.Now;
                var rutaArchivo = await GuardarArchivoAsync(archivo, tarea);

                if (!string.IsNullOrWhiteSpace(rutaArchivo))
                {
                    tarea.RutaEvidencia = rutaArchivo;
                    tarea.NotasEvidencia = comentario;
                }

                _context.BitacoraTareas.Add(new BitacoraTarea
                {
                    TareaEjecucionId = tarea.Id,
                    FechaRegistro = ahora,
                    Usuario = sesion.Nombre,
                    Comentario = string.IsNullOrWhiteSpace(comentario)
                        ? "Evidencia agregada."
                        : comentario.Trim(),
                    RutaArchivo = rutaArchivo
                });

                await _context.SaveChangesAsync();

                return Json(new
                {
                    ok = true,
                    mensaje = "Avance registrado correctamente."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error comentando tarea {TareaId}", tareaId);

                return Json(new
                {
                    ok = false,
                    mensaje = $"No se pudo registrar el avance. Detalle: {ex.Message}"
                });
            }
        }

        [HttpPost("Completar")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Completar(
            [FromForm] int tareaId,
            [FromForm] string? comentarioCierre,
            [FromForm] string? motivoRetraso,
            [FromForm] string? correo,
            [FromForm] string? nombre,
            [FromForm] string? departamento,
            [FromForm] string? rol,
            [FromForm] IFormFile? archivo)
        {
            try
            {
                var sesion = await ResolverSesionAsync(correo, departamento, rol, nombre);

                var tarea = await _context.TareasEjecucion
                    .Include(t => t.OrdenFabricacion)
                    .FirstOrDefaultAsync(t => t.Id == tareaId);

                if (tarea == null)
                    return Json(new { ok = false, mensaje = "La tarea no existe." });

                if (EsCompletada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea ya está completada." });

                if (EsCancelada(tarea.Estatus))
                    return Json(new { ok = false, mensaje = "La tarea está cancelada." });

                if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                    return Json(new { ok = false, mensaje = "La tarea está bloqueada." });

                if (!PuedeTrabajarTarea(tarea, sesion))
                    return Json(new { ok = false, mensaje = "No tienes permiso para completar esta tarea." });

                var ahora = DateTime.Now;
                var rutaArchivo = await GuardarArchivoAsync(archivo, tarea);

                var evidenciaActual = !string.IsNullOrWhiteSpace(tarea.RutaEvidencia);
                var evidenciaNueva = !string.IsNullOrWhiteSpace(rutaArchivo);

                if (tarea.RequiereEvidencia && !evidenciaActual && !evidenciaNueva)
                {
                    return Json(new
                    {
                        ok = false,
                        mensaje = "Esta tarea requiere evidencia. Adjunta un archivo antes de completarla."
                    });
                }

                var retraso = Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);

                if (retraso > 0 && string.IsNullOrWhiteSpace(motivoRetraso))
                {
                    return Json(new
                    {
                        ok = false,
                        mensaje = "La tarea tiene retraso. Captura el motivo antes de cerrarla."
                    });
                }

                tarea.Estatus = "Completada";
                tarea.FechaCompletada = ahora;
                tarea.FechaInicioReal ??= tarea.FechaAsignacion;
                tarea.DuracionRealHoras = Math.Max(0, (ahora - tarea.FechaAsignacion).TotalHours);
                tarea.HorasRetraso = retraso;
                tarea.MotivoRetraso = string.IsNullOrWhiteSpace(motivoRetraso) ? null : motivoRetraso.Trim();
                tarea.ComentarioCierre = string.IsNullOrWhiteSpace(comentarioCierre) ? null : comentarioCierre.Trim();
                tarea.UsuarioCompleto = sesion.Nombre;

                if (!string.IsNullOrWhiteSpace(rutaArchivo))
                {
                    tarea.RutaEvidencia = rutaArchivo;
                    tarea.NotasEvidencia = comentarioCierre;
                }

                _context.BitacoraTareas.Add(new BitacoraTarea
                {
                    TareaEjecucionId = tarea.Id,
                    FechaRegistro = ahora,
                    Usuario = sesion.Nombre,
                    Comentario = $"Tarea completada. {(string.IsNullOrWhiteSpace(comentarioCierre) ? "" : comentarioCierre.Trim())}",
                    RutaArchivo = rutaArchivo
                });

                await DesbloquearSiguientesAsync(tarea, ahora);
                await CerrarOrdenSiTodasEstanCompletasAsync(tarea.OrdenFabricacionId);

                await _context.SaveChangesAsync();

                return Json(new
                {
                    ok = true,
                    mensaje = "Tarea completada correctamente."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error completando tarea {TareaId}", tareaId);

                return Json(new
                {
                    ok = false,
                    mensaje = $"No se pudo completar la tarea. Detalle: {ex.Message}"
                });
            }
        }

        [HttpGet("Bitacora")]
        public async Task<IActionResult> Bitacora([FromQuery] int tareaId)
        {
            var bitacora = await _context.BitacoraTareas
                .AsNoTracking()
                .Where(b => b.TareaEjecucionId == tareaId)
                .OrderByDescending(b => b.FechaRegistro)
                .Select(b => new
                {
                    b.Id,
                    b.FechaRegistro,
                    b.Usuario,
                    b.Comentario,
                    b.RutaArchivo
                })
                .ToListAsync();

            return Json(new
            {
                ok = true,
                bitacora
            });
        }

        private async Task<UsuarioSesion> ResolverSesionAsync(
            string? correo,
            string? departamento,
            string? rol,
            string? nombre)
        {
            correo = (correo ?? string.Empty).Trim();
            departamento = (departamento ?? string.Empty).Trim();
            rol = (rol ?? string.Empty).Trim();
            nombre = (nombre ?? string.Empty).Trim();

            Usuario? usuario = null;

            if (!string.IsNullOrWhiteSpace(correo))
            {
                usuario = await _context.Usuarios
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Correo == correo);
            }

            if (usuario == null && !string.IsNullOrWhiteSpace(nombre))
            {
                usuario = await _context.Usuarios
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Nombre == nombre);
            }

            if (usuario == null && string.IsNullOrWhiteSpace(correo) && string.IsNullOrWhiteSpace(departamento))
            {
                usuario = await _context.Usuarios
                    .AsNoTracking()
                    .Where(u => u.EsActivo)
                    .OrderByDescending(u => u.Departamento == "TI")
                    .ThenBy(u => u.Id)
                    .FirstOrDefaultAsync();
            }

            if (usuario != null)
            {
                var sesionUsuario = new UsuarioSesion
                {
                    Nombre = usuario.Nombre,
                    Correo = usuario.Correo,
                    Departamento = NormalizarDepartamento(usuario.Departamento),
                    Rol = string.IsNullOrWhiteSpace(usuario.Rol) ? "Usuario" : usuario.Rol.Trim()
                };

                sesionUsuario.EsVistaGlobal = EsVistaGlobal(sesionUsuario.Rol, sesionUsuario.Departamento);
                sesionUsuario.EsJefeArea = EsJefeArea(sesionUsuario.Rol) || usuario.EsJefeDepartamento;

                return sesionUsuario;
            }

            var sesion = new UsuarioSesion
            {
                Nombre = string.IsNullOrWhiteSpace(nombre) ? "Usuario" : nombre,
                Correo = correo,
                Departamento = NormalizarDepartamento(departamento),
                Rol = string.IsNullOrWhiteSpace(rol) ? "Usuario" : rol
            };

            sesion.EsVistaGlobal = EsVistaGlobal(sesion.Rol, sesion.Departamento);
            sesion.EsJefeArea = EsJefeArea(sesion.Rol);

            return sesion;
        }

        private async Task DesbloquearSiguientesAsync(
            TareaEjecucion tareaCompletada,
            DateTime ahora)
        {
            var siguientes = await _context.TareasEjecucion
                .Where(t =>
                    t.OrdenFabricacionId == tareaCompletada.OrdenFabricacionId &&
                    t.Estatus == "Bloqueada")
                .ToListAsync();

            if (siguientes.Count == 0)
                return;

            var idsPlantillas = siguientes
                .Select(s => s.PlantillaTareaId)
                .Distinct()
                .ToList();

            var plantillas = await _context.PlantillasTareas
                .Where(p => idsPlantillas.Contains(p.Id))
                .ToListAsync();

            foreach (var siguiente in siguientes)
            {
                var plantilla = plantillas.FirstOrDefault(p => p.Id == siguiente.PlantillaTareaId);

                if (plantilla == null)
                    continue;

                if (!string.Equals(plantilla.DependeDe_ID, tareaCompletada.PlantillaTareaId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var dependenciaPendiente = await _context.TareasEjecucion
                    .AnyAsync(t =>
                        t.OrdenFabricacionId == tareaCompletada.OrdenFabricacionId &&
                        t.PlantillaTareaId == plantilla.DependeDe_ID &&
                        t.Estatus != "Completada" &&
                        t.Estatus != "Completado" &&
                        t.Estatus != "Cerrada" &&
                        t.Estatus != "Cerrado");

                if (dependenciaPendiente)
                    continue;

                siguiente.Estatus = "Pendiente";
                siguiente.FechaAsignacion = ahora;
                siguiente.FechaInicioReal = null;
                siguiente.FechaPlaneada = ahora.AddHours(Math.Max(0.1, siguiente.DuracionProgramadaHoras));
                siguiente.NotificacionLiberacionEnviada = false;
                siguiente.NotificacionVencimientoEnviada = false;
                siguiente.UltimaNotificacionAtraso = null;
                siguiente.VecesNotificado = 0;
                siguiente.NivelEscalamiento = Math.Max(1, siguiente.NivelEscalamiento);

                _context.BitacoraTareas.Add(new BitacoraTarea
                {
                    TareaEjecucionId = siguiente.Id,
                    FechaRegistro = ahora,
                    Usuario = "Sistema",
                    Comentario = $"Tarea liberada automáticamente al completar: {tareaCompletada.NombreTarea}.",
                    RutaArchivo = null
                });
            }
        }

        private async Task CerrarOrdenSiTodasEstanCompletasAsync(string ordenFabricacionId)
        {
            var tareasOrden = await _context.TareasEjecucion
                .Where(t => t.OrdenFabricacionId == ordenFabricacionId)
                .ToListAsync();

            if (tareasOrden.Count == 0)
                return;

            if (!tareasOrden.All(t => EsCompletada(t.Estatus) || EsCancelada(t.Estatus)))
                return;

            var orden = await _context.OrdenesFabricacion
                .FirstOrDefaultAsync(o => o.Id == ordenFabricacionId);

            if (orden == null)
                return;

            orden.EstadoGlobal = "Cerrado";
        }

        private async Task<string?> GuardarArchivoAsync(IFormFile? archivo, TareaEjecucion tarea)
        {
            if (archivo == null || archivo.Length == 0)
                return null;

            var extensionesPermitidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".pdf", ".jpg", ".jpeg", ".png", ".xlsx", ".xls", ".docx", ".txt", ".csv"
            };

            var extension = Path.GetExtension(archivo.FileName);

            if (!extensionesPermitidas.Contains(extension))
                throw new InvalidOperationException("Tipo de archivo no permitido.");

            var webRoot = _env.WebRootPath;

            if (string.IsNullOrWhiteSpace(webRoot))
            {
                webRoot = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            }

            var carpetaRelativa = Path.Combine("evidencias", tarea.OrdenFabricacionId);
            var carpetaFisica = Path.Combine(webRoot, carpetaRelativa);

            if (!Directory.Exists(carpetaFisica))
                Directory.CreateDirectory(carpetaFisica);

            var nombreOriginal = Path.GetFileNameWithoutExtension(archivo.FileName);
            var nombreSeguro = $"{tarea.Id}_{DateTime.Now:yyyyMMddHHmmss}_{nombreOriginal}{extension}";
            var nombreFinal = LimpiarNombreArchivo(nombreSeguro);
            var rutaFisica = Path.Combine(carpetaFisica, nombreFinal);

            await using var stream = new FileStream(rutaFisica, FileMode.Create);
            await archivo.CopyToAsync(stream);

            return "/" + carpetaRelativa.Replace("\\", "/") + "/" + nombreFinal;
        }

        private static bool PuedeTrabajarTarea(
            TareaEjecucion tarea,
            UsuarioSesion sesion)
        {
            if (sesion.EsVistaGlobal)
                return true;

            if (sesion.EsJefeArea && NormalizarDepartamento(tarea.Departamento) == sesion.Departamento)
                return true;

            if (!string.IsNullOrWhiteSpace(tarea.UsuarioAsignado) &&
                string.Equals(tarea.UsuarioAsignado.Trim(), sesion.Correo, StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.IsNullOrWhiteSpace(tarea.UsuarioAsignado) &&
                NormalizarDepartamento(tarea.Departamento) == sesion.Departamento)
                return true;

            return false;
        }

        private static bool PuedeAsignarTarea(
            TareaEjecucion tarea,
            UsuarioSesion sesion)
        {
            if (sesion.EsVistaGlobal)
                return true;

            if (sesion.EsJefeArea && NormalizarDepartamento(tarea.Departamento) == sesion.Departamento)
                return true;

            return false;
        }

        private static bool EsVistaGlobal(string? rol, string? departamento)
        {
            rol = (rol ?? string.Empty).Trim();

            // TI ya no da vista global por default.
            // Vista global solo para administración o gerencia.
            return string.Equals(rol, "SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rol, "Gerencia", StringComparison.OrdinalIgnoreCase);
        }

        private static bool EsJefeArea(string? rol)
        {
            rol = (rol ?? string.Empty).Trim();

            return string.Equals(rol, "JefeArea", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rol, "JefeÁrea", StringComparison.OrdinalIgnoreCase);
        }

        private static double ObtenerHorasProgramadas(TareaEjecucion tarea)
        {
            if (tarea.DuracionProgramadaHoras > 0)
                return tarea.DuracionProgramadaHoras;

            return Math.Max(0.1, (tarea.FechaPlaneada - tarea.FechaAsignacion).TotalHours);
        }

        private static double ObtenerHorasRetraso(TareaEjecucion tarea, DateTime ahora)
        {
            var retrasoGuardado = tarea.HorasRetraso ?? 0d;

            if (retrasoGuardado > 0 && EsCompletada(tarea.Estatus))
                return retrasoGuardado;

            if (EsCompletada(tarea.Estatus) && tarea.FechaCompletada.HasValue)
                return Math.Max(0, (tarea.FechaCompletada.Value - tarea.FechaPlaneada).TotalHours);

            if (!EsCompletada(tarea.Estatus) && !EsCancelada(tarea.Estatus))
                return Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);

            return 0;
        }

        private static double CalcularRiesgoTarea(TareaEjecucion tarea, DateTime ahora)
        {
            if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                return 0;

            var programado = Math.Max(0.1, ObtenerHorasProgramadas(tarea));
            var retraso = ObtenerHorasRetraso(tarea, ahora);

            var riesgo = 0.0;

            if (retraso > 0)
                riesgo += Math.Min(65, retraso / programado * 45);

            if (string.IsNullOrWhiteSpace(tarea.UsuarioAsignado))
                riesgo += 15;

            if (tarea.RequiereEvidencia && string.IsNullOrWhiteSpace(tarea.RutaEvidencia))
                riesgo += 8;

            riesgo += Math.Min(20, tarea.VecesNotificado * 5);

            if (EsTareaCritica(tarea.NombreTarea))
                riesgo += 12;

            return Math.Round(Math.Min(100, riesgo), 2);
        }

        private static string ObtenerNivelRiesgo(double riesgo)
        {
            if (riesgo >= 75)
                return "Crítico";

            if (riesgo >= 50)
                return "Alto";

            if (riesgo >= 25)
                return "Medio";

            return "Bajo";
        }

        private static string ObtenerRecomendacionTarea(TareaEjecucion tarea, DateTime ahora)
        {
            var retraso = ObtenerHorasRetraso(tarea, ahora);

            if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                return "Esperar a que se cierre la tarea anterior.";

            if (retraso > 0 && string.IsNullOrWhiteSpace(tarea.UsuarioAsignado))
                return "Asignar responsable y pedir compromiso de cierre.";

            if (retraso > 0)
                return "Registrar motivo de retraso y cerrar cuanto antes.";

            if (tarea.RequiereEvidencia && string.IsNullOrWhiteSpace(tarea.RutaEvidencia))
                return "Preparar evidencia antes de completar.";

            return "Trabajar normalmente y cerrar dentro del tiempo asignado.";
        }

        private static bool EsTareaCritica(string? nombreTarea)
        {
            if (string.IsNullOrWhiteSpace(nombreTarea))
                return false;

            var texto = nombreTarea.ToLowerInvariant();

            return texto.Contains("factura") ||
                   texto.Contains("pago") ||
                   texto.Contains("anticipo") ||
                   texto.Contains("oc") ||
                   texto.Contains("stock") ||
                   texto.Contains("embarque") ||
                   texto.Contains("flete") ||
                   texto.Contains("entrega") ||
                   texto.Contains("recepción") ||
                   texto.Contains("recepcion") ||
                   texto.Contains("producción") ||
                   texto.Contains("produccion") ||
                   texto.Contains("orden");
        }

        private static bool EsCompletada(string? estatus)
        {
            return string.Equals(estatus, "Completada", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(estatus, "Completado", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(estatus, "Cerrada", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(estatus, "Cerrado", StringComparison.OrdinalIgnoreCase);
        }

        private static bool EsCancelada(string? estatus)
        {
            return string.Equals(estatus, "Cancelada", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(estatus, "Cancelado", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizarDepartamento(string? departamento)
        {
            if (string.IsNullOrWhiteSpace(departamento))
                return "SIN ASIGNAR";

            var clave = departamento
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
                .Replace("_", "")
                .Replace("-", "")
                .Replace(" ", "");

            return clave switch
            {
                "ALMACEN" => "ALMACÉN",
                "COMERCIAL" => "COMERCIAL",
                "COMPRAS" => "COMPRAS",
                "CONTADURIA" => "CONTADURÍA",
                "CONTROLPRESUPUESTAL" => "CONTROL PRESUPUESTAL",
                "LOGISTICA" => "LOGÍSTICA",
                "MANUFACTURA" => "MANUFACTURA",
                "NSFORT" => "NS FORT",
                "NSEQUIPO" => "NS EQUIPO",
                "PROVEEDOR" => "PROVEEDOR",
                "TESORERIA" => "TESORERÍA",
                "TI" => "TI",
                "SINASIGNAR" => "SIN ASIGNAR",
                _ => departamento.Trim().ToUpperInvariant()
            };
        }

        private static string LimpiarNombreArchivo(string nombre)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                nombre = nombre.Replace(c, '_');

            return nombre;
        }
    }
}