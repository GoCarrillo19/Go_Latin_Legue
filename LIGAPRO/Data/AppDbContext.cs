using LIGAPRO.Data.LIGAPRO.Data;
using Microsoft.EntityFrameworkCore;

namespace LIGAPRO.Data 
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<User> Users { get; set; }
        public DbSet<UserLogin> UserLogins { get; set; }
        public DbSet<Tournament> Tournaments { get; set; }
        public DbSet<Team> Teams { get; set; }
        public DbSet<Match> Matches { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder); // Siempre llama al base primero

            // Configuración para la relación de User con Tournament
            modelBuilder.Entity<Tournament>()
                .HasOne(t => t.CreatorUser)
                .WithMany(u => u.CreatedTournaments)
                .HasForeignKey(t => t.CreatorUserId)
                .OnDelete(DeleteBehavior.Restrict); // Evita borrar un usuario si tiene torneos

            // Configuración para las relaciones de Match con Team
            // Es necesario para evitar errores de "múltiples rutas en cascada"
            modelBuilder.Entity<Match>()
                .HasOne(m => m.TeamA)
                .WithMany() // Un equipo puede tener muchos partidos como "TeamA"
                .HasForeignKey(m => m.TeamA_Id)
                .OnDelete(DeleteBehavior.Restrict); // No borrar equipo si está en un partido

            modelBuilder.Entity<Match>()
                .HasOne(m => m.TeamB)
                .WithMany() // Un equipo puede tener muchos partidos como "TeamB"
                .HasForeignKey(m => m.TeamB_Id)
                .OnDelete(DeleteBehavior.Restrict); // No borrar equipo si está en un partido

            // Configuración para la relación de Match con Tournament
            modelBuilder.Entity<Match>()
                .HasOne(m => m.Tournament)
                .WithMany(t => t.Matches)
                .HasForeignKey(m => m.TournamentId)
                .OnDelete(DeleteBehavior.NoAction); // Evitamos problemas de cascada
        }
    }
}