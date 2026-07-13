using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;

namespace NS_ERP.Controllers
{
    [Route("Tareas")]
    public class TareasController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<TareasController> _logger;

        public TareasController(
            AppDbContext context,
            ILogger<TareasController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [HttpGet("Detalle/{id:int}")]
        public IActionResult Detalle(int id)
        {
            ViewData["Title"] = "Detalle de Tarea";
            ViewData["ActiveMenu"] = "MisTareas";
            ViewBag.TareaId = id;

            return View();
        }

        [HttpGet("DetalleDatos/{id:int}")]
        public async Task<IActionResult> DetalleDatos(int id)
        {
            try
            {
                var ahora = DateTime.Now;

                var tarea = await _context.TareasEjecucion
                    .AsNoTracking()
                    .Include(t => t.OrdenFabricacion)
                        .ThenInclude(o => o.Cliente)
                    .Include(t => t.OrdenFabricacion)
                        .ThenInclude(o => o.Proyecto)
                    .FirstOrDefaultAsync(t => t.Id == id);

                if (tarea == null)
                {
                    return NotFound(new
                    {
                        ok = false,
                        mensaje = "La tarea no existe."
                    });
                }

                var tareasOrden = await _context.TareasEjecucion
                    .AsNoTracking()
                    .Where(t => t.OrdenFabricacionId == tarea.OrdenFabricacionId)
                    .OrderBy(t => t.FechaAsignacion)
                    .ThenBy(t => t.FechaPlaneada)
                    .ThenBy(t => t.Id)
                    .ToListAsync();

                var bitacora = await _context.BitacoraTareas
                    .AsNoTracking()
                    .Where(b => b.TareaEjecucionId == id)
                    .OrderByDescending(b => b.FechaRegistro)
                    .Select(b => new
                    {
                        b.Id,
                        b.FechaRegistro,
                        Usuario = string.IsNullOrWhiteSpace(b.Usuario) ? "Sistema" : b.Usuario,
                        Comentario = string.IsNullOrWhiteSpace(b.Comentario) ? "Sin comentario" : b.Comentario,
                        b.RutaArchivo
                    })
                    .ToListAsync();

                var indiceActual = tareasOrden.FindIndex(t => t.Id == tarea.Id);

                var anterior = indiceActual > 0
                    ? tareasOrden[indiceActual - 1]
                    : null;

                var siguiente = indiceActual >= 0 && indiceActual < tareasOrden.Count - 1
                    ? tareasOrden[indiceActual + 1]
                    : null;

                var programado = ObtenerHorasProgramadas(tarea);
                var real = ObtenerHorasReales(tarea, ahora);
                var retraso = ObtenerHorasRetraso(tarea, ahora);
                var riesgo = CalcularRiesgoTarea(tarea, ahora);

                var tareasCompletadas = tareasOrden.Count(t => EsCompletada(t.Estatus));
                var avanceOrden = tareasOrden.Count == 0
                    ? 0
                    : Math.Round((double)tareasCompletadas / tareasOrden.Count * 100, 2);

                var eventos = CrearEventosTimeline(tarea, bitacora, ahora);

                var response = new
                {
                    ok = true,
                    generado = ahora,
                    tarea = new
                    {
                        tarea.Id,
                        tarea.OrdenFabricacionId,
                        NombreTarea = tarea.NombreTarea ?? "Sin nombre",
                        Departamento = NormalizarDepartamento(tarea.Departamento),
                        Estatus = tarea.Estatus ?? "Sin estatus",
                        Fase = tarea.Fase ?? "Sin fase",
                        UsuarioAsignado = string.IsNullOrWhiteSpace(tarea.UsuarioAsignado)
                            ? "Sin usuario asignado"
                            : tarea.UsuarioAsignado,
                        UsuarioCompleto = string.IsNullOrWhiteSpace(tarea.UsuarioCompleto)
                            ? null
                            : tarea.UsuarioCompleto,
                        tarea.FechaAsignacion,
                        tarea.FechaInicioReal,
                        tarea.FechaPlaneada,
                        tarea.FechaCompletada,
                        tarea.RequiereEvidencia,
                        TieneEvidencia = !string.IsNullOrWhiteSpace(tarea.RutaEvidencia),
                        tarea.RutaEvidencia,
                        tarea.NotasEvidencia,
                        tarea.MotivoRetraso,
                        tarea.ComentarioCierre,
                        tarea.VecesNotificado,
                        tarea.NivelEscalamiento,
                        ProgramadoHoras = Math.Round(programado, 2),
                        RealHoras = Math.Round(real, 2),
                        RetrasoHoras = Math.Round(retraso, 2),
                        Riesgo = riesgo,
                        NivelRiesgo = ObtenerNivelRiesgo(riesgo),
                        Diagnostico = ObtenerDiagnosticoTarea(tarea, ahora),
                        Recomendacion = ObtenerRecomendacionTarea(tarea, ahora)
                    },
                    orden = new
                    {
                        Id = tarea.OrdenFabricacion?.Id ?? tarea.OrdenFabricacionId,
                        Cliente = tarea.OrdenFabricacion?.Cliente?.Nombre ?? "Sin cliente",
                        Proyecto = tarea.OrdenFabricacion?.Proyecto?.Nombre ?? "Sin proyecto",
                        TipoProceso = tarea.OrdenFabricacion?.TipoProceso ?? "Sin tipo",
                        DepartamentoOrigen = NormalizarDepartamento(tarea.OrdenFabricacion?.DepartamentoOrigen),
                        EstadoGlobal = tarea.OrdenFabricacion?.EstadoGlobal ?? "Sin estado",
                        FechaRegistro = tarea.OrdenFabricacion?.FechaRegistro,
                        TotalTareas = tareasOrden.Count,
                        TareasCompletadas = tareasCompletadas,
                        Avance = avanceOrden
                    },
                    dependencia = new
                    {
                        anterior = anterior == null ? null : new
                        {
                            anterior.Id,
                            anterior.NombreTarea,
                            Departamento = NormalizarDepartamento(anterior.Departamento),
                            anterior.Estatus,
                            anterior.FechaPlaneada,
                            EsCompletada = EsCompletada(anterior.Estatus)
                        },
                        siguiente = siguiente == null ? null : new
                        {
                            siguiente.Id,
                            siguiente.NombreTarea,
                            Departamento = NormalizarDepartamento(siguiente.Departamento),
                            siguiente.Estatus,
                            siguiente.FechaPlaneada,
                            EsCompletada = EsCompletada(siguiente.Estatus)
                        }
                    },
                    flujoOrden = tareasOrden.Select((t, index) => new
                    {
                        Numero = index + 1,
                        t.Id,
                        NombreTarea = t.NombreTarea ?? "Sin nombre",
                        Departamento = NormalizarDepartamento(t.Departamento),
                        Estatus = t.Estatus ?? "Sin estatus",
                        UsuarioAsignado = string.IsNullOrWhiteSpace(t.UsuarioAsignado)
                            ? "Sin usuario asignado"
                            : t.UsuarioAsignado,
                        t.FechaAsignacion,
                        t.FechaPlaneada,
                        t.FechaCompletada,
                        RetrasoHoras = Math.Round(ObtenerHorasRetraso(t, ahora), 2),
                        EsActual = t.Id == tarea.Id,
                        EsCompletada = EsCompletada(t.Estatus),
                        NivelRiesgo = ObtenerNivelRiesgo(CalcularRiesgoTarea(t, ahora))
                    }).ToList(),
                    bitacora,
                    eventos
                };

                return Json(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cargando detalle de tarea {TareaId}", id);

                return StatusCode(500, new
                {
                    ok = false,
                    mensaje = "Error cargando detalle de tarea.",
                    detalle = ex.Message
                });
            }
        }

        private static List<object> CrearEventosTimeline(
            dynamic tarea,
            IEnumerable<dynamic> bitacora,
            DateTime ahora)
        {
            var eventos = new List<object>();

            eventos.Add(new
            {
                tipo = "asignacion",
                titulo = "Tarea asignada",
                descripcion = $"Asignada a {(string.IsNullOrWhiteSpace(tarea.UsuarioAsignado) ? "Sin usuario asignado" : tarea.UsuarioAsignado)}",
                fecha = tarea.FechaAsignacion,
                icono = "bi-person-check-fill",
                nivel = "info"
            });

            if (tarea.FechaInicioReal != null)
            {
                eventos.Add(new
                {
                    tipo = "inicio",
                    titulo = "Tarea iniciada",
                    descripcion = "La tarea fue marcada en proceso.",
                    fecha = tarea.FechaInicioReal,
                    icono = "bi-play-fill",
                    nivel = "info"
                });
            }

            eventos.Add(new
            {
                tipo = "vencimiento",
                titulo = "Fecha compromiso",
                descripcion = tarea.FechaPlaneada < ahora && !EsCompletada(tarea.Estatus)
                    ? "La tarea está vencida."
                    : "Fecha planeada de cierre.",
                fecha = tarea.FechaPlaneada,
                icono = tarea.FechaPlaneada < ahora && !EsCompletada(tarea.Estatus)
                    ? "bi-alarm-fill"
                    : "bi-calendar-check",
                nivel = tarea.FechaPlaneada < ahora && !EsCompletada(tarea.Estatus)
                    ? "danger"
                    : "warning"
            });

            if (tarea.FechaCompletada != null)
            {
                eventos.Add(new
                {
                    tipo = "cierre",
                    titulo = "Tarea completada",
                    descripcion = string.IsNullOrWhiteSpace(tarea.ComentarioCierre)
                        ? "La tarea fue cerrada."
                        : tarea.ComentarioCierre,
                    fecha = tarea.FechaCompletada,
                    icono = "bi-check-circle-fill",
                    nivel = "success"
                });
            }

            foreach (var b in bitacora)
            {
                eventos.Add(new
                {
                    tipo = "bitacora",
                    titulo = $"Bitácora · {b.Usuario}",
                    descripcion = b.Comentario,
                    fecha = b.FechaRegistro,
                    icono = string.IsNullOrWhiteSpace(b.RutaArchivo)
                        ? "bi-chat-dots-fill"
                        : "bi-paperclip",
                    nivel = string.IsNullOrWhiteSpace(b.RutaArchivo)
                        ? "info"
                        : "success",
                    rutaArchivo = b.RutaArchivo
                });
            }

            return eventos
                .OrderByDescending(e =>
                {
                    var prop = e.GetType().GetProperty("fecha");
                    var value = prop?.GetValue(e);

                    return value is DateTime fecha ? fecha : DateTime.MinValue;
                })
                .Cast<object>()
                .ToList();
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

        private static double ObtenerHorasProgramadas(dynamic tarea)
        {
            if (tarea.DuracionProgramadaHoras > 0)
                return tarea.DuracionProgramadaHoras;

            return Math.Max(0.1, (tarea.FechaPlaneada - tarea.FechaAsignacion).TotalHours);
        }

        private static double ObtenerHorasReales(dynamic tarea, DateTime ahora)
        {
            var duracionGuardada = tarea.DuracionRealHoras ?? 0d;

            if (duracionGuardada > 0)
                return duracionGuardada;

            if (EsCompletada(tarea.Estatus) && tarea.FechaCompletada != null)
                return Math.Max(0, (tarea.FechaCompletada - tarea.FechaAsignacion).TotalHours);

            if (!EsCompletada(tarea.Estatus))
                return Math.Max(0, (ahora - tarea.FechaAsignacion).TotalHours);

            return 0;
        }

        private static double ObtenerHorasRetraso(dynamic tarea, DateTime ahora)
        {
            var retrasoGuardado = tarea.HorasRetraso ?? 0d;

            if (retrasoGuardado > 0 && EsCompletada(tarea.Estatus))
                return retrasoGuardado;

            if (EsCompletada(tarea.Estatus) && tarea.FechaCompletada != null)
                return Math.Max(0, (tarea.FechaCompletada - tarea.FechaPlaneada).TotalHours);

            if (!EsCompletada(tarea.Estatus) && !EsCancelada(tarea.Estatus))
                return Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);

            return 0;
        }

        private static double CalcularRiesgoTarea(dynamic tarea, DateTime ahora)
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

        private static string ObtenerDiagnosticoTarea(dynamic tarea, DateTime ahora)
        {
            var retraso = ObtenerHorasRetraso(tarea, ahora);

            if (EsCompletada(tarea.Estatus))
                return "La tarea ya fue cerrada. Revisa tiempos reales, evidencia y bitácora.";

            if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                return "La tarea está bloqueada por una dependencia anterior.";

            if (retraso > 0 && string.IsNullOrWhiteSpace(tarea.UsuarioAsignado))
                return "La tarea está vencida y no tiene responsable asignado.";

            if (retraso > 0)
                return "La tarea está vencida. Debe registrarse motivo de retraso al cierre.";

            if (tarea.RequiereEvidencia && string.IsNullOrWhiteSpace(tarea.RutaEvidencia))
                return "La tarea requiere evidencia antes de poder cerrarse correctamente.";

            return "La tarea está dentro de control.";
        }

        private static string ObtenerRecomendacionTarea(dynamic tarea, DateTime ahora)
        {
            var retraso = ObtenerHorasRetraso(tarea, ahora);

            if (EsCompletada(tarea.Estatus))
                return "Validar evidencia y revisar si el tiempo real fue mayor al programado.";

            if (string.Equals(tarea.Estatus, "Bloqueada", StringComparison.OrdinalIgnoreCase))
                return "Revisar la tarea anterior del flujo y acelerar su cierre.";

            if (retraso > 0 && string.IsNullOrWhiteSpace(tarea.UsuarioAsignado))
                return "Asignar responsable inmediato y pedir compromiso de cierre.";

            if (retraso > 0)
                return "Cerrar la tarea cuanto antes y documentar el motivo del atraso.";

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
    }
}