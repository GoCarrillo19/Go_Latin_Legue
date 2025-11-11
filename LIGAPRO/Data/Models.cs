namespace LIGAPRO.Data
{
    using System.ComponentModel.DataAnnotations;
    using System.ComponentModel.DataAnnotations.Schema;
    using global::LIGAPRO.Data.LIGAPRO.Data;

    namespace LIGAPRO.Data
    {
        // Mapea a tu tabla 'Users'
        [Table("Users")]
        public class User
        {
            [Key]
            public int Id { get; set; }
            public string Email { get; set; }
            public string? DisplayName { get; set; }
            public string? ProfileImageUrl { get; set; }
            public string? PasswordHash { get; set; }
            // Nota: Ignoramos PasswordSalt, ya que BCrypt lo incluye en el hash.
            public DateTime DateCreated { get; set; } = DateTime.UtcNow;
            [Required]
            [StringLength(50)]
            public string Role { get; set; } = "Usuario";
            public ICollection<UserLogin> UserLogins { get; set; } = new List<UserLogin>();

            public ICollection<Tournament> CreatedTournaments { get; set; }
        }

        // Mapea a tu tabla 'UserLogins'
        [Table("UserLogins")]
        public class UserLogin
        {
            [Key]
            public int Id { get; set; }
            public int UserId { get; set; }
            public string LoginProvider { get; set; } // Ej: "Local", "Google", "Twitch"
            public string ProviderKey { get; set; } // Ej: el email o un ID

            [ForeignKey("UserId")]
            public User User { get; set; }
        }
    }
    [Table("Tournaments")]
    public class Tournament
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [StringLength(200)]
        public string Name { get; set; }

        [Required]
        [StringLength(50)]
        public string TournamentType { get; set; }

        [Required]
        [StringLength(50)]
        public string CurrentStage { get; set; }

        public DateTime DateCreated { get; set; } = DateTime.UtcNow;

        // Relación con el Usuario creador
        public int CreatorUserId { get; set; }
        [ForeignKey("CreatorUserId")]
        public User CreatorUser { get; set; }

        // Relación con sus equipos y partidos
        public ICollection<Team> Teams { get; set; } = new List<Team>();
        public ICollection<Match> Matches { get; set; } = new List<Match>();

    }

    [Table("Teams")]
    public class Team
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string Name { get; set; }

        [StringLength(50)]
        public string? GroupName { get; set; }

        // Relación con el Torneo
        public int TournamentId { get; set; }
        [ForeignKey("TournamentId")]
        public Tournament Tournament { get; set; }
    }

    [Table("Matches")]
    public class Match
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [StringLength(50)]
        public string Phase { get; set; }

        public int? ScoreA { get; set; }
        public int? ScoreB { get; set; }
        public bool IsComplete { get; set; } = false;

        // Relación con el Torneo
        public int TournamentId { get; set; }
        [ForeignKey("TournamentId")]
        public Tournament Tournament { get; set; }

        // Relación con los Equipos
        public int TeamA_Id { get; set; }
        [ForeignKey("TeamA_Id")]
        public Team TeamA { get; set; }

        public int TeamB_Id { get; set; }
        [ForeignKey("TeamB_Id")]
        public Team TeamB { get; set; }
    }
}