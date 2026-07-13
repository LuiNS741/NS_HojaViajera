using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;

namespace NS_ERP.Controllers
{
    [Route("Metricas")]
    public class MetricasController : Controller
    {
        private readonly AppDbContext _context;

        public MetricasController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet("Operativas")]
        public async Task<IActionResult> Operativas()
        {
            var ahora = DateTime.Now;

            var tareas = await _context.TareasEjecucion
                .AsNoTracking()
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Cliente)
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Proyecto)
                .OrderByDescending(t => t.Id)
                .ToListAsync();

            var tareasValidas = tareas
                .Where(t => !EsCancelada(t.Estatus))
                .ToList();

            var vencidas = tareasValidas
                .Where(t => EsVencida(t, ahora))
                .ToList();

            var completadas = tareasValidas
                .Where(t => EsCompletada(t.Estatus))
                .ToList();

            var completadasEnTiempo = completadas
                .Count(t => t.FechaCompletada.HasValue && t.FechaCompletada.Value <= t.FechaPlaneada);

            var cumplimientoGlobal = completadas.Count == 0
                ? 0
                : Math.Round((double)completadasEnTiempo / completadas.Count * 100, 2);

            var porDepartamento = tareasValidas
                .GroupBy(t => NormalizarDepartamento(t.Departamento))
                .Select(g =>
                {
                    var lista = g.ToList();

                    var total = lista.Count;
                    var completadasDepto = lista.Count(t => EsCompletada(t.Estatus));
                    var pendientes = lista.Count(t => !EsCompletada(t.Estatus) && !EsCancelada(t.Estatus));
                    var vencidasDepto = lista.Count(t => EsVencida(t, ahora));

                    var completadasEnTiempoDepto = lista.Count(t =>
                        EsCompletada(t.Estatus) &&
                        t.FechaCompletada.HasValue &&
                        t.FechaCompletada.Value <= t.FechaPlaneada);

                    var cumplimientoDepto = completadasDepto == 0
                        ? 0
                        : Math.Round((double)completadasEnTiempoDepto / completadasDepto * 100, 2);

                    var programadoPromedio = lista.Count == 0
                        ? 0
                        : Math.Round(lista.Average(t => ObtenerHorasProgramadas(t)), 2);

                    var realPromedio = lista.Count == 0
                        ? 0
                        : Math.Round(lista.Average(t => ObtenerHorasReales(t, ahora)), 2);

                    var retrasoPromedio = lista.Count == 0
                        ? 0
                        : Math.Round(lista.Average(t => ObtenerHorasRetraso(t, ahora)), 2);

                    var retrasoTotal = Math.Round(lista.Sum(t => ObtenerHorasRetraso(t, ahora)), 2);

                    var riesgo = CalcularRiesgoDepartamento(
                        vencidasDepto,
                        retrasoPromedio,
                        cumplimientoDepto,
                        pendientes);

                    return new
                    {
                        departamento = g.Key,
                        tareas = total,
                        completadas = completadasDepto,
                        pendientes,
                        vencidas = vencidasDepto,
                        programadoPromedioHoras = programadoPromedio,
                        realPromedioHoras = realPromedio,
                        retrasoPromedioHoras = retrasoPromedio,
                        retrasoTotalHoras = retrasoTotal,
                        cumplimientoEnTiempo = cumplimientoDepto,
                        riesgo,
                        nivelRiesgo = ObtenerNivelRiesgo(riesgo)
                    };
                })
                .OrderByDescending(x => x.riesgo)
                .ThenByDescending(x => x.retrasoTotalHoras)
                .ToList();

            var cuellosBotella = tareasValidas
                .GroupBy(t => new
                {
                    Departamento = NormalizarDepartamento(t.Departamento),
                    Tarea = string.IsNullOrWhiteSpace(t.NombreTarea)
                        ? "Sin nombre"
                        : t.NombreTarea.Trim()
                })
                .Select(g =>
                {
                    var lista = g.ToList();

                    var retrasoTotal = Math.Round(lista.Sum(t => ObtenerHorasRetraso(t, ahora)), 2);
                    var realPromedio = Math.Round(lista.Average(t => ObtenerHorasReales(t, ahora)), 2);
                    var programadoPromedio = Math.Round(lista.Average(t => ObtenerHorasProgramadas(t)), 2);
                    var vencidasGrupo = lista.Count(t => EsVencida(t, ahora));

                    var impacto = Math.Round(
                        retrasoTotal +
                        Math.Max(0, realPromedio - programadoPromedio) +
                        vencidasGrupo * 8,
                        2);

                    return new
                    {
                        departamento = g.Key.Departamento,
                        tarea = g.Key.Tarea,
                        cantidad = lista.Count,
                        vencidas = vencidasGrupo,
                        programadoPromedioHoras = programadoPromedio,
                        realPromedioHoras = realPromedio,
                        retrasoTotalHoras = retrasoTotal,
                        impacto
                    };
                })
                .Where(x => x.impacto > 0)
                .OrderByDescending(x => x.impacto)
                .Take(10)
                .ToList();

            var tareasVencidas = vencidas
                .OrderByDescending(t => ObtenerHorasRetraso(t, ahora))
                .Take(30)
                .Select(t =>
                {
                    var riesgo = CalcularRiesgoTarea(t, ahora);

                    return new
                    {
                        id = t.Id,
                        orden = $"OF {t.OrdenFabricacionId}",
                        cliente = t.OrdenFabricacion?.Cliente?.Nombre ?? "Sin cliente",
                        proyecto = t.OrdenFabricacion?.Proyecto?.Nombre ?? "Sin proyecto",
                        tarea = t.NombreTarea,
                        departamento = NormalizarDepartamento(t.Departamento),
                        usuario = string.IsNullOrWhiteSpace(t.UsuarioAsignado)
                            ? "Sin usuario asignado"
                            : t.UsuarioAsignado,
                        vencio = t.FechaPlaneada,
                        retrasoHoras = Math.Round(ObtenerHorasRetraso(t, ahora), 2),
                        vecesNotificado = t.VecesNotificado,
                        nivelEscalamiento = t.NivelEscalamiento,
                        riesgo,
                        nivelRiesgo = ObtenerNivelRiesgo(riesgo)
                    };
                })
                .ToList();

            var tareasSinUsuario = tareasValidas.Count(t =>
                !EsCompletada(t.Estatus) &&
                string.IsNullOrWhiteSpace(t.UsuarioAsignado));

            var riesgoGlobal = CalcularRiesgoGlobal(
                vencidas.Count,
                tareasSinUsuario,
                cumplimientoGlobal,
                cuellosBotella.Count);

            var response = new
            {
                generado = ahora,
                kpis = new
                {
                    totalTareas = tareasValidas.Count,
                    completadas = completadas.Count,
                    pendientes = tareasValidas.Count(t => !EsCompletada(t.Estatus) && !EsCancelada(t.Estatus)),
                    vencidas = vencidas.Count,
                    tareasSinUsuario,
                    cumplimientoEnTiempo = cumplimientoGlobal,
                    riesgoGlobal,
                    nivelRiesgoGlobal = ObtenerNivelRiesgo(riesgoGlobal)
                },
                porDepartamento,
                cuellosBotella,
                tareasVencidas,
                neurona = new
                {
                    riesgo = riesgoGlobal,
                    nivel = ObtenerNivelRiesgo(riesgoGlobal),
                    diagnostico = ObtenerDiagnosticoGlobal(riesgoGlobal, vencidas.Count, cuellosBotella.Count),
                    recomendacion = ObtenerRecomendacionGlobal(riesgoGlobal)
                }
            };

            return Json(response);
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

        private static bool EsVencida(TareaEjecucion tarea, DateTime ahora)
        {
            return !EsCompletada(tarea.Estatus) &&
                   !EsCancelada(tarea.Estatus) &&
                   tarea.FechaPlaneada < ahora;
        }

        private static double ObtenerHorasProgramadas(TareaEjecucion tarea)
        {
            if (tarea.DuracionProgramadaHoras > 0)
                return tarea.DuracionProgramadaHoras;

            var horas = (tarea.FechaPlaneada - tarea.FechaAsignacion).TotalHours;
            return Math.Max(0, horas);
        }

        private static double ObtenerHorasReales(TareaEjecucion tarea, DateTime ahora)
        {
            var duracionGuardada = tarea.DuracionRealHoras ?? 0d;

            if (duracionGuardada > 0)
                return duracionGuardada;

            if (EsCompletada(tarea.Estatus) && tarea.FechaCompletada.HasValue)
            {
                return Math.Max(0, (tarea.FechaCompletada.Value - tarea.FechaAsignacion).TotalHours);
            }

            if (!EsCompletada(tarea.Estatus))
            {
                return Math.Max(0, (ahora - tarea.FechaAsignacion).TotalHours);
            }

            return 0;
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

            if (!EsCompletada(tarea.Estatus))
            {
                return Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);
            }

            return 0;
        }

        private static double CalcularRiesgoDepartamento(
            int vencidas,
            double retrasoPromedio,
            double cumplimiento,
            int pendientes)
        {
            var riesgo = 0.0;

            riesgo += vencidas * 18;
            riesgo += Math.Min(45, retrasoPromedio * 3);
            riesgo += Math.Max(0, 100 - cumplimiento) * 0.35;
            riesgo += pendientes * 1.5;

            return Math.Round(Math.Min(100, riesgo), 2);
        }

        private static double CalcularRiesgoTarea(TareaEjecucion tarea, DateTime ahora)
        {
            var programado = Math.Max(1, ObtenerHorasProgramadas(tarea));
            var retraso = ObtenerHorasRetraso(tarea, ahora);

            var riesgo = retraso / programado * 100;

            riesgo += tarea.VecesNotificado * 15;
            riesgo += string.IsNullOrWhiteSpace(tarea.UsuarioAsignado) ? 20 : 0;

            if (EsTareaCritica(tarea.NombreTarea))
                riesgo += 18;

            return Math.Round(Math.Min(100, riesgo), 2);
        }

        private static double CalcularRiesgoGlobal(
            int vencidas,
            int tareasSinUsuario,
            double cumplimiento,
            int cuellos)
        {
            var riesgo = 0.0;

            riesgo += vencidas * 15;
            riesgo += tareasSinUsuario * 6;
            riesgo += cuellos * 5;
            riesgo += Math.Max(0, 100 - cumplimiento) * 0.45;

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

        private static string ObtenerDiagnosticoGlobal(double riesgo, int vencidas, int cuellos)
        {
            if (riesgo >= 75)
                return $"Riesgo crítico: hay {vencidas} tareas vencidas y {cuellos} posibles cuellos de botella. Se recomienda escalar de inmediato.";

            if (riesgo >= 50)
                return "Riesgo alto: el flujo empieza a concentrar retrasos. Revisa tareas vencidas y áreas con mayor acumulación.";

            if (riesgo >= 25)
                return "Riesgo medio: existen puntos de atención, pero el flujo aún es controlable.";

            return "Riesgo bajo: el flujo se mantiene estable.";
        }

        private static string ObtenerRecomendacionGlobal(double riesgo)
        {
            if (riesgo >= 75)
                return "Convocar a responsables de área, cerrar tareas críticas y registrar motivos de atraso.";

            if (riesgo >= 50)
                return "Revisar responsables, reasignar tareas y acelerar áreas con mayor retraso.";

            if (riesgo >= 25)
                return "Dar seguimiento preventivo antes de que las tareas se venzan.";

            return "Mantener monitoreo normal.";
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
                   texto.Contains("produccion");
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