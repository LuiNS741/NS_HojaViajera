using NS_ERP.Models;

namespace NS_ERP.Services
{
    public class ResultadoNeuronaOperativa
    {
        public double PuntajeRiesgo { get; set; }
        public string NivelRiesgo { get; set; } = "Bajo";
        public string Color { get; set; } = "#16a34a";
        public string Icono { get; set; } = "✅";
        public string Diagnostico { get; set; } = string.Empty;
        public string Recomendacion { get; set; } = string.Empty;
        public int NivelMolestia { get; set; }
        public bool DebeEscalar { get; set; }
        public bool EsCuelloBotellaPotencial { get; set; }
    }

    public interface INeuronaOperativaService
    {
        ResultadoNeuronaOperativa EvaluarTarea(
            TareaEjecucion tarea,
            DateTime ahora,
            AlertasOptions opciones);
    }

    public class NeuronaOperativaService : INeuronaOperativaService
    {
        private static readonly string[] PalabrasCriticas =
        {
            "factura",
            "pago",
            "anticipo",
            "oc",
            "stock",
            "embarque",
            "flete",
            "entrega",
            "recepción",
            "recepcion",
            "producción",
            "produccion",
            "orden"
        };

        public ResultadoNeuronaOperativa EvaluarTarea(
            TareaEjecucion tarea,
            DateTime ahora,
            AlertasOptions opciones)
        {
            var horasProgramadas = tarea.DuracionProgramadaHoras > 0
                ? tarea.DuracionProgramadaHoras
                : Math.Max(1, (tarea.FechaPlaneada - tarea.FechaAsignacion).TotalHours);

            if (horasProgramadas <= 0)
                horasProgramadas = 1;

            var horasRetraso = tarea.FechaPlaneada < ahora
                ? Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours)
                : 0;

            var porcentajeRetraso = horasRetraso / horasProgramadas * 100.0;

            var puntaje = porcentajeRetraso;

            if (tarea.VecesNotificado >= 1)
                puntaje += tarea.VecesNotificado * 20;

            if (string.IsNullOrWhiteSpace(tarea.UsuarioAsignado))
                puntaje += 25;

            if (EsTareaCritica(tarea))
                puntaje += 20;

            if (EsDepartamentoCritico(tarea.Departamento))
                puntaje += 10;

            var resultado = new ResultadoNeuronaOperativa
            {
                PuntajeRiesgo = Math.Round(puntaje, 2),
                NivelMolestia = CalcularNivelMolestia(puntaje, tarea.VecesNotificado),
                DebeEscalar = tarea.VecesNotificado + 1 >= opciones.EscalarDespuesDeNotificaciones,
                EsCuelloBotellaPotencial = porcentajeRetraso >= opciones.RiesgoAltoDesdePorcentaje || tarea.VecesNotificado >= 2
            };

            if (puntaje >= opciones.RiesgoCriticoDesdePorcentaje)
            {
                resultado.NivelRiesgo = "Crítico";
                resultado.Color = "#7f1d1d";
                resultado.Icono = "🚨";
                resultado.Diagnostico = "La tarea está en riesgo crítico y ya puede afectar la promesa de entrega.";
                resultado.Recomendacion = "Escalar inmediatamente, pedir compromiso de cierre y registrar motivo de retraso.";
            }
            else if (puntaje >= opciones.RiesgoAltoDesdePorcentaje)
            {
                resultado.NivelRiesgo = "Alto";
                resultado.Color = "#dc2626";
                resultado.Icono = "🔥";
                resultado.Diagnostico = "La tarea ya superó el tiempo esperado o acumula señales de atraso.";
                resultado.Recomendacion = "Solicitar respuesta del responsable y copiar al jefe del área si no se atiende.";
            }
            else if (puntaje >= opciones.RiesgoMedioDesdePorcentaje)
            {
                resultado.NivelRiesgo = "Medio";
                resultado.Color = "#f59e0b";
                resultado.Icono = "⚠️";
                resultado.Diagnostico = "La tarea empieza a presionar el flujo.";
                resultado.Recomendacion = "Notificar al responsable y pedir avance antes de escalar.";
            }
            else
            {
                resultado.NivelRiesgo = "Bajo";
                resultado.Color = "#16a34a";
                resultado.Icono = "✅";
                resultado.Diagnostico = "La tarea se mantiene dentro de un rango manejable.";
                resultado.Recomendacion = "Mantener seguimiento normal.";
            }

            return resultado;
        }

        private static int CalcularNivelMolestia(double puntaje, int vecesNotificado)
        {
            if (puntaje >= 200 || vecesNotificado >= 4)
                return 5;

            if (puntaje >= 130 || vecesNotificado >= 3)
                return 4;

            if (puntaje >= 90 || vecesNotificado >= 2)
                return 3;

            if (puntaje >= 50 || vecesNotificado >= 1)
                return 2;

            return 1;
        }

        private static bool EsTareaCritica(TareaEjecucion tarea)
        {
            var texto = $"{tarea.NombreTarea} {tarea.Fase}".ToLowerInvariant();

            return PalabrasCriticas.Any(palabra =>
                texto.Contains(palabra, StringComparison.OrdinalIgnoreCase));
        }

        private static bool EsDepartamentoCritico(string? departamento)
        {
            if (string.IsNullOrWhiteSpace(departamento))
                return false;

            var depto = departamento.Trim().ToUpperInvariant();

            return depto.Contains("COMPRAS") ||
                   depto.Contains("ALMAC") ||
                   depto.Contains("TESOR") ||
                   depto.Contains("CONTROL") ||
                   depto.Contains("LOG");
        }
    }
}