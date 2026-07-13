using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;

namespace NS_ERP.Controllers
{
    public class SeguimientoPedidosController : Controller
    {
        private readonly AppDbContext _context;

        public SeguimientoPedidosController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet("/OrdenesFabricacion/SeguimientoPedidos")]
        public async Task<IActionResult> SeguimientoPedidos()
        {
            var ahora = DateTime.Now;

            var ordenes = await _context.OrdenesFabricacion
                .AsNoTracking()
                .Include(o => o.Cliente)
                .Include(o => o.Proyecto)
                .OrderByDescending(o => o.FechaRegistro)
                .Take(120)
                .ToListAsync();

            var tareas = await _context.TareasEjecucion
                .AsNoTracking()
                .OrderBy(t => t.FechaPlaneada)
                .ToListAsync();

            var tareasPorOrden = tareas
                .GroupBy(t => t.OrdenFabricacionId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var ordenesDto = ordenes.Select(o =>
            {
                tareasPorOrden.TryGetValue(o.Id, out var tareasOrden);
                tareasOrden ??= new List<TareaEjecucion>();

                var tareasActivas = tareasOrden
                    .Where(t => !EsCompletada(t.Estatus) && !EsCancelada(t.Estatus))
                    .OrderBy(t => t.FechaPlaneada)
                    .ToList();

                var tareasVencidas = tareasActivas
                    .Where(t => t.FechaPlaneada < ahora)
                    .ToList();

                var tareasCompletadas = tareasOrden
                    .Where(t => EsCompletada(t.Estatus))
                    .ToList();

                var fechaCompromiso = tareasOrden.Count > 0
                    ? tareasOrden.Max(t => t.FechaPlaneada)
                    : o.FechaRegistro;

                var tareaActiva = tareasActivas.FirstOrDefault();

                var estatusCalculado = CalcularEstadoOrden(
                    o,
                    tareasOrden,
                    tareasVencidas);

                var avance = tareasOrden.Count == 0
                    ? 0
                    : Math.Round((double)tareasCompletadas.Count / tareasOrden.Count * 100, 2);

                var retrasoTotalHoras = Math.Round(
                    tareasOrden.Sum(t => ObtenerHorasRetraso(t, ahora)),
                    2);

                var riesgo = CalcularRiesgoOrden(tareasOrden, ahora);

                return new
                {
                    id = o.Id,
                    cliente = o.Cliente?.Nombre ?? "Sin cliente",
                    proyecto = o.Proyecto?.Nombre ?? "Sin proyecto",
                    tipoProceso = o.TipoProceso ?? "",
                    departamentoOrigen = NormalizarDepartamento(o.DepartamentoOrigen),
                    fechaInicio = o.FechaRegistro,
                    fechaCompromiso,
                    estatus = estatusCalculado,
                    estadoGlobal = o.EstadoGlobal ?? estatusCalculado,
                    departamentoActivo = tareaActiva == null
                        ? "Sin tarea activa"
                        : NormalizarDepartamento(tareaActiva.Departamento),
                    tareaActiva = tareaActiva?.NombreTarea ?? "Sin tarea activa",
                    tareasTotales = tareasOrden.Count,
                    tareasCompletadas = tareasCompletadas.Count,
                    tareasPendientes = tareasActivas.Count,
                    tareasVencidas = tareasVencidas.Count,
                    avance,
                    retrasoTotalHoras,
                    riesgo,
                    nivelRiesgo = ObtenerNivelRiesgo(riesgo)
                };
            })
            .OrderByDescending(o => o.riesgo)
            .ThenByDescending(o => o.tareasVencidas)
            .ThenByDescending(o => o.fechaInicio)
            .ToList();

            var response = new
            {
                generado = ahora,
                metricas = new
                {
                    total = ordenesDto.Count,
                    enTiempo = ordenesDto.Count(o => o.estatus == "En Tiempo"),
                    atrasados = ordenesDto.Count(o => o.estatus == "Atrasado"),
                    cerrados = ordenesDto.Count(o => o.estatus == "Cerrado"),
                    riesgoAlto = ordenesDto.Count(o =>
                        o.nivelRiesgo == "Alto" ||
                        o.nivelRiesgo == "Crítico")
                },
                ordenes = ordenesDto
            };

            return Json(response);
        }

        private static string CalcularEstadoOrden(
            OrdenFabricacion orden,
            List<TareaEjecucion> tareas,
            List<TareaEjecucion> vencidas)
        {
            if (string.Equals(orden.EstadoGlobal, "Cerrado", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(orden.EstadoGlobal, "Cerrada", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(orden.EstadoGlobal, "Completada", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(orden.EstadoGlobal, "Completado", StringComparison.OrdinalIgnoreCase))
            {
                return "Cerrado";
            }

            if (tareas.Count > 0 && tareas.All(t => EsCompletada(t.Estatus)))
            {
                return "Cerrado";
            }

            if (vencidas.Count > 0)
            {
                return "Atrasado";
            }

            return "En Tiempo";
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

        private static double ObtenerHorasRetraso(TareaEjecucion tarea, DateTime ahora)
        {
            var retrasoGuardado = tarea.HorasRetraso ?? 0d;

            if (retrasoGuardado > 0)
                return retrasoGuardado;

            if (EsCompletada(tarea.Estatus) && tarea.FechaCompletada.HasValue)
            {
                return Math.Max(0, (tarea.FechaCompletada.Value - tarea.FechaPlaneada).TotalHours);
            }

            if (!EsCompletada(tarea.Estatus) && !EsCancelada(tarea.Estatus))
            {
                return Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);
            }

            return 0;
        }

        private static double CalcularRiesgoOrden(List<TareaEjecucion> tareas, DateTime ahora)
        {
            if (tareas.Count == 0)
                return 0;

            var activas = tareas
                .Where(t => !EsCompletada(t.Estatus) && !EsCancelada(t.Estatus))
                .ToList();

            var vencidas = activas.Count(t => t.FechaPlaneada < ahora);
            var sinUsuario = activas.Count(t => string.IsNullOrWhiteSpace(t.UsuarioAsignado));
            var retrasoTotal = activas.Sum(t => ObtenerHorasRetraso(t, ahora));

            var avance = tareas.Count == 0
                ? 0
                : (double)tareas.Count(t => EsCompletada(t.Estatus)) / tareas.Count * 100;

            var riesgo = 0.0;

            riesgo += vencidas * 22;
            riesgo += sinUsuario * 8;
            riesgo += Math.Min(40, retrasoTotal * 2);
            riesgo += Math.Max(0, 45 - avance) * 0.3;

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
                _ => departamento.Trim().ToUpperInvariant()
            };
        }
    }
}