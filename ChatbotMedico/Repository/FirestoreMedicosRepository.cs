// Spec: C:\Users\pc\source\repos\ChatbotMedico\specs\faq_catalogo_centralizado\tasks\003-modelo-medicos-crear-tabla-dto-repositorio.md
using ChatbotMedico.DTOs.Medicos;
using ChatbotMedico.Repository.Interfaces;
using Google.Cloud.Firestore;

namespace ChatbotMedico.Repository;

public sealed class FirestoreMedicosRepository : IMedicosRepository
{
    private const string CollectionName = "medicos";

    private readonly FirestoreDb _db;
    private readonly ILogger<FirestoreMedicosRepository> _logger;

    public FirestoreMedicosRepository(FirestoreDb db, ILogger<FirestoreMedicosRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<MedicoDto?> GetSingleAsync(CancellationToken ct)
    {
        try
        {
            QuerySnapshot snapshot = await _db.Collection(CollectionName)
                .Limit(1)
                .GetSnapshotAsync(ct);

            DocumentSnapshot? doc = snapshot.Documents.FirstOrDefault();
            if (doc is null || !doc.Exists)
                return null;

            // MVP: campos en Firestore (snake/camel-case no garantizado). Usamos el mismo set de llaves que Sedes.
            int id = 0;
            int sedeId = doc.ContainsField("sedeId") ? doc.GetValue<int>("sedeId") : 0;

            return new MedicoDto
            {
                Id = id,
                SedeId = sedeId,
                Nombre = doc.ContainsField("nombre") ? (doc.GetValue<string>("nombre") ?? string.Empty) : string.Empty,
                Especialidad = doc.ContainsField("especialidad") ? (doc.GetValue<string>("especialidad") ?? string.Empty) : string.Empty,
                DescripcionHorario = doc.ContainsField("descripcionHorario") ? (doc.GetValue<string>("descripcionHorario") ?? string.Empty) : string.Empty,
                MetodosPago = doc.ContainsField("metodosPago") ? (doc.GetValue<string>("metodosPago") ?? string.Empty) : string.Empty,
                DescripcionConsultorio = doc.ContainsField("descripcionConsultorio") ? (doc.GetValue<string>("descripcionConsultorio") ?? string.Empty) : string.Empty,

                // Disponibilidad / agendamiento (casing exacto en documento)
                DuracionConsultaMinutos = doc.ContainsField("duracionConsultaMinutos") ? doc.GetValue<int>("duracionConsultaMinutos") : null,
                VentanaAgendamientoDias = doc.ContainsField("ventanaAgendamientoDias") ? doc.GetValue<int>("ventanaAgendamientoDias") : null
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Firestore: no se pudo leer medicos");
            throw;
        }
    }
}
