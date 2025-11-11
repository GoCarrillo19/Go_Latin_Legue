using LIGAPRO.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LIGAPRO.Services
{
    /// <summary>
    /// Clase DTO (Data Transfer Object) para pasar información
    /// desde la página de Blazor al servicio para crear un torneo.
    /// </summary>
    public class TournamentCreationModel
    {
        public string TournamentName { get; set; } = string.Empty;
        public string TournamentType { get; set; } = "Grupos";
        public List<string> TeamNames { get; set; } = new List<string>();
    }


    public class TournamentService
    {
        private readonly AppDbContext _context;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private static Random rng = new Random();

        public TournamentService(AppDbContext context, IHttpContextAccessor httpContextAccessor)
        {
            _context = context;
            _httpContextAccessor = httpContextAccessor;
        }

        /// <summary>
        /// Obtiene el ID del usuario actualmente autenticado.
        /// Lanza una excepción si el usuario no se encuentra.
        /// </summary>
        private int GetCurrentUserId()
        {
            var userIdClaim = _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim != null && int.TryParse(userIdClaim.Value, out int userId))
            {
                return userId;
            }
            // Esto no debería pasar si el usuario está autorizado, pero es un fallback.
            throw new UnauthorizedAccessException("No se pudo encontrar el ID del usuario. El usuario debe estar autenticado.");
        }

        /// <summary>
        /// Crea un nuevo torneo, sus equipos y sus partidos iniciales en la base de datos.
        /// </summary>
        /// <returns>Un tuple con éxito, mensaje de error (si falla), y el ID del torneo creado.</returns>
        public async Task<(bool Success, string ErrorMessage, int? TournamentId)> CreateTournamentAsync(TournamentCreationModel model)
        {
            int userId;
            try
            {
                userId = GetCurrentUserId();
            }
            catch (UnauthorizedAccessException ex)
            {
                return (false, ex.Message, null);
            }

            // 1. Validar la lógica del torneo
            var (isValid, validationError) = ValidateTournamentCreation(model);
            if (!isValid)
            {
                return (false, validationError, null);
            }

            // 2. Barajar equipos ANTES de crear el torneo para saber la fase inicial
            var shuffledTeamNames = new List<string>(model.TeamNames);
            ShuffleList(shuffledTeamNames);

            // --- ¡¡¡INICIO DE LA CORRECCIÓN!!! ---

            // 3. Determinar la fase inicial (¡ESTO ES NUEVO!)
            string initialStage;
            if (model.TournamentType == "Grupos")
            {
                initialStage = "Groups";
            }
            else
            {
                initialStage = GetKnockoutPhase(shuffledTeamNames.Count);
            }

            // 4. Crear el Torneo principal
            var newTournament = new Tournament
            {
                Name = model.TournamentName,
                TournamentType = model.TournamentType,
                // ¡CORREGIDO! Usar la fase inicial en lugar de "Knockout" o "Groups"
                CurrentStage = initialStage,
                CreatorUserId = userId,
                DateCreated = DateTime.UtcNow
            };

            // --- ¡¡¡FIN DE LA CORRECCIÓN!!! ---


            // 5. Crear los Equipos (en memoria primero)
            var dbTeams = new List<Team>();
            foreach (var teamName in shuffledTeamNames)
            {
                // Asignamos el objeto Torneo; EF Core sabrá que debe vincularlo.
                dbTeams.Add(new Team { Name = teamName, Tournament = newTournament });
            }

            // 6. Generar los Partidos (en memoria primero)
            var dbMatches = new List<Match>();
            if (model.TournamentType == "Grupos")
            {
                GenerateGroupStage(newTournament, dbTeams, dbMatches);
            }
            else
            {
                // Usamos la 'initialStage' que ya calculamos
                GenerateKnockoutRound(newTournament, dbTeams, dbMatches, initialStage);
            }

            // 7. Guardar todo en la base de datos en una transacción
            // Una transacción asegura que si algo falla (ej. al guardar partidos),
            // todo se revierte (no se crea el torneo ni los equipos).
            using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                try
                {
                    // Guardar Torneo (esto le dará un ID)
                    _context.Tournaments.Add(newTournament);
                    await _context.SaveChangesAsync();

                    // Guardar Equipos (esto les dará sus IDs)
                    _context.Teams.AddRange(dbTeams);
                    await _context.SaveChangesAsync();

                    // Asignar los IDs de equipo (TeamA_Id, TeamB_Id) a los partidos
                    foreach (var match in dbMatches)
                    {
                        // Encontrar los IDs de los equipos que ya están en la base de datos
                        match.TeamA_Id = dbTeams.First(t => t.Name == match.TeamA.Name).Id;
                        match.TeamB_Id = dbTeams.First(t => t.Name == match.TeamB.Name).Id;

                        // Quitar la referencia de navegación; ya tenemos los IDs
                        // Esto evita que EF intente re-crear los equipos.
                        match.TeamA = null;
                        match.TeamB = null;
                    }
                    _context.Matches.AddRange(dbMatches);
                    await _context.SaveChangesAsync();

                    // Si todo salió bien, confirmar la transacción
                    await transaction.CommitAsync();
                    return (true, string.Empty, newTournament.Id);
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    // Aquí deberías loggear el error (ex.ToString())
                    return (false, "Error al guardar en la base de datos: " + ex.Message, null);
                }
            }
        }

        // --- ¡¡¡NUEVOS MÉTODOS DE LECTURA!!! ---

        /// <summary>
        /// Obtiene un torneo por su ID, incluyendo sus equipos y partidos.
        /// </summary>
        public async Task<Tournament?> GetTournamentDetailsAsync(int tournamentId)
        {
            return await _context.Tournaments
                .Include(t => t.Teams) // Carga los equipos del torneo
                .Include(t => t.Matches)
                    .ThenInclude(m => m.TeamA) // Carga el Equipo A de cada partido
                .Include(t => t.Matches)
                    .ThenInclude(m => m.TeamB) // Carga el Equipo B de cada partido
                .AsNoTracking() // Mejora el rendimiento, solo es para mostrar
                .FirstOrDefaultAsync(t => t.Id == tournamentId);
        }

        /// <summary>
        /// Obtiene una lista de todos los torneos creados por el usuario actual.
        /// </summary>
        public async Task<List<Tournament>> GetMyTournamentsAsync()
        {
            try
            {
                var userId = GetCurrentUserId();
                return await _context.Tournaments
                    .Where(t => t.CreatorUserId == userId)
                    .OrderByDescending(t => t.DateCreated)
                    .AsNoTracking()
                    .ToListAsync();
            }
            catch (Exception ex)
            {
                return new List<Tournament>(); // Devuelve lista vacía si hay error
            }
        }

        // --- MÉTODOS DE ACTUALIZACIÓN ---

        /// <summary>
        /// Guarda el resultado de un partido en la base de datos.
        /// </summary>
        public async Task<(bool Success, string ErrorMessage)> UpdateMatchScoreAsync(int matchId, int? scoreA, int? scoreB)
        {
            try
            {
                // ATENCIÓN: No usamos FindAsync porque queremos RASTREAR la entidad
                var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
                if (match == null)
                {
                    return (false, "Partido no encontrado.");
                }

                match.ScoreA = scoreA;
                match.ScoreB = scoreB;
                // Marcar como completo si ambos scores están presentes
                match.IsComplete = scoreA.HasValue && scoreB.HasValue;

                await _context.SaveChangesAsync();
                return (true, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, "Error al guardar el resultado: " + ex.Message);
            }
        }

        /// <summary>
        /// (ACTUALIZADO) Genera la siguiente ronda de eliminatorias.
        /// </summary>
        public async Task<(bool Success, string ErrorMessage)> GenerateNextKnockoutRoundAsync(int tournamentId)
        {
            // 1. Encontrar el torneo y sus datos.
            var tournament = await _context.Tournaments
                .Include(t => t.Matches)
                .Include(t => t.Teams)
                .FirstOrDefaultAsync(t => t.Id == tournamentId);

            if (tournament == null) return (false, "Torneo no encontrado.");

            // 2. Encontrar todos los partidos de la fase actual
            var currentRoundMatches = tournament.Matches
                .Where(m => m.Phase == tournament.CurrentStage)
                .ToList();

            // 3. Verificar que TODOS estén completos y no tengan empates
            if (currentRoundMatches.Any(m => !m.IsComplete))
            {
                return (false, "No se puede avanzar hasta que todos los partidos de esta ronda estén completos.");
            }
            if (currentRoundMatches.Any(m => m.ScoreA == m.ScoreB))
            {
                return (false, "No se puede avanzar. Hay empates en una ronda de eliminación.");
            }

            // 4. Identificar a los ganadores (IDs de equipo)
            var winnerTeamIds = new List<int>();
            foreach (var match in currentRoundMatches)
            {
                winnerTeamIds.Add((match.ScoreA > match.ScoreB) ? match.TeamA_Id : match.TeamB_Id);
            }

            if (winnerTeamIds.Count < 2)
            {
                // Es la final, el torneo ha terminado
                tournament.CurrentStage = "Finished";
                await _context.SaveChangesAsync();
                return (true, "¡Torneo finalizado!");
            }

            // 5. Cargar los objetos Team de los ganadores
            var winningTeams = tournament.Teams.Where(t => winnerTeamIds.Contains(t.Id)).ToList();
            ShuffleList(winningTeams); // ¡Re-sorteo aleatorio!

            // 6. Crear la nueva lista de Match
            var nextRoundMatches = new List<Match>();
            string nextPhase = GetKnockoutPhase(winningTeams.Count);
            GenerateKnockoutRound(tournament, winningTeams, nextRoundMatches, nextPhase);

            // 7. Actualizar el estado del torneo
            tournament.CurrentStage = nextPhase;

            using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                try
                {
                    // 8. Guardar los nuevos partidos y el torneo actualizado
                    _context.Matches.AddRange(nextRoundMatches);
                    _context.Update(tournament); // Asegura que el CurrentStage se actualice

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return (true, string.Empty);
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    return (false, "Error al guardar la nueva ronda: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// (ACTUALIZADO) Inicia la fase de eliminatorias desde los grupos.
        /// </summary>
        public async Task<(bool Success, string ErrorMessage)> StartKnockoutStageAsync(int tournamentId)
        {
            var tournament = await _context.Tournaments
                .Include(t => t.Matches)
                .Include(t => t.Teams)
                .FirstOrDefaultAsync(t => t.Id == tournamentId);

            if (tournament == null) return (false, "Torneo no encontrado.");
            if (tournament.CurrentStage != "Groups") return (false, "El torneo no está en fase de grupos.");

            // ¡¡¡CORRECCIÓN!!! Cambiamos m.GroupName por m.Phase
            var groupMatches = tournament.Matches.Where(m => m.Phase.StartsWith("Grupo")).ToList();
            if (groupMatches.Any(m => !m.IsComplete))
            {
                return (false, "Aún faltan partidos de grupo por jugar.");
            }

            // Calcular tablas de posiciones (lógica en memoria)
            var groupStandings = new Dictionary<string, List<Standing>>();
            var groups = tournament.Teams.Where(t => t.GroupName != null).GroupBy(t => t.GroupName);

            foreach (var group in groups)
            {
                var groupName = group.Key;
                groupStandings[groupName] = group.Select(t => new Standing { TeamId = t.Id, TeamName = t.Name }).ToList();

                var matchesInGroup = groupMatches.Where(m => m.Phase == groupName);
                UpdateStandings(groupStandings[groupName], matchesInGroup);
            }

            // Obtener los equipos que avanzan (2 por grupo)
            var advancingTeams = new List<Team>();
            foreach (var (groupName, standings) in groupStandings)
            {
                var topTeams = standings.OrderByDescending(s => s.Pts)
                                     .ThenByDescending(s => s.DG)
                                     .ThenByDescending(s => s.GF)
                                     .Take(2) // Avanzan los 2 mejores
                                     .Select(s => tournament.Teams.First(t => t.Id == s.TeamId));
                advancingTeams.AddRange(topTeams);
            }

            // Generar la primera ronda de eliminatorias
            ShuffleList(advancingTeams);
            string nextPhase = GetKnockoutPhase(advancingTeams.Count);
            var knockoutMatches = new List<Match>();
            GenerateKnockoutRound(tournament, advancingTeams, knockoutMatches, nextPhase);

            tournament.CurrentStage = nextPhase;

            // Guardar en DB
            using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                try
                {
                    _context.Matches.AddRange(knockoutMatches);
                    _context.Update(tournament);
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return (true, string.Empty);
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    return (false, "Error al generar eliminatorias: " + ex.Message);
                }
            }
        }


        // --- Lógica de generación de partidos (movida de CrearTorneo.razor) ---

        private void GenerateGroupStage(Tournament tournament, List<Team> teams, List<Match> outMatches)
        {
            int groupCount = teams.Count / 4;
            for (int i = 0; i < groupCount; i++)
            {
                string groupName = $"Grupo {(char)('A' + i)}";
                var groupTeams = teams.Skip(i * 4).Take(4).ToList();

                foreach (var team in groupTeams)
                {
                    team.GroupName = groupName; // Asignar grupo al equipo
                }

                // Generar partidos Round Robin para este grupo
                for (int j = 0; j < groupTeams.Count; j++)
                {
                    for (int k = j + 1; k < groupTeams.Count; k++)
                    {
                        outMatches.Add(new Match
                        {
                            Tournament = tournament,
                            TeamA = groupTeams[j], // Referencia temporal para obtener el ID luego
                            TeamB = groupTeams[k], // Referencia temporal
                            Phase = groupName,
                            IsComplete = false
                        });
                    }
                }
            }
        }

        private void GenerateKnockoutRound(Tournament tournament, List<Team> teams, List<Match> outMatches, string phase)
        {
            // El re-sorteo ya se hizo en el método que llama a este
            for (int i = 0; i < teams.Count; i += 2)
            {
                outMatches.Add(new Match
                {
                    Tournament = tournament,
                    TeamA = teams[i], // Referencia temporal
                    TeamB = teams[i + 1], // Referencia temporal
                    Phase = phase,
                    IsComplete = false
                });
            }
        }

        /// <summary>
        /// Valida las reglas de negocio para la creación de un torneo.
        /// </summary>
        private (bool Success, string ErrorMessage) ValidateTournamentCreation(TournamentCreationModel model)
        {
            if (string.IsNullOrWhiteSpace(model.TournamentName))
            {
                return (false, "El nombre del torneo es obligatorio.");
            }

            // Limpiar y contar equipos únicos
            var distinctTeams = model.TeamNames
                .Select(name => name.Trim())
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (model.TournamentType == "Grupos")
            {
                if (distinctTeams.Count < 4 || distinctTeams.Count % 4 != 0)
                {
                    return (false, "Para Fase de Grupos, el número de equipos debe ser un múltiplo de 4 (4, 8, 12...).");
                }
            }
            else // Eliminación Directa
            {
                // (n & (n - 1)) == 0 es un truco para verificar si un número es potencia de 2
                if (distinctTeams.Count < 4 || (distinctTeams.Count & (distinctTeams.Count - 1)) != 0)
                {
                    return (false, "Para Eliminación Directa, el número de equipos debe ser una potencia de 2 (4, 8, 16...).");
                }
            }

            // Re-asignar los nombres limpios y únicos al modelo
            model.TeamNames = distinctTeams;
            return (true, string.Empty);
        }

        /// <summary>
        /// Baraja una lista genérica en el sitio.
        /// </summary>
        private void ShuffleList<T>(List<T> list)
        {
            int n = list.Count;
            while (n > 1)
            {
                n--;
                int k = rng.Next(n + 1);
                (list[k], list[n]) = (list[n], list[k]);
            }
        }

        private string GetKnockoutPhase(int teamCount)
        {
            return teamCount switch
            {
                2 => "Final",
                4 => "Semifinales",
                8 => "Cuartos de Final",
                16 => "Octavos de Final",
                32 => "Dieciseisavos de Final",
                _ => $"Ronda de {teamCount}"
            };
        }

        // --- Clases de ayuda para calcular tablas de posiciones ---
        private class Standing
        {
            public int TeamId { get; set; }
            public string TeamName { get; set; } = string.Empty;
            public int Pts { get; set; } = 0; public int PJ { get; set; } = 0;
            public int G { get; set; } = 0; public int E { get; set; } = 0; public int P { get; set; } = 0;
            public int GF { get; set; } = 0; public int GC { get; set; } = 0;
            public int DG => GF - GC;
        }

        private void UpdateStandings(List<Standing> standings, IEnumerable<Match> matches)
        {
            // 1. Resetear
            foreach (var s in standings)
            {
                s.PJ = 0; s.G = 0; s.E = 0; s.P = 0; s.GF = 0; s.GC = 0; s.Pts = 0;
            }

            // 2. Recalcular
            foreach (var match in matches)
            {
                // ¡IMPORTANTE! Esta lógica se usa en memoria ANTES de que los partidos
                // tengan TeamA_Id y TeamB_Id, por eso usamos TeamA.Name
                var standingA = standings.First(s => s.TeamName == match.TeamA.Name);
                var standingB = standings.First(s => s.TeamName == match.TeamB.Name);
                int scoreA = match.ScoreA.Value;
                int scoreB = match.ScoreB.Value;

                standingA.PJ++; standingB.PJ++;
                standingA.GF += scoreA; standingB.GF += scoreB;
                standingA.GC += scoreB; standingB.GC += scoreA;

                if (scoreA > scoreB) { standingA.G++; standingA.Pts += 3; standingB.P++; }
                else if (scoreB > scoreA) { standingB.G++; standingB.Pts += 3; standingA.P++; }
                else { standingA.E++; standingB.E++; standingA.Pts += 1; standingB.Pts += 1; }
            }
        }
    }
}