using System.Data;
using ChatbotMedico.DTOs.PersonalAdministrativo;
using ChatbotMedico.Repository.Interfaces;
using Microsoft.Data.SqlClient;

namespace ChatbotMedico.Repository;

public sealed class SqlServerPersonalAdministrativoRepository : IPersonalAdministrativoRepository
{
    private const string PersonalAdministrativoTable = "dbo.PersonalAdministrativo";
    private const string MedicoPersonalAdministrativoTable = "dbo.MedicoPersonalAdministrativo";

    private readonly string _connectionString;
    private readonly ILogger<SqlServerPersonalAdministrativoRepository> _logger;

    public SqlServerPersonalAdministrativoRepository(IConfiguration configuration, ILogger<SqlServerPersonalAdministrativoRepository> logger)
    {
        _logger = logger;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
                            ?? throw new InvalidOperationException("Falta ConnectionStrings:DefaultConnection");
    }

    public async Task<PersonalAdministrativoDto?> GetSingleAsync(CancellationToken ct)
    {
        try
        {
            await using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync(ct);

            string sql = $@"
SELECT TOP (1)
    Id,
    Nombre,
    DescripcionHorario,
    DescripcionTelefonosAtencion
FROM {PersonalAdministrativoTable}
ORDER BY Id ASC;";

            await using var cmd = new SqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, ct);

            if (!await reader.ReadAsync(ct))
                return null;

            int id = reader.IsDBNull(reader.GetOrdinal("Id")) ? 0 : reader.GetInt32(reader.GetOrdinal("Id"));

            string nombre = reader.IsDBNull(reader.GetOrdinal("Nombre"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("Nombre"));

            string descripcionHorario = reader.IsDBNull(reader.GetOrdinal("DescripcionHorario"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("DescripcionHorario"));

            string descripcionTelefonosAtencion = reader.IsDBNull(reader.GetOrdinal("DescripcionTelefonosAtencion"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("DescripcionTelefonosAtencion"));

            // Segunda consulta: tabla puente (M:N)
            var medicoIds = new List<int>();

            await reader.CloseAsync();

            string sqlMedicos = $@"
SELECT MedicoId
FROM {MedicoPersonalAdministrativoTable}
WHERE PersonalAdministrativoId = @id
ORDER BY MedicoId ASC;";

            await using var cmdMedicos = new SqlCommand(sqlMedicos, conn);
            cmdMedicos.Parameters.AddWithValue("@id", id);

            await using var readerMedicos = await cmdMedicos.ExecuteReaderAsync(ct);
            while (await readerMedicos.ReadAsync(ct))
            {
                int medicoId = readerMedicos.IsDBNull(readerMedicos.GetOrdinal("MedicoId"))
                    ? 0
                    : readerMedicos.GetInt32(readerMedicos.GetOrdinal("MedicoId"));

                if (medicoId != 0)
                    medicoIds.Add(medicoId);
            }

            return new PersonalAdministrativoDto
            {
                Id = id,
                Nombre = nombre ?? string.Empty,
                DescripcionHorario = descripcionHorario ?? string.Empty,
                DescripcionTelefonosAtencion = descripcionTelefonosAtencion ?? string.Empty,
                MedicoIds = medicoIds
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SQL: no se pudo leer personalAdministrativo");
            throw;
        }
    }
}
