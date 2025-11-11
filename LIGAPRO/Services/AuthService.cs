using System.Security.Claims;
using BCrypt.Net; // Importante para el hashing
using LIGAPRO.Data;
using LIGAPRO.Data.LIGAPRO.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace LIGAPRO.Services
{
    public class AuthService
    {
        private readonly AppDbContext _context;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public AuthService(AppDbContext context, IHttpContextAccessor httpContextAccessor)
        {
            _context = context;
            _httpContextAccessor = httpContextAccessor;
        }

        /// <summary>
        /// Valida un usuario y crea su cookie de sesión.
        /// ¡ACTUALIZADO PARA INCLUIR ROLES!
        /// </summary>
        public async Task<bool> LoginAsync(string email, string password)
        {
            try
            {
                // Busca al usuario por su email
                var user = await _context.Users
                    .FirstOrDefaultAsync(u => u.Email == email);

                // Si no existe o no tiene hash, falla
                if (user == null || string.IsNullOrEmpty(user.PasswordHash))
                {
                    // No encontró al usuario con ese email
                    return false;
                }

                // Verifica la contraseña usando BCrypt
                bool isPasswordValid = BCrypt.Net.BCrypt.Verify(password, user.PasswordHash);

                if (!isPasswordValid)
                {
                    // Contraseña incorrecta
                    return false;
                }

                // --- ¡AUTENTICACIÓN EXITOSA! ---
                // Ahora creamos la "identidad" del usuario (Claims)

                var claims = new List<Claim>
                {
                    // ClaimTypes.NameIdentifier es usado internamente para el ID
                    new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                    
                    // ClaimTypes.Email es el correo del usuario
                    new Claim(ClaimTypes.Email, user.Email),
                    
                    // ClaimTypes.Name es lo que se mostrará (ej. "¡Hola, Juan!")
                    new Claim(ClaimTypes.Name, user.DisplayName ?? user.Email),
                    
                    // --- ¡¡¡ESTE ES EL CLAIM DE ROL!!! ---
                    // Esto añade el rol (Admin, Capitan, Usuario) a la cookie
                    new Claim(ClaimTypes.Role, user.Role)
                };

                // Creamos la identidad y el principal
                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                var authProperties = new AuthenticationProperties
                {
                    IsPersistent = true, // Recordar sesión
                    ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7)
                };

                // Obtenemos el HttpContext (¡necesario en Blazor Server!)
                var httpContext = _httpContextAccessor.HttpContext;
                if (httpContext == null)
                {
                    return false; // No se puede iniciar sesión sin HttpContext
                }

                // Iniciamos la sesión (esto crea la cookie)
                await httpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(claimsIdentity),
                    authProperties);

                return true;
            }
            catch (Exception ex)
            {
                // Aquí deberías loggear el error (ex.ToString())
                return false;
            }
        }

        /// <summary>
        /// Registra un nuevo usuario en la base de datos.
        /// </summary>
        public async Task<bool> RegisterAsync(string email, string password, string displayName)
        {
            try
            {
                // 1. Verificar si el email ya existe
                if (await _context.Users.AnyAsync(u => u.Email == email))
                {
                    return false; // Email ya en uso
                }

                // 2. Hashear la contraseña
                // BCrypt genera su propia "salt" y la incluye en el hash
                string passwordHash = BCrypt.Net.BCrypt.HashPassword(password);

                // 3. Crear el nuevo usuario
                var newUser = new User
                {
                    Email = email,
                    DisplayName = displayName,
                    PasswordHash = passwordHash,
                    Role = "Usuario", // Por defecto, todos son "Usuario"
                    DateCreated = DateTime.UtcNow
                };

                // 4. Crear la entrada de login local
                var userLogin = new UserLogin
                {
                    User = newUser, // Asocia al usuario recién creado
                    LoginProvider = "Local", // Indica que es un login con email/pass
                    ProviderKey = email // Usamos el email como clave
                };

                // 5. Guardar en la base de datos
                _context.Users.Add(newUser);
                _context.UserLogins.Add(userLogin);
                await _context.SaveChangesAsync();

                return true;
            }
            catch (Exception ex)
            {
                // Loggear el error
                return false;
            }
        }

        /// <summary>
        /// Cierra la sesión del usuario actual (borra la cookie).
        /// </summary>
        public async Task LogoutAsync()
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext != null)
            {
                await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }

        // --- MÉTODOS PARA EL ADMIN PANEL ---

        /// <summary>
        /// Obtiene una lista de todos los usuarios (para el AdminPanel).
        /// </summary>
        public async Task<List<User>> GetAllUsersAsync()
        {
            // Solo trae los usuarios, no sus UserLogins (no los necesitamos)
            return await _context.Users
                .AsNoTracking() // Mejora el rendimiento, no vamos a modificar
                .OrderBy(u => u.Email)
                .ToListAsync();
        }

        /// <summary>
        /// Actualiza el rol de un usuario específico (para el AdminPanel).
        /// </summary>
        public async Task<bool> UpdateUserRoleAsync(int userId, string newRole)
        {
            // Validación simple de roles
            if (newRole != "Usuario" && newRole != "Capitan")
            {
                return false; // Rol no válido
            }

            try
            {
                var user = await _context.Users.FindAsync(userId);
                if (user == null)
                {
                    return false; // Usuario no encontrado
                }

                // ¡IMPORTANTE! Prohibimos cambiar el rol de un Admin.
                if (user.Role == "Admin")
                {
                    return false; // No se puede degradar a un Admin desde el panel
                }

                // Actualiza el rol y guarda
                user.Role = newRole;
                await _context.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                // Loggear error
                return false;
            }
        }
    }
}