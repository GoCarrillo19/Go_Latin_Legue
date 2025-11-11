using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using LIGAPRO.Data;
using LIGAPRO.Services;
using Microsoft.AspNetCore.Mvc; // Necesario para HttpContext

var builder = WebApplication.CreateBuilder(args);

// 1. Añadir Connection String y DbContext
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString));

// 2. Añadir servicios de Blazor
builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

// 3. Añadir IHttpContextAccessor (necesario para manejar cookies desde un servicio)
builder.Services.AddHttpContextAccessor();

// 4. Registrar tus servicios
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<TournamentService>(); // <-- El nuevo servicio de torneos

// 5. Configurar la autenticación por Cookies
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "LIGAPRO.Auth";
        options.LoginPath = "/"; // Tu página de login es la raíz
        options.LogoutPath = "/logout";
        options.ExpireTimeSpan = TimeSpan.FromDays(1);
        options.SlidingExpiration = true; // Renueva la cookie si se usa
    });

// 6. Habilitar Autorización (para Roles)
builder.Services.AddAuthorization();

var app = builder.Build();

// Configuración del pipeline de middleware
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

// 7. Habilitar Autenticación y Autorización
app.UseAuthentication();
app.UseAuthorization();

// --- Endpoints Personalizados ---

// Endpoint para desloguearse
app.MapGet("/logout", async (HttpContext context, AuthService authService) =>
{
    await authService.LogoutAsync();
    return Results.Redirect("/");
});

// Endpoint para loguearse (Versión que lee el formulario manualmente)
app.MapPost("/login", async (HttpContext httpContext, AuthService authService) =>
{
    // Esta es la solución al error "IFormCollection"
    var form = await httpContext.Request.ReadFormAsync();
    string email = form["Email"];
    string password = form["Password"];

    if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
    {
        // Redirige de vuelta al login con un parámetro de error
        return Results.Redirect("/?error=true");
    }

    var success = await authService.LoginAsync(email, password);

    if (success)
    {
        // Éxito, redirige al dashboard
        return Results.Redirect("/mis-torneos");
    }
    else
    {
        // Falla, redirige de vuelta al login con error
        return Results.Redirect("/?error=true");
    }
});

// --- Endpoints de Blazor ---

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();