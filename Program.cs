using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Services;

var builder = WebApplication.CreateBuilder(args);

// Habilitamos Controladores y Vistas
builder.Services.AddControllersWithViews();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.Configure<AlertasOptions>(builder.Configuration.GetSection("Alertas"));
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<INeuronaOperativaService, NeuronaOperativaService>();
builder.Services.AddHostedService<MonitorTareasVencidasService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;

    // DbSeeder ya está blindado: si SQL no está disponible,
    // no tumba la aplicación completa al arrancar.
    DbSeeder.Initialize(services);
}

app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

app.MapControllers();

// Mapeo unificado para TODO (Vistas MVC y Endpoints API)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();