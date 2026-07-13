namespace NS_ERP.Services
{
    public class EmailOptions
    {
        public bool Enabled { get; set; } = false;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string FromEmail { get; set; } = string.Empty;
        public string FromName { get; set; } = "NS Group ERP";
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        public bool ModoPrueba { get; set; } = true;
        public string CorreoPrueba { get; set; } = string.Empty;
    }

    public class AlertasOptions
    {
        public bool Enabled { get; set; } = true;

        public int IntervaloRevisionMinutos { get; set; } = 15;
        public int RepetirCorreoCadaHoras { get; set; } = 2;
        public int EscalarDespuesDeNotificaciones { get; set; } = 2;

        public string CorreosEscalamientoGlobal { get; set; } = string.Empty;

        public bool NotificarTareasLiberadas { get; set; } = true;
        public bool NotificarTareasVencidas { get; set; } = true;

        public int MaximoTareasPorRevision { get; set; } = 80;

        public double RiesgoMedioDesdePorcentaje { get; set; } = 60;
        public double RiesgoAltoDesdePorcentaje { get; set; } = 100;
        public double RiesgoCriticoDesdePorcentaje { get; set; } = 200;
    }
}