// Spec: C:\Users\pc\source\repos\ChatbotMedico\specs\faq_catalogo_centralizado\tasks\003-modelo-medicos-crear-tabla-dto-repositorio.md
using System.Data;
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.Repository.Interfaces;
using Microsoft.Data.SqlClient;

namespace ChatbotMedico.Repository;

public sealed class SqlServerMedicosRepository : IMedicosRepository
{
    private const string MedicosTable = "dbo.Medicos";

    private readonly string _connectionString;
    private readonly ILogger<SqlServerMedicosRepository> _logger;

    public SqlServerMedicosRepository(IConfiguration configuration, ILogger<SqlServerMedicosRepository> logger)
    {
        _logger = logger;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
                            ?? throw new InvalidOperationException("Falta ConnectionStrings:DefaultConnection");
    }

    public async Task<MedicoDto?> GetSingleAsync(CancellationToken ct)
    {
        try
        {
            await using var conn = new SqlConnection(_connectionString);
            await conn.OpenAsync(ct);

            string sql = $@"
SELECT TOP (1)
    Id,
    SedeId,
    Nombre,
    Especialidad,
    DescripcionHorario,
    MetodosPago,
    DescripcionConsultorio,
    DuracionConsultaMinutos,
    VentanaAgendamientoDias
FROM {MedicosTable}
ORDER BY Id ASC;";

            await using var cmd = new SqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, ct);

            if (!await reader.ReadAsync(ct))
                return null;

            int id = reader.IsDBNull(reader.GetOrdinal("Id")) ? 0 : reader.GetInt32(reader.GetOrdinal("Id"));
            int sedeId = reader.IsDBNull(reader.GetOrdinal("SedeId")) ? 0 : reader.GetInt32(reader.GetOrdinal("SedeId"));

            string nombre = reader.IsDBNull(reader.GetOrdinal("Nombre"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("Nombre"));

            string especialidad = reader.IsDBNull(reader.GetOrdinal("Especialidad"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("Especialidad"));

            string descripcionHorario = reader.IsDBNull(reader.GetOrdinal("DescripcionHorario"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("DescripcionHorario"));

            string metodosPago = reader.IsDBNull(reader.GetOrdinal("MetodosPago"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("MetodosPago"));

            string descripcionConsultorio = reader.IsDBNull(reader.GetOrdinal("DescripcionConsultorio"))
                ? string.Empty
                : reader.GetString(reader.GetOrdinal("DescripcionConsultorio"));

            int? duracionConsultaMinutos = reader.IsDBNull(reader.GetOrdinal("DuracionConsultaMinutos"))
                ? null
                : reader.GetInt32(reader.GetOrdinal("DuracionConsultaMinutos"));

            int? ventanaAgendamientoDias = reader.IsDBNull(reader.GetOrdinal("VentanaAgendamientoDias"))
                ? null
                : reader.GetInt32(reader.GetOrdinal("VentanaAgendamientoDias"));

            return new MedicoDto
            {
                Id = id,
                SedeId = sedeId,
                Nombre = nombre ?? string.Empty,
                Especialidad = especialidad ?? string.Empty,
                DescripcionHorario = descripcionHorario ?? string.Empty,
                MetodosPago = metodosPago ?? string.Empty,
                DescripcionConsultorio = descripcionConsultorio ?? string.Empty,
                DuracionConsultaMinutos = duracionConsultaMinutos,
                VentanaAgendamientoDias = ventanaAgendamientoDias
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SQL: no se pudo leer medicos");
            throw;
        }
    }
}
